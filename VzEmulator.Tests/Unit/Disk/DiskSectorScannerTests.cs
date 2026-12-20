using Xunit;
using VzEmulator;
using VzEmulator.Debugger;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Disk
{
    //The namespace's own name hides the Peripherals.Disk type from simple-name
    //lookup inside this folder, so the alias puts the type back under that name.
    using Disk = VzEmulator.Peripherals.Disk;

    //The sector scanner: how a loaded disk is read into per-slot fill states,
    //track summaries and the version counter that keeps caches honest.
    public class DiskSectorScannerTests
    {
        private static DiskSectorScanner ScannerFor(byte[] image)
        {
            var disk = new Disk();
            disk.LoadDiskImage(image);
            var scanner = new DiskSectorScanner();
            scanner.Scan(disk);
            return scanner;
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Scan_AFormattedDisk_MarksEveryWrittenSlot()
        {
            var scanner = ScannerFor(DiskImageFactory.BuildSlotImage(3));

            for (var track = 0; track < 3; track++)
                for (var slot = 0; slot < 16; slot++)
                    Assert.Equal(SectorFillState.Written, scanner.StateOf(track, slot));

            //Tracks 3..39 hold nothing at all.
            Assert.Equal(SectorFillState.Blank, scanner.StateOf(3, 0));
            Assert.Equal(SectorFillState.Blank, scanner.StateOf(39, 15));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void SectorDataOf_ReturnsTheBytesInTheSlot()
        {
            var scanner = ScannerFor(DiskImageFactory.BuildSlotImage(1));

            //Each slot holds the sector the standard interleave puts there.
            for (var slot = 0; slot < 16; slot++)
                Assert.Equal(DiskImageFactory.Pattern(DiskImageFactory.StandardOrder[slot]),
                             scanner.SectorDataOf(0, slot));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Scan_OfAReshapedDisk_AdoptsItsGeometry()
        {
            var disk = new Disk();
            disk.Reshape(20, 1000, 10);
            var scanner = new DiskSectorScanner();
            scanner.Scan(disk);

            Assert.Equal(20, scanner.TrackCount);
            Assert.Equal(1000, scanner.TrackLength);
            Assert.Equal(10, scanner.SectorsPerTrack);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void ScanVersion_MovesOnScanAndInvalidate()
        {
            var scanner = new DiskSectorScanner();
            Assert.Equal(0, scanner.ScanVersion);

            scanner.Scan(new Disk());
            Assert.Equal(1, scanner.ScanVersion);

            scanner.EnsureScanned();
            Assert.Equal(1, scanner.ScanVersion);   //already scanned - no rescan

            scanner.Invalidate();
            Assert.Equal(2, scanner.ScanVersion);

            scanner.EnsureScanned();
            Assert.Equal(2, scanner.ScanVersion);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void BitmapBitIndex_CoversTracksOneThroughTheLast()
        {
            var scanner = new DiskSectorScanner();
            int index;
            byte mask;

            Assert.False(scanner.TryGetBitmapBitIndex(0, 0, out index, out mask));   //track 0 has no bitmap

            Assert.True(scanner.TryGetBitmapBitIndex(1, 0, out index, out mask));
            Assert.Equal(0, index);
            Assert.Equal(0x01, mask);

            Assert.True(scanner.TryGetBitmapBitIndex(1, 7, out index, out mask));
            Assert.Equal(0, index);
            Assert.Equal(0x80, mask);

            Assert.True(scanner.TryGetBitmapBitIndex(1, 8, out index, out mask));
            Assert.Equal(1, index);
            Assert.Equal(0x01, mask);

            Assert.True(scanner.TryGetBitmapBitIndex(39, 15, out index, out mask));
            Assert.Equal(77, index);
            Assert.Equal(0x80, mask);

            Assert.False(scanner.TryGetBitmapBitIndex(40, 0, out index, out mask));  //past the last track
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TrackDataAndRecords_FollowWhatIsFormatted()
        {
            var scanner = ScannerFor(DiskImageFactory.BuildSlotImage(3));

            for (var track = 0; track < 3; track++)
            {
                Assert.True(scanner.TrackHasData(track));
                Assert.True(scanner.TrackHasRecords(track));
            }

            Assert.False(scanner.TrackHasData(3));
            Assert.False(scanner.TrackHasRecords(3));
            Assert.False(scanner.TrackHasData(39));
            Assert.False(scanner.TrackHasRecords(39));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void AFormattedButUnwrittenTrack_IsFormattedNotWritten()
        {
            //Valid headers with no data: the slot exists, but nothing was ever
            //written into it.
            var scanner = ScannerFor(DiskImageFactory.BuildFormattedSlotImage(1));

            Assert.Equal(SectorFillState.Formatted, scanner.StateOf(0, 0));
            Assert.True(scanner.TrackHasRecords(0));
            Assert.False(scanner.TrackHasData(0));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void FileOf_OnADataDisk_HasNoFiles()
        {
            var scanner = ScannerFor(DiskImageFactory.BuildSlotImage(3));

            //Sector data that is not a directory record means no files anywhere.
            Assert.Null(scanner.FileOf(0, 0));
            Assert.Null(scanner.FileOf(1, 5));
        }
    }
}