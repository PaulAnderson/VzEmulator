using System;
using System.IO;
using System.Linq;
using Xunit;
using VzEmulator;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Disk
{
    //The namespace's own name hides the Peripherals.Disk type from simple-name
    //lookup inside this folder, so the alias puts the type back under that name.
    using Disk = VzEmulator.Peripherals.Disk;

    //The disk is the emulator's model of a whole floppy: its geometry, the
    //sector table a formatted disk carries, and the image bytes everything
    //else reads and writes through.
    public class DiskTests
    {
        [Trait("Category", Categories.Unit)]
        [Fact]
        public void ANewDisk_HasTheStockGeometry_AndComesFormattedButEmpty()
        {
            var disk = new Disk();

            Assert.Equal(99200, disk.Size);
            Assert.Equal(99200, disk.Length);
            Assert.Equal(40, disk.Tracks);
            Assert.Equal(2480, disk.TrackLength);
            Assert.Equal(16, disk.SectorsPerTrack);
            Assert.False(disk.HasChanges);
            Assert.Null(disk.ImageFileName);

            //A fresh disk is formatted rather than zeroed: every one of the
            //sixteen slots on all forty tracks carries a valid header over zero
            //data, so a scan finds all 640 of them and none holds anything.
            Assert.Equal((byte)0x80, disk[0]);
            Assert.Equal((byte)0, disk[99199]);   //the formatter's trailing gap stays zero
            var found = disk.FindSoftSectors(quiet: true).ToList();
            Assert.Equal(640, found.Count);
            Assert.All(found, s => Assert.All(s.data, b => Assert.Equal((byte)0, b)));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void KnownSectorOrder_HandsBackTheTablesTheFormatUses()
        {
            var standard = Disk.KnownSectorOrder(16);
            Assert.Equal(new byte[] { 0, 11, 6, 1, 12, 7, 2, 13, 8, 3, 14, 9, 4, 15, 10, 5 }, standard);

            //Anything else is consecutive - the order the disk was formatted in.
            Assert.Equal(new byte[] { 0, 1, 2, 3, 4 }, Disk.KnownSectorOrder(5));

            var eighteen = Disk.KnownSectorOrder(18);
            Assert.Equal(new byte[] { 0x00, 0x0B, 0x04, 0x0F, 0x08, 0x01, 0x0C, 0x05, 0x10, 0x09,
                                      0x02, 0x0D, 0x06, 0x11, 0x0A, 0x03, 0x0E, 0x07 }, eighteen);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void SlotAndSectorConversions_RoundTrip()
        {
            var disk = new Disk();

            for (var sector = 0; sector < 16; sector++)
                Assert.Equal(sector, disk.SectorOfSlot(disk.SlotOfSector(sector)));

            //Sector 5 sits in the last slot of the standard interleave...
            Assert.Equal(15, disk.SlotOfSector(5));
            Assert.Equal(5, disk.SectorOfSlot(15));

            //...and a negative slot wraps to the end of the track.
            Assert.Equal(5, disk.SectorOfSlot(-1));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void SectorsGivenAtConstruction_AreWrittenBackIntoTheImage()
        {
            var sectors = new System.Collections.Generic.List<Disk.Sector>();
            for (var track = 0; track < 3; track++)
                for (var sector = 0; sector < 16; sector++)
                    sectors.Add(new Disk.Sector
                    {
                        trackNo = track,
                        sectorNo = sector,
                        startIndex = track * DiskImageFactory.TrackLength
                                       + DiskImageFactory.SlotOfSector(sector) * DiskImageFactory.RecordSize,
                        dataLength = 128,
                        data = DiskImageFactory.Pattern(track * 16 + sector)
                    });

            var disk = new Disk(sectors);

            Assert.Equal(99200, disk.Length);
            var found = disk.FindSoftSectors(quiet: true).ToList();
            //The constructor formats the whole geometry and writes the given
            //sectors into it, so every slot comes back with a valid header:
            //the 48 given hold their patterns, the other 592 zero data.
            Assert.Equal(640, found.Count);
            var written = found.Where(record => record.data.Any(byteValue => byteValue != 0)).ToList();
            Assert.Equal(48, written.Count);
            foreach (var record in written)
                Assert.Equal(DiskImageFactory.Pattern(record.trackNo * 16 + record.sectorNo), record.data);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void SaveThenLoad_RestoresTheImageByteForByte()
        {
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".dsk");
            try
            {
                var disk = new Disk();
                disk[1234] = 0x5A;   //a blank disk has no sectors, so no checksum is recalculated
                disk.SaveDiskImage(path);

                //A disk that has never seen a file saves at the standard size -
                //its zero trailing gap is not part of the image.
                Assert.True(File.Exists(path));
                Assert.Equal(Disk.StandardImageSize, new FileInfo(path).Length);

                var reloaded = new Disk();
                reloaded.LoadDiskImage(path);
                Assert.Equal((byte)0x5A, reloaded[1234]);
                Assert.Equal(path, reloaded.ImageFileName);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void LoadDiskImage_DerivesGeometryFromWhatIsActuallyThere()
        {
            var disk = new Disk();
            disk.LoadDiskImage(DiskImageFactory.BuildSlotImage(40));

            Assert.Equal(99200, disk.Size);
            Assert.Equal(40, disk.Tracks);
            Assert.Equal(2480, disk.TrackLength);
            Assert.Equal(16, disk.SectorsPerTrack);
            Assert.Equal(640, disk.FindSoftSectors(quiet: true).Count());
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void LoadDiskImageOfAShorterImage_PadsItToTheStockSize()
        {
            var disk = new Disk();
            disk.LoadDiskImage(DiskImageFactory.BuildSlotImage(3));   //7440 bytes of real data

            //The image is zero-filled up to the stock size; tracks 3..39 simply have no records.
            Assert.Equal(99200, disk.Size);
            Assert.Equal(40, disk.Tracks);
            Assert.Equal(48, disk.FindSoftSectors(quiet: true).Count());
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void LoadDiskImage_ShortByOnlyTheTrailingGap_KeepsEverySector()
        {
            //99,184 bytes: the stock image minus the 16 formatter bytes that trail
            //track 39's last record. The mount pads the gap out, and the final
            //record - which ends exactly at the file's end - still reads back.
            var disk = new Disk();
            disk.LoadDiskImage(DiskImageFactory.BuildSlotImage(40).Take(99184).ToArray());

            Assert.Equal(99200, disk.Size);
            Assert.Equal(640, disk.FindSoftSectors(quiet: true).Count());

            //Track 39's last record is sector 5, in slot 15 of the standard order;
            //its data begins 24 bytes into the record and runs to the file's end.
            var lastSlot = 15 * DiskImageFactory.RecordSize;
            var data = disk.GetContents(39 * DiskImageFactory.TrackLength + lastSlot + DiskImageFactory.DataAt, 128);
            Assert.Equal(DiskImageFactory.Pattern(39 * 16 + 5), data);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void IsStandardImage_RecognisesTheStandardShapes()
        {
            //The standard size itself - a stock image with the trailing gap gone...
            Assert.True(Disk.IsStandardImage(new byte[Disk.StandardImageSize]));

            //...and the stock size wearing an all-zero trailing gap: the gap
            //carries nothing, so it is the same image and counts as standard too.
            Assert.True(Disk.IsStandardImage(DiskImageFactory.BuildSlotImage(40)));

            //A gap that holds anything else is filler with data in it, not format.
            var gapped = DiskImageFactory.BuildSlotImage(40);
            gapped[99199] = 0xFF;
            Assert.False(Disk.IsStandardImage(gapped));

            //One byte short of the standard size really is truncated.
            Assert.False(Disk.IsStandardImage(new byte[Disk.StandardImageSize - 1]));

            Assert.False(Disk.IsStandardImage(null));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void SaveDiskImage_KeepsAStandardImageAtTheStandardSize()
        {
            //A 99,184-byte file stays 99,184: the trailing gap is not part of
            //the image and never grows back on save.
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".dsk");
            try
            {
                var disk = new Disk();
                disk.LoadDiskImage(DiskImageFactory.BuildSlotImage(40).Take(Disk.StandardImageSize).ToArray(), path);

                //A byte inside the first record's data - not a header field, so
                //no checksum is recalculated behind the indexer's back.
                disk[30] = 0x5A;
                disk.SaveDiskImage(path);

                var saved = File.ReadAllBytes(path);
                Assert.Equal(Disk.StandardImageSize, saved.Length);
                Assert.Equal((byte)0x5A, saved[30]);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void SaveDiskImage_NormalisesAZeroGapStockImageToTheStandardSize()
        {
            //A 99,200-byte file whose last 16 bytes are the gap's zeros is the
            //standard image in disguise, so the save comes back at the standard
            //size - the shape it will have from here on in.
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".dsk");
            try
            {
                var disk = new Disk();
                disk.LoadDiskImage(DiskImageFactory.BuildSlotImage(40), path);
                disk.SaveDiskImage(path);

                Assert.Equal(Disk.StandardImageSize, new FileInfo(path).Length);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void SaveDiskImage_KeepsANonStandardImageWhole()
        {
            //A 99,200-byte file whose trailing gap holds something else is not
            //the standard image, and is written back exactly as it came in.
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".dsk");
            try
            {
                var image = DiskImageFactory.BuildSlotImage(40);
                image[99199] = 0xFF;
                var disk = new Disk();
                disk.LoadDiskImage(image, path);
                disk.SaveDiskImage(path);

                var saved = File.ReadAllBytes(path);
                Assert.Equal(99200, saved.Length);
                Assert.Equal((byte)0xFF, saved[99199]);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Autosave_KeepsTheStandardSize_AndPersistsTheLastSector()
        {
            //The file that ends before the gap: autosave arms against it, keeps
            //it at its size, and still writes track 39's last record - which
            //ends exactly at the file's end - back to it.
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".dsk");
            var disk = new Disk();
            try
            {
                File.WriteAllBytes(path, DiskImageFactory.BuildSlotImage(40).Take(Disk.StandardImageSize).ToArray());
                disk.LoadDiskImage(path);
                disk.EnableAutosave(path);

                Assert.Equal(Disk.StandardImageSize, new FileInfo(path).Length);

                //Track 39's last record is sector 5, at 99,030; its data begins
                //24 bytes in. The scan and write windows are the ones the drive
                //hands the disk around a write to that track.
                disk[99030 + 24] = 0x5A;
                disk.OnSectorWriteComplete(94240, 99199, 99030, 99183, 0);

                //The autosave stream still holds the file open, so read through
                //a stream that shares its write.
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    Assert.Equal(Disk.StandardImageSize, file.Length);
                    file.Seek(99054, SeekOrigin.Begin);
                    Assert.Equal((byte)0x5A, file.ReadByte());
                }
            }
            finally
            {
                //The autosave stream holds the file open; let it go before deleting.
                disk.DisableAutosave();
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void GetContents_ZeroFillsPastTheEnd_AndNegativeStartsReadFromZero()
        {
            var disk = new Disk();
            disk.SetContents(99190, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 });

            //Ten real bytes, then the ten zeros that follow them in the image.
            var tail = disk.GetContents(99190, 20);
            Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10,
                                      0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, tail);

            //A read that starts inside the image and runs past its end keeps
            //the real bytes and zero-fills the rest.
            Assert.Equal(new byte[] { 7, 8, 9, 10, 0, 0, 0, 0, 0, 0 }, disk.GetContents(99196, 10));

            //A negative start reads from the beginning of the image. A fresh
            //disk is formatted, so what follows byte 0 is the next record's
            //gap rather than zeros.
            disk[0] = 0x77;
            Assert.Equal(new byte[] { 0x77, 0x80, 0x80, 0x80 }, disk.GetContents(-5, 4));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void SetContents_WritesTheRequestedWindow_AndMarksTheDiskDirty()
        {
            var disk = new Disk();
            disk.SetContents(100, new byte[] { 0xDE, 0xAD, 0xBE, 0xEF }, 1, 2);

            //The window is contents[1..2]: AD BE at 100 and 101.
            Assert.Equal((byte)0xAD, disk[100]);
            Assert.Equal((byte)0xBE, disk[101]);
            Assert.Equal((byte)0, disk[102]);
            Assert.True(disk.HasChanges);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Reshape_SetsTheGeometry_AndDropsTheContents()
        {
            var disk = new Disk();
            disk[500] = 0x11;

            disk.Reshape(20, 1000, 10);

            Assert.Equal(20, disk.Tracks);
            Assert.Equal(1000, disk.TrackLength);
            Assert.Equal(10, disk.SectorsPerTrack);
            Assert.Equal(20000, disk.Size);
            Assert.Equal(20000, disk.Length);
            Assert.Equal((byte)0, disk[500]);
            Assert.Equal((byte)0, disk[19999]);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void EnableAutosave_And_DisableAutosave_ToggleAutosaveEnabled()
        {
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".dsk");
            var disk = new Disk();
            try
            {
                disk.EnableAutosave(path);
                Assert.True(disk.AutosaveEnabled);
                Assert.True(File.Exists(path));   //OpenForWrite creates the file right away

                disk.DisableAutosave();
                Assert.False(disk.AutosaveEnabled);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}