using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;
using VzEmulator;
using VzEmulator.Peripherals;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Disk
{
    //The folder-to-disk builder: how a folder of .vz and .txt files becomes a
    //mountable image, and what it refuses along the way.
    public class FolderDiskBuilderTests
    {
        private static string TempFolder()
        {
            var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }

        private static void DeleteFolder(string folder)
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        //A mountable .vz: the 24-byte header the loader checks, then the payload.
        private static void WriteVz(string path, byte fileType, ushort startAddr, byte[] payload)
        {
            var raw = new byte[24 + payload.Length];
            raw[0] = 0x20; raw[1] = 0x20;
            raw[21] = fileType;
            raw[22] = (byte)(startAddr & 0xFF);
            raw[23] = (byte)(startAddr >> 8);
            Array.Copy(payload, 0, raw, 24, payload.Length);
            File.WriteAllBytes(path, raw);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Build_RequiresAFolderThatExists()
        {
            var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Assert.Throws<DirectoryNotFoundException>(() => FolderDiskBuilder.Build(missing));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Build_MountsEveryFileItCanName()
        {
            var folder = TempFolder();
            try
            {
                File.WriteAllBytes(Path.Combine(folder, "hello.txt"), Encoding.ASCII.GetBytes("Hello world\r\n"));
                File.WriteAllBytes(Path.Combine(folder, "world.txt"), Encoding.ASCII.GetBytes("Second file\r\n"));

                var mount = FolderDiskBuilder.Build(folder);

                Assert.Equal(99200, mount.Image.Length);
                Assert.Equal(2, mount.Mounted.Count);
                Assert.Contains("hello.txt", mount.Mounted);
                Assert.Contains("world.txt", mount.Mounted);
                Assert.Empty(mount.Skipped);
                Assert.Equal("HELLO", mount.NameMap["hello.txt"]);
                Assert.Equal("WORLD", mount.NameMap["world.txt"]);

                //The same folder builds the same image twice.
                Assert.Equal(FolderDiskBuilder.BuildImage(folder), mount.Image);

                //The image mounts, and the editor reads the files back.
                var editor = new DiskDirectoryEditor(mount.Image, "built.dsk");
                Assert.Equal(2, editor.Files.Count);
                var hello = editor.Files.First(f => f.Name == "HELLO");
                Assert.Equal('D', hello.FileType);
                Assert.Equal(1, hello.StartTrack);
                var helloData = editor.ReadFileData(hello);
                Assert.Equal(126, helloData.Length);
                var expected = Encoding.ASCII.GetBytes("HELLO WORLD\r\n");
                for (var i = 0; i < expected.Length; i++)
                    Assert.Equal(expected[i], helloData[i]);
            }
            finally
            {
                DeleteFolder(folder);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Build_ReportsWhyEachFileWasSkipped()
        {
            var folder = TempFolder();
            try
            {
                File.WriteAllBytes(Path.Combine(folder, "empty.txt"), new byte[0]);
                File.WriteAllBytes(Path.Combine(folder, "short.vz"), new byte[20]);
                var badMagic = new byte[30];
                badMagic[0] = 0x99; badMagic[1] = 0x88; badMagic[21] = 0xF0;
                File.WriteAllBytes(Path.Combine(folder, "bad.vz"), badMagic);
                var badType = new byte[30];
                badType[0] = 0x20; badType[1] = 0x20; badType[21] = 0x00;
                File.WriteAllBytes(Path.Combine(folder, "badtype.vz"), badType);
                WriteVz(Path.Combine(folder, "empty.vz"), VzConstants.FileTypeBasic, 0x9000, new byte[0]);
                File.WriteAllBytes(Path.Combine(folder, "good.txt"), Encoding.ASCII.GetBytes("fine\r\n"));

                var mount = FolderDiskBuilder.Build(folder);

                Assert.Equal(new[] { "good.txt" }, mount.Mounted);
                Assert.Equal(5, mount.Skipped.Count);
                Assert.Contains(mount.Skipped, s => s.Contains("empty.txt") && s.Contains("empty data file"));
                Assert.Contains(mount.Skipped, s => s.Contains("short.vz") && s.Contains("too short"));
                Assert.Contains(mount.Skipped, s => s.Contains("bad.vz") && s.Contains("invalid header"));
                Assert.Contains(mount.Skipped, s => s.Contains("badtype.vz") && s.Contains("unknown file type"));
                Assert.Contains(mount.Skipped, s => s.Contains("empty.vz") && s.Contains("empty program content"));
            }
            finally
            {
                DeleteFolder(folder);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Build_TypesAVzByItsHeader()
        {
            var folder = TempFolder();
            try
            {
                WriteVz(Path.Combine(folder, "prog.vz"), VzConstants.FileTypeBasic, 0x9000,
                        new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 });
                WriteVz(Path.Combine(folder, "code.vz"), VzConstants.FileTypeMC, 0x4000,
                        new byte[] { 0xAA, 0xBB });
                File.WriteAllBytes(Path.Combine(folder, "notes.txt"), Encoding.ASCII.GetBytes("notes\r\n"));

                var mount = FolderDiskBuilder.Build(folder);
                Assert.Equal(3, mount.Mounted.Count);

                var editor = new DiskDirectoryEditor(mount.Image, "built.dsk");
                var prog = editor.Files.First(f => f.Name == "PROG");
                Assert.Equal('T', prog.FileType);
                var code = editor.Files.First(f => f.Name == "CODE");
                Assert.Equal('B', code.FileType);
                Assert.Equal('D', editor.Files.First(f => f.Name == "NOTES").FileType);

                //A T record carries its program bytes at the address the header names.
                Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }, editor.ReadFileData(prog));
            }
            finally
            {
                DeleteFolder(folder);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Build_SharesOneEightCharacterNamespaceBetweenVzAndTxt()
        {
            var folder = TempFolder();
            try
            {
                WriteVz(Path.Combine(folder, "hello.vz"), VzConstants.FileTypeBasic, 0x9000, new byte[] { 1 });
                File.WriteAllBytes(Path.Combine(folder, "hello.txt"), Encoding.ASCII.GetBytes("hi\r\n"));

                var mount = FolderDiskBuilder.Build(folder);

                //The .vz is processed first, so it wins the unqualified name.
                Assert.Equal("HELLO", mount.NameMap["hello.vz"]);
                Assert.Equal("HELLO1", mount.NameMap["hello.txt"]);
            }
            finally
            {
                DeleteFolder(folder);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Build_StopsAtTheDirectoryCapacity()
        {
            var folder = TempFolder();
            try
            {
                //Track 0 holds the directory: 15 sectors of 8 records, so 120 files.
                for (var i = 0; i < 121; i++)
                    File.WriteAllBytes(Path.Combine(folder, "f" + i.ToString("D3") + ".txt"),
                                       Encoding.ASCII.GetBytes("x\r\n"));

                var mount = FolderDiskBuilder.Build(folder);

                Assert.Equal(120, mount.Mounted.Count);
                Assert.Single(mount.Skipped);
                Assert.Contains("disk full (directory holds 120 files)", mount.Skipped[0]);
            }
            finally
            {
                DeleteFolder(folder);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Build_RefusesAFileThatCannotFit()
        {
            var folder = TempFolder();
            try
            {
                //625 sectors of data - one more than the 624 the disk has past track 0.
                File.WriteAllBytes(Path.Combine(folder, "big.txt"), new byte[78625]);
                File.WriteAllBytes(Path.Combine(folder, "small.txt"), Encoding.ASCII.GetBytes("small\r\n"));

                var mount = FolderDiskBuilder.Build(folder);

                Assert.Equal(new[] { "small.txt" }, mount.Mounted);
                Assert.Single(mount.Skipped);
                Assert.Contains("disk full (625 sectors of data needed)", mount.Skipped[0]);
            }
            finally
            {
                DeleteFolder(folder);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Build_LeavesAFlatImageThatValidatesUnderTheStandardOrder()
        {
            var folder = TempFolder();
            try
            {
                File.WriteAllBytes(Path.Combine(folder, "hello.txt"), Encoding.ASCII.GetBytes("Hello world\r\n"));
                File.WriteAllBytes(Path.Combine(folder, "world.txt"), Encoding.ASCII.GetBytes("Second file\r\n"));

                var image = FolderDiskBuilder.BuildImage(folder);

                //Peel the framing off: 16 sectors of 128 bytes per track, in physical
                //slot order.
                var flat = new byte[DiskImageImport.FlatImageSize];
                for (var track = 0; track < 40; track++)
                    for (var slot = 0; slot < 16; slot++)
                        Array.Copy(image, track * DiskImageFactory.TrackLength + slot * DiskImageFactory.RecordSize + 24,
                                   flat, (track * 16 + slot) * 128, 128);

                var check = DiskImageImport.ValidateFlatImage(flat, DiskImageFactory.StandardOrder);

                Assert.True(check.OrderLooksRight);
                Assert.Equal("The sector order looks right for this disk.", check.Summary);
                Assert.Equal(2, check.Files.Count);
                Assert.Contains(check.Files, f => f.Name == "HELLO" && f.RecordType == 'D' && f.StartTrack == 1);
                Assert.Contains(check.Files, f => f.Name == "WORLD" && f.RecordType == 'D' && f.StartTrack == 1);
            }
            finally
            {
                DeleteFolder(folder);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TryMakeDosName_TruncatesAndResolvesCollisions()
        {
            string dosName;
            var used = new List<string>();

            Assert.False(FolderDiskBuilder.TryMakeDosName(null, used, out dosName));
            Assert.False(FolderDiskBuilder.TryMakeDosName("", used, out dosName));

            Assert.True(FolderDiskBuilder.TryMakeDosName("hello", used, out dosName));
            Assert.Equal("HELLO", dosName);

            //Longer than eight characters: truncated, not refused.
            Assert.True(FolderDiskBuilder.TryMakeDosName("abcdefghij", used, out dosName));
            Assert.Equal("ABCDEFGH", dosName);

            //Collisions get a number, trimmed to stay inside the eight characters.
            used.Add("ABCDEFGH");
            Assert.True(FolderDiskBuilder.TryMakeDosName("ABCDEFGHI", used, out dosName));
            Assert.Equal("ABCDEFG1", dosName);

            used.Add("ABCDEFG1");
            Assert.True(FolderDiskBuilder.TryMakeDosName("ABCDEFGHI", used, out dosName));
            Assert.Equal("ABCDEFG2", dosName);
        }
    }
}