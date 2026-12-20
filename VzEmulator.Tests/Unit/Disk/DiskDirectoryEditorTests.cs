using System;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;
using VzEmulator;
using VzEmulator.Debugger;
using VzEmulator.Peripherals;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Disk
{
    //The namespace's own name hides the Peripherals.Disk type from simple-name
    //lookup inside this folder, so the alias puts the type back under that name.
    using Disk = VzEmulator.Peripherals.Disk;

    //The disk directory editor: what it refuses to open, how it adds, removes and
    //reads files, and what it writes back out.
    public class DiskDirectoryEditorTests
    {
        private static void DeleteFiles(params string[] paths)
        {
            foreach (var path in paths)
                if (File.Exists(path)) File.Delete(path);
        }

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
            raw[0] = 0x20; raw[1] = 0x20;               //the header magic the loader accepts
            raw[21] = fileType;
            raw[22] = (byte)(startAddr & 0xFF);
            raw[23] = (byte)(startAddr >> 8);
            Array.Copy(payload, 0, raw, 24, payload.Length);
            File.WriteAllBytes(path, raw);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Constructors_RequireASlotShapedImage()
        {
            Assert.Throws<ArgumentNullException>(() => new DiskDirectoryEditor((Disk)null));
            Assert.Throws<ArgumentNullException>(() => new DiskDirectoryEditor((byte[])null, "x.dsk"));

            //Too big for the stock geometry: not slot-shaped.
            Assert.Throws<InvalidDataException>(() => new DiskDirectoryEditor(new byte[99300], "x.dsk"));

            //Blank is fine - the editor frames as it writes. A short image is padded.
            var blank = new DiskDirectoryEditor(new byte[99200], "blank.dsk");
            Assert.False(blank.IsDriveMode);
            Assert.False(blank.HasChanges);
            Assert.Empty(blank.Files);
            Assert.Equal("blank.dsk", blank.ImageName);

            var padded = new DiskDirectoryEditor(new byte[1000], "small.dsk");
            Assert.Empty(padded.Files);

            //A stray non-zero byte with no framing is not.
            var stray = new byte[99200];
            stray[500] = 0xFF;
            Assert.Throws<InvalidDataException>(() => new DiskDirectoryEditor(stray, "stray.dsk"));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void DriveMode_EditsTheMountedDisk()
        {
            var disk = new Disk();
            disk.LoadDiskImage(DiskImageFactory.BuildFormattedSlotImage(40));

            var editor = new DiskDirectoryEditor(disk);

            Assert.True(editor.IsDriveMode);
            Assert.Null(editor.ImageName);
            Assert.False(editor.HasChanges);
            Assert.Empty(editor.Files);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void AddFile_WritesADataFileTheScannerCanReadBack()
        {
            var folder = TempFolder();
            try
            {
                File.WriteAllBytes(Path.Combine(folder, "hello.txt"), Encoding.ASCII.GetBytes("Hello world\r\n"));
                var text = Path.Combine(folder, "hello.txt");

                var editor = new DiskDirectoryEditor(DiskImageFactory.BuildFormattedSlotImage(40), "x.dsk");

                var added = editor.AddFile(text, null);

                Assert.Equal("HELLO", added.Name);
                Assert.Equal('D', added.FileType);
                Assert.Equal(1, added.SectorCount);
                Assert.Equal(1, added.StartTrack);        //first-fit starts at track 1
                Assert.Equal(0, added.StartSector);
                Assert.Equal("", added.ParentDirectory);
                Assert.True(editor.HasChanges);

                var listed = Assert.Single(editor.Files);
                Assert.Equal("HELLO", listed.Name);
                Assert.Equal('D', listed.FileType);
                Assert.Equal(1, listed.StartTrack);

                //A 'D' file has no length of its own: the whole chain comes back,
                //126 payload bytes and the zero padding after the text.
                var data = editor.ReadFileData(listed);
                Assert.Equal(126, data.Length);
                var expected = Encoding.ASCII.GetBytes("HELLO WORLD\r\n");
                for (var i = 0; i < expected.Length; i++)
                    Assert.Equal(expected[i], data[i]);
                for (var i = expected.Length; i < data.Length; i++)
                    Assert.Equal((byte)0, data[i]);
            }
            finally
            {
                DeleteFolder(folder);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void AddFile_KeepsNamesUniqueWithinTheDirectory()
        {
            var folder = TempFolder();
            try
            {
                File.WriteAllBytes(Path.Combine(folder, "once.txt"), Encoding.ASCII.GetBytes("once\r\n"));
                var text = Path.Combine(folder, "once.txt");

                var editor = new DiskDirectoryEditor(DiskImageFactory.BuildFormattedSlotImage(40), "x.dsk");
                editor.AddFile(text, null);
                var second = editor.AddFile(text, null);

                Assert.Equal("ONCE", editor.Files.First(f => f.Name == "ONCE").Name);
                Assert.Equal("ONCE1", second.Name);
                Assert.Equal(2, editor.Files.Count);
            }
            finally
            {
                DeleteFolder(folder);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void AddFile_TurnsAVzFileIntoTOrBRecords()
        {
            var folder = TempFolder();
            try
            {
                WriteVz(Path.Combine(folder, "prog.vz"), VzConstants.FileTypeBasic, 0x9000,
                        new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 });
                WriteVz(Path.Combine(folder, "code.vz"), VzConstants.FileTypeMC, 0x4000,
                        new byte[] { 0xAA, 0xBB });

                var editor = new DiskDirectoryEditor(DiskImageFactory.BuildFormattedSlotImage(40), "x.dsk");
                editor.AddFile(Path.Combine(folder, "prog.vz"), null);
                editor.AddFile(Path.Combine(folder, "code.vz"), null);

                var prog = Assert.Single(editor.Files, f => f.Name == "PROG");
                Assert.Equal('T', prog.FileType);
                Assert.Equal(0x9000, prog.StartAddress);
                Assert.Equal(0x900A, prog.EndAddress);

                var code = Assert.Single(editor.Files, f => f.Name == "CODE");
                Assert.Equal('B', code.FileType);

                //A T record truncates to the size the record names.
                Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }, editor.ReadFileData(prog));
                //Two bytes is below the sanity cut, so CODE comes back whole - its chain.
                var codeData = editor.ReadFileData(code);
                Assert.Equal(126, codeData.Length);
                Assert.Equal((byte)0xAA, codeData[0]);
                Assert.Equal((byte)0xBB, codeData[1]);
            }
            finally
            {
                DeleteFolder(folder);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void AddFile_RefusesWhatTheLoaderWouldRefuse()
        {
            var folder = TempFolder();
            try
            {
                var editor = new DiskDirectoryEditor(DiskImageFactory.BuildFormattedSlotImage(40), "x.dsk");

                //A .vz with the wrong magic.
                var badMagic = new byte[30];
                badMagic[0] = 0x99; badMagic[1] = 0x88; badMagic[21] = 0xF0;
                File.WriteAllBytes(Path.Combine(folder, "bad.vz"), badMagic);
                var ex = Assert.Throws<InvalidDataException>(() => editor.AddFile(Path.Combine(folder, "bad.vz"), null));
                Assert.Contains("invalid header", ex.Message);

                //A .vz too short for a header.
                File.WriteAllBytes(Path.Combine(folder, "short.vz"), new byte[20]);
                ex = Assert.Throws<InvalidDataException>(() => editor.AddFile(Path.Combine(folder, "short.vz"), null));
                Assert.Contains("too short", ex.Message);

                //A .vz whose type byte is not a program type.
                var badType = new byte[30];
                badType[0] = 0x20; badType[1] = 0x20; badType[21] = 0x00;
                File.WriteAllBytes(Path.Combine(folder, "badtype.vz"), badType);
                ex = Assert.Throws<InvalidDataException>(() => editor.AddFile(Path.Combine(folder, "badtype.vz"), null));
                Assert.Contains("unknown file type", ex.Message);

                //A .vz with no payload.
                WriteVz(Path.Combine(folder, "empty.vz"), VzConstants.FileTypeBasic, 0x9000, new byte[0]);
                ex = Assert.Throws<InvalidDataException>(() => editor.AddFile(Path.Combine(folder, "empty.vz"), null));
                Assert.Contains("empty program content", ex.Message);

                //An empty .txt.
                File.WriteAllBytes(Path.Combine(folder, "empty.txt"), new byte[0]);
                ex = Assert.Throws<InvalidDataException>(() => editor.AddFile(Path.Combine(folder, "empty.txt"), null));
                Assert.Contains("empty data file", ex.Message);

                //A path that is not there at all.
                var missing = Assert.Throws<FileNotFoundException>(() => editor.AddFile(Path.Combine(folder, "gone.txt"), null));
                Assert.Contains("gone.txt", missing.FileName);

                //Files go into the root or an 'S' directory - not into a data file.
                File.WriteAllBytes(Path.Combine(folder, "data.txt"), Encoding.ASCII.GetBytes("x\r\n"));
                var data = editor.AddFile(Path.Combine(folder, "data.txt"), null);
                Assert.Throws<ArgumentException>(() => editor.AddFile(Path.Combine(folder, "data.txt"), data));
            }
            finally
            {
                DeleteFolder(folder);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void CreateSubdirectory_AndNestedAdds_KeepTheScannerViewConsistent()
        {
            var folder = TempFolder();
            try
            {
                File.WriteAllBytes(Path.Combine(folder, "hello.txt"), Encoding.ASCII.GetBytes("Hello world\r\n"));
                var helloPath = Path.Combine(folder, "hello.txt");

                var editor = new DiskDirectoryEditor(DiskImageFactory.BuildFormattedSlotImage(40), "x.dsk");

                var games = editor.CreateSubdirectory("GAMES", null);
                Assert.Equal('S', games.FileType);
                Assert.Equal("GAMES", games.Name);
                Assert.Equal(1, games.SectorCount);
                Assert.Equal(1, games.StartTrack);
                Assert.Equal(0, games.StartSector);
                Assert.Equal("", games.ParentDirectory);

                var hello = editor.AddFile(helloPath, games);
                Assert.Equal("HELLO", hello.Name);
                Assert.Equal('D', hello.FileType);
                Assert.Equal("GAMES", hello.ParentDirectory);   //as the scanner would have parsed it

                var helloEntry = editor.Files.First(f => f.Name == "HELLO");
                Assert.Equal("GAMES", helloEntry.ParentDirectory);

                //A subdirectory with children cannot be removed...
                var gamesEntry = editor.Files.First(f => f.FileType == 'S');
                var ex = Assert.Throws<IOException>(() => editor.RemoveFile(gamesEntry));
                Assert.Contains("GAMES", ex.Message);

                //...but one emptied first can - and removing it twice is refused.
                editor.RemoveFile(helloEntry);
                editor.RemoveFile(gamesEntry);
                Assert.Throws<IOException>(() => editor.RemoveFile(gamesEntry));
                Assert.Empty(editor.Files);
            }
            finally
            {
                DeleteFolder(folder);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void SubdirectoriesNest_WithTheFullPathTheScannerRecords()
        {
            var folder = TempFolder();
            try
            {
                File.WriteAllBytes(Path.Combine(folder, "deep.txt"), Encoding.ASCII.GetBytes("deep\r\n"));
                var deepPath = Path.Combine(folder, "deep.txt");

                var editor = new DiskDirectoryEditor(DiskImageFactory.BuildFormattedSlotImage(40), "x.dsk");
                var games = editor.CreateSubdirectory("GAMES", null);
                var gamesEntry = editor.Files.First(f => f.FileType == 'S');

                var level2 = editor.CreateSubdirectory("LEVEL2", gamesEntry);
                Assert.Equal("GAMES", level2.ParentDirectory);

                var level2Entry = editor.Files.First(f => f.Name == "LEVEL2");
                Assert.Equal('S', level2Entry.FileType);
                Assert.Equal("GAMES", level2Entry.ParentDirectory);

                var deep = editor.AddFile(deepPath, level2Entry);
                Assert.Equal("GAMES\\LEVEL2", deep.ParentDirectory);

                var deepEntry = editor.Files.First(f => f.Name == "DEEP");
                Assert.Equal("GAMES\\LEVEL2", deepEntry.ParentDirectory);

                //Removing the deep file works through the resolved parent, and leaves
                //the directory chain free to be removed from the inside out.
                editor.RemoveFile(deepEntry);
                editor.RemoveFile(level2Entry);
                editor.RemoveFile(gamesEntry);
                Assert.Empty(editor.Files);
            }
            finally
            {
                DeleteFolder(folder);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void RemoveFile_AnEmptyRootSubdirectoryIsNotBlockedByRootFiles()
        {
            var folder = TempFolder();
            try
            {
                File.WriteAllBytes(Path.Combine(folder, "hello.txt"), Encoding.ASCII.GetBytes("Hello world\r\n"));
                var helloPath = Path.Combine(folder, "hello.txt");

                var editor = new DiskDirectoryEditor(DiskImageFactory.BuildFormattedSlotImage(40), "x.dsk");
                editor.AddFile(helloPath, null);                        //root file, sector (1,0)
                var games = editor.CreateSubdirectory("GAMES", null);   //sector (1,1)

                //The root file is not a child of GAMES - and GAMES is empty, so it goes.
                editor.RemoveFile(games);
                Assert.Single(editor.Files);
                Assert.Equal("HELLO", editor.Files.Single().Name);
            }
            finally
            {
                DeleteFolder(folder);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void RemoveFile_FreesTheSectorsForReuse()
        {
            var folder = TempFolder();
            try
            {
                File.WriteAllBytes(Path.Combine(folder, "aaa.txt"), Encoding.ASCII.GetBytes("aaa\r\n"));
                File.WriteAllBytes(Path.Combine(folder, "bbb.txt"), Encoding.ASCII.GetBytes("bbb\r\n"));
                File.WriteAllBytes(Path.Combine(folder, "ccc.txt"), Encoding.ASCII.GetBytes("ccc\r\n"));

                var editor = new DiskDirectoryEditor(DiskImageFactory.BuildFormattedSlotImage(40), "x.dsk");
                var aaa = editor.AddFile(Path.Combine(folder, "aaa.txt"), null);   //sector (1,0)
                editor.AddFile(Path.Combine(folder, "bbb.txt"), null);              //sector (1,1)

                editor.RemoveFile(aaa);

                var ccc = editor.AddFile(Path.Combine(folder, "ccc.txt"), null);
                Assert.Equal(1, ccc.StartTrack);     //first-fit reuses the freed sector
                Assert.Equal(0, ccc.StartSector);
                Assert.Equal(2, editor.Files.Count); //bbb and ccc - aaa went
            }
            finally
            {
                DeleteFolder(folder);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void ReadAndRemove_RejectNullsAndSubdirectories()
        {
            var editor = new DiskDirectoryEditor(DiskImageFactory.BuildFormattedSlotImage(40), "x.dsk");

            Assert.Throws<ArgumentNullException>(() => editor.ReadFileData(null));
            Assert.Throws<ArgumentNullException>(() => editor.RemoveFile(null));

            var folder = TempFolder();
            try
            {
                var games = editor.CreateSubdirectory("GAMES", null);
                Assert.Throws<ArgumentException>(() => editor.ReadFileData(games));

                //CreateSubdirectory refuses an empty name and a non-directory parent.
                Assert.Throws<InvalidDataException>(() => editor.CreateSubdirectory("", null));
                File.WriteAllBytes(Path.Combine(folder, "data.txt"), Encoding.ASCII.GetBytes("x\r\n"));
                var data = editor.AddFile(Path.Combine(folder, "data.txt"), null);
                Assert.Throws<ArgumentException>(() => editor.CreateSubdirectory("SUB", data));
            }
            finally
            {
                DeleteFolder(folder);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void SaveAs_WritesTheWorkingCopy_AndReloadsTheSameDisk()
        {
            var folder = TempFolder();
            var saved = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".dsk");
            try
            {
                File.WriteAllBytes(Path.Combine(folder, "hello.txt"), Encoding.ASCII.GetBytes("Hello world\r\n"));
                var helloPath = Path.Combine(folder, "hello.txt");

                var editor = new DiskDirectoryEditor(DiskImageFactory.BuildFormattedSlotImage(40), "x.dsk");
                var added = editor.AddFile(helloPath, null);

                Assert.Throws<ArgumentException>(() => editor.SaveAs(null));
                Assert.Throws<ArgumentException>(() => editor.SaveAs(""));

                editor.SaveAs(saved);
                Assert.True(File.Exists(saved));
                Assert.Equal(99200, new FileInfo(saved).Length);
                Assert.Equal(saved, editor.ImageName);
                Assert.False(editor.HasChanges);

                var reloaded = new DiskDirectoryEditor(File.ReadAllBytes(saved), "reloaded.dsk");
                var listed = Assert.Single(reloaded.Files);
                Assert.Equal("HELLO", listed.Name);
                Assert.Equal('D', listed.FileType);
                Assert.Equal(126, reloaded.ReadFileData(listed).Length);
                Assert.Equal(added.StartTrack, listed.StartTrack);
                Assert.Equal(added.StartSector, listed.StartSector);
            }
            finally
            {
                DeleteFiles(saved);
                DeleteFolder(folder);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void ScanVersion_MovesWhenTheDiskChanges()
        {
            var editor = new DiskDirectoryEditor(DiskImageFactory.BuildFormattedSlotImage(40), "x.dsk");
            var before = editor.ScanVersion;

            var folder = TempFolder();
            try
            {
                File.WriteAllBytes(Path.Combine(folder, "hello.txt"), Encoding.ASCII.GetBytes("hello\r\n"));
                editor.AddFile(Path.Combine(folder, "hello.txt"), null);
                Assert.NotEqual(before, editor.ScanVersion);
            }
            finally
            {
                DeleteFolder(folder);
            }
        }
    }
}