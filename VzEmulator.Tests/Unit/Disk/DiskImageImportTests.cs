using System;
using System.Linq;
using Xunit;
using VzEmulator;
using VzEmulator.Peripherals;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Disk
{
    //The namespace's own name hides the Peripherals.Disk type from simple-name
    //lookup inside this folder, so the alias puts the type back under that name.
    using Disk = VzEmulator.Peripherals.Disk;

    //The disk-image import: the two non-standard shapes that reach the mount
    //point - a text-mode-damaged record stream and a headerless flat image -
    //and the checks, repairs and re-interleavings the import runs on them.
    public class DiskImageImportTests
    {
        [Trait("Category", Categories.Unit)]
        [Fact]
        public void IsFlatSectorImage_DecidesOnTheSizeAlone()
        {
            Assert.False(DiskImageImport.IsFlatSectorImage(null));
            Assert.True(DiskImageImport.IsFlatSectorImage(new byte[81920]));
            Assert.False(DiskImageImport.IsFlatSectorImage(new byte[99200]));
            Assert.False(DiskImageImport.IsFlatSectorImage(new byte[81919]));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void RemoveCrlfInsertions_OnlyConsumesTheInsertedCrs()
        {
            int removed;

            Assert.Null(DiskImageImport.RemoveCrlfInsertions(null, out removed));
            Assert.Equal(0, removed);

            //No 0D 0A pair anywhere: nothing to remove, image handed back untouched.
            var clean = DiskImageFactory.BuildSingleSectorStream(16);
            Assert.Null(DiskImageImport.RemoveCrlfInsertions(clean, out removed));
            Assert.Equal(0, removed);

            //One inserted CR before one LF: consumed, LF kept.
            var repaired = DiskImageImport.RemoveCrlfInsertions(new byte[] { 0x41, 0x0D, 0x0A, 0x42 }, out removed);
            Assert.Equal(1, removed);
            Assert.Equal(new byte[] { 0x41, 0x0A, 0x42 }, repaired);

            //Two CRs before one LF: only the second is the insertion.
            repaired = DiskImageImport.RemoveCrlfInsertions(new byte[] { 0x0D, 0x0D, 0x0A }, out removed);
            Assert.Equal(1, removed);
            Assert.Equal(new byte[] { 0x0D, 0x0A }, repaired);

            //A trailing CR is not an insertion - there is no LF for it to prefix.
            Assert.Null(DiskImageImport.RemoveCrlfInsertions(new byte[] { 0x41, 0x0D }, out removed));
            Assert.Equal(0, removed);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void DetectCrlfInsertions_CountsWhatAPlainTextTransferInserted()
        {
            var original = DiskImageFactory.BuildCrlfRepairStream();
            var damaged = DiskImageFactory.InsertCrlf(original);

            //Every LF in the original picked up an inserted CR ahead of it.
            var expected = original.Count(b => b == 0x0A);
            Assert.Equal(expected, DiskImageImport.DetectCrlfInsertions(damaged));

            //Nothing inserted, and nothing that removal would leave as a record stream.
            Assert.Null(DiskImageImport.DetectCrlfInsertions(original));
            Assert.Null(DiskImageImport.DetectCrlfInsertions(
                DiskImageFactory.InsertCrlf(Enumerable.Repeat((byte)0x0A, 200).ToArray())));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void IsIntactRecordStream_RejectsAnythingButAFullRunOfRecords()
        {
            Assert.False(DiskImageImport.IsIntactRecordStream(null));
            Assert.False(DiskImageImport.IsIntactRecordStream(new byte[0]));
            Assert.False(DiskImageImport.IsIntactRecordStream(DiskImageFactory.BuildSingleSectorStream(15)));

            Assert.True(DiskImageImport.IsIntactRecordStream(DiskImageFactory.BuildSingleSectorStream(16)));
            Assert.True(DiskImageImport.IsIntactRecordStream(DiskImageFactory.BuildCrlfRepairStream()));

            var flipped = DiskImageFactory.BuildSingleSectorStream(16);
            flipped[15 * DiskImageFactory.RecordSize + 30] ^= 0xFF;   //a data byte of the last record, off its checksum
            Assert.False(DiskImageImport.IsIntactRecordStream(flipped));

            flipped = DiskImageFactory.BuildSingleSectorStream(16);
            flipped[13] ^= 0xFF;                                      //the IDAM's track+sector checksum
            Assert.False(DiskImageImport.IsIntactRecordStream(flipped));

            flipped = DiskImageFactory.BuildSingleSectorStream(16);
            flipped[0] ^= 0x80;                                       //gap 1 is not gap 1
            Assert.False(DiskImageImport.IsIntactRecordStream(flipped));

            //A track number the disk does not have.
            var outOfRange = new byte[16 * DiskImageFactory.RecordSize];
            Array.Copy(DiskImageFactory.BuildRecord(40, 0, DiskImageFactory.Pattern(0)), 0, outOfRange, 0, 154);
            for (var record = 1; record < 16; record++)
                Array.Copy(DiskImageFactory.BuildRecord(record, 0, DiskImageFactory.Pattern(record)),
                           0, outOfRange, record * DiskImageFactory.RecordSize, 154);
            Assert.False(DiskImageImport.IsIntactRecordStream(outOfRange));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void RepairCrlfImage_RepacksTheStreamIntoSlotFraming()
        {
            var original = DiskImageFactory.BuildCrlfRepairStream();
            var repaired = DiskImageImport.RepairCrlfImage(DiskImageFactory.InsertCrlf(original));

            Assert.NotNull(repaired);
            Assert.Equal(99200, repaired.Length);

            //Record r of the stream becomes track r, slot 0 - appearance order.
            for (var track = 0; track < 32; track++)
                Assert.Equal(DiskImageFactory.BuildRecord(track, 0, DiskImageFactory.CrlfData()),
                             repaired.Skip(track * DiskImageFactory.TrackLength).Take(154).ToArray());

            //The formatter's trailing bytes are left zero.
            for (var track = 0; track < 40; track++)
                Assert.All(repaired.Skip(track * DiskImageFactory.TrackLength + 2464).Take(16),
                           b => Assert.Equal((byte)0, b));

            //And the repaired image mounts with its sectors intact.
            var disk = new Disk();
            disk.LoadDiskImage(repaired);
            var found = disk.FindSoftSectors(quiet: true).ToList();
            Assert.Equal(32, found.Count);
            foreach (var record in found)
                Assert.Equal(DiskImageFactory.CrlfData(), record.data);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void RepairCrlfImage_RefusesWhatIsNotADisk()
        {
            //Clean: nothing to repair.
            Assert.Null(DiskImageImport.RepairCrlfImage(DiskImageFactory.BuildSingleSectorStream(16)));

            //Seventeen records are not a whole number of tracks.
            Assert.Null(DiskImageImport.RepairCrlfImage(
                DiskImageFactory.InsertCrlf(DiskImageFactory.BuildSingleSectorStream(17))));

            //Eighteen records claiming track 0 would need seventeen slots on one track.
            var duplicateTrack = new byte[32 * DiskImageFactory.RecordSize];
            for (var record = 0; record < 18; record++)
                Array.Copy(DiskImageFactory.BuildRecord(0, 0, DiskImageFactory.Pattern(record)),
                           0, duplicateTrack, record * DiskImageFactory.RecordSize, 154);
            for (var record = 18; record < 32; record++)
                Array.Copy(DiskImageFactory.BuildRecord(record - 1, 0, DiskImageFactory.Pattern(record - 1)),
                           0, duplicateTrack, record * DiskImageFactory.RecordSize, 154);
            Assert.Null(DiskImageImport.RepairCrlfImage(DiskImageFactory.InsertCrlf(duplicateTrack)));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void FlatToSlotImage_HeadersEveryRecordAndCarriesTheData()
        {
            var flat = new byte[DiskImageImport.FlatImageSize];
            for (var track = 0; track < 40; track++)
                for (var slot = 0; slot < 16; slot++)
                    Array.Copy(DiskImageFactory.Pattern(track * 16 + slot), 0,
                               flat, (track * 16 + slot) * 128, 128);

            var slotImage = DiskImageImport.FlatToSlotImage(flat, DiskImageFactory.StandardOrder);
            Assert.Equal(99200, slotImage.Length);

            var disk = new Disk();
            disk.LoadDiskImage(slotImage);
            var found = disk.FindSoftSectors(quiet: true).ToList();
            Assert.Equal(640, found.Count);
            foreach (var record in found)
            {
                //Physical slot k held the sector the standard order names there, and
                //carried the data the flat image held at that slot.
                Assert.Equal(DiskImageFactory.Pattern(record.trackNo * 16 + DiskImageFactory.SlotOfSector(record.sectorNo)),
                             record.data);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void IsSectorOrderPermutation_NamesEachSectorExactlyOnce()
        {
            Assert.True(DiskImageImport.IsSectorOrderPermutation(DiskImageFactory.StandardOrder));
            Assert.False(DiskImageImport.IsSectorOrderPermutation(null));
            Assert.False(DiskImageImport.IsSectorOrderPermutation(new byte[15]));
            Assert.False(DiskImageImport.IsSectorOrderPermutation(new byte[17]));

            var duplicate = Enumerable.Range(0, 16).Select(i => (byte)i).ToArray();
            duplicate[15] = duplicate[0];
            Assert.False(DiskImageImport.IsSectorOrderPermutation(duplicate));

            var tooBig = Enumerable.Range(0, 16).Select(i => (byte)i).ToArray();
            tooBig[15] = 16;
            Assert.False(DiskImageImport.IsSectorOrderPermutation(tooBig));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Reinterleave_MovesSectorsWhereTheTargetOrderSays()
        {
            var consecutive = Enumerable.Range(0, 16).Select(i => (byte)i).ToArray();
            var flat = new byte[DiskImageImport.FlatImageSize];
            for (var track = 0; track < 40; track++)
                for (var slot = 0; slot < 16; slot++)
                    Array.Copy(DiskImageFactory.Pattern(track * 16 + slot), 0,
                               flat, (track * 16 + slot) * 128, 128);

            //Identity: slot k keeps the sector it already holds.
            Assert.Equal(flat, DiskImageImport.Reinterleave(flat, DiskImageFactory.StandardOrder,
                                                             DiskImageFactory.StandardOrder));

            //From consecutive, slot k ends up carrying the standard order's sector k -
            //and with it the data consecutive slot k held.
            var reordered = DiskImageImport.Reinterleave(flat, consecutive, DiskImageFactory.StandardOrder);
            for (var track = 0; track < 40; track++)
                for (var slot = 0; slot < 16; slot++)
                    Assert.Equal(DiskImageFactory.Pattern(track * 16 + DiskImageFactory.StandardOrder[slot]),
                                 reordered.Skip((track * 16 + slot) * 128).Take(128).ToArray());

            //Interleaving away and back again undoes itself.
            var back = DiskImageImport.Reinterleave(reordered, DiskImageFactory.StandardOrder, consecutive);
            Assert.Equal(flat, back);

            //Missing image or an order that is not a permutation: refused.
            Assert.Null(DiskImageImport.Reinterleave(null, consecutive, DiskImageFactory.StandardOrder));
            Assert.Null(DiskImageImport.Reinterleave(flat, null, DiskImageFactory.StandardOrder));
            Assert.Null(DiskImageImport.Reinterleave(flat, consecutive, new byte[15]));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void ReinterleaveSlotImage_MovesWholeRecordsAndRefusesBadOnes()
        {
            var standard = DiskImageFactory.BuildSlotImage(40);

            //The standard order is its own inverse here: nothing moves.
            Assert.Equal(standard, DiskImageImport.ReinterleaveSlotImage(standard, DiskImageFactory.StandardOrder));

            Assert.Null(DiskImageImport.ReinterleaveSlotImage(null, DiskImageFactory.StandardOrder));
            Assert.Null(DiskImageImport.ReinterleaveSlotImage(DiskImageFactory.BuildSlotImage(3),
                                                              DiskImageFactory.StandardOrder));
            Assert.Null(DiskImageImport.ReinterleaveSlotImage(standard, new byte[15]));

            //A record whose marker byte is wrong is not a record.
            var broken = (byte[])standard.Clone();
            broken[7] ^= 0xFF;
            Assert.Null(DiskImageImport.ReinterleaveSlotImage(broken, DiskImageFactory.StandardOrder));

            //A track holding one sector twice cannot be mapped.
            var duplicate = DiskImageFactory.BuildSlotImage(1);
            var at = 15 * DiskImageFactory.RecordSize;
            duplicate[at + 12] = 0;
            duplicate[at + 13] = 0;
            Assert.Null(DiskImageImport.ReinterleaveSlotImage(duplicate, DiskImageFactory.StandardOrder));

            //A disk captured in reverse order: slot j holds sector 15-j.
            var reversedImage = new byte[40 * DiskImageFactory.TrackLength];
            for (var track = 0; track < 40; track++)
                for (var slot = 0; slot < 16; slot++)
                    Array.Copy(DiskImageFactory.BuildRecord(track, (byte)(15 - slot),
                               DiskImageFactory.Pattern(track * 16 + slot)),
                               0, reversedImage, track * DiskImageFactory.TrackLength + slot * 154, 154);

            var reordered = DiskImageImport.ReinterleaveSlotImage(reversedImage, DiskImageFactory.StandardOrder);
            Assert.NotNull(reordered);

            var disk = new Disk();
            disk.LoadDiskImage(reordered);
            var found = disk.FindSoftSectors(quiet: true).ToList();
            Assert.Equal(640, found.Count);
            foreach (var record in found)
            {
                //Sector s of the reversed capture sat in slot 15-s and carried that
                //slot's data; the mapping moves the record whole, so the data travels
                //with it.
                Assert.Equal(DiskImageFactory.Pattern(record.trackNo * 16 + (15 - record.sectorNo)), record.data);
            }
            //Every track still holds all sixteen sectors, once each.
            foreach (var perTrack in found.GroupBy(r => r.trackNo))
                Assert.Equal(16, perTrack.Select(r => r.sectorNo).Distinct().Count());
        }

        //A 16-byte directory record as the flat image holds it: the slot order's copy
        //of sector 0's record number 'entry'.
        private static void WriteDirectoryRecord(byte[] flat, int entry, char type, string name,
                                                  int track, int sector, ushort startAddr, ushort endAddr)
        {
            var at = DiskImageFactory.SlotOfSector(0) * 128 + entry * 16;
            flat[at] = (byte)type;
            flat[at + 1] = 0x3A;
            var nameBytes = System.Text.Encoding.ASCII.GetBytes(name.PadRight(8));
            for (var b = 0; b < 8; b++)
                flat[at + 2 + b] = nameBytes[b];
            flat[at + 10] = (byte)track;
            flat[at + 11] = (byte)sector;
            flat[at + 12] = (byte)(startAddr & 0xFF);
            flat[at + 13] = (byte)(startAddr >> 8);
            flat[at + 14] = (byte)(endAddr & 0xFF);
            flat[at + 15] = (byte)(endAddr >> 8);
        }

        private static void PutSectorData(byte[] flat, int track, int sector, byte[] data)
        {
            Array.Copy(data, 0, flat, (track * 16 + DiskImageFactory.SlotOfSector(sector)) * 128, 128);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void ValidateFlatImage_EmptyImage_FindsNoDirectory()
        {
            var check = DiskImageImport.ValidateFlatImage(new byte[DiskImageImport.FlatImageSize],
                                                          DiskImageFactory.StandardOrder);

            Assert.Empty(check.Files);
            Assert.False(check.DirectorySensible);
            Assert.False(check.OrderLooksRight);
            Assert.Equal("No file directory found on track 0 - the sector order is probably wrong.", check.Summary);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void ValidateFlatImage_AWellFormedDisk_SaysTheOrderLooksRight()
        {
            var flat = new byte[DiskImageImport.FlatImageSize];
            WriteDirectoryRecord(flat, 0, 'T', "PROG", 1, 0, 0x9000, 0x90FF);
            PutSectorData(flat, 1, 0, DiskImageFactory.Pattern(16));
            for (var b = 0; b < 128; b++)
                flat[(0 * 16 + DiskImageFactory.SlotOfSector(15)) * 128 + b] = 0xFF;   //a plausible tracker

            var check = DiskImageImport.ValidateFlatImage(flat, DiskImageFactory.StandardOrder);

            Assert.True(check.DirectorySensible);
            Assert.True(check.DirectoryContiguous);
            Assert.False(check.HasFileProblems);
            Assert.True(check.TrackerPresent);
            Assert.True(check.TrackerPlausible);
            Assert.True(check.OrderLooksRight);
            Assert.Equal("The sector order looks right for this disk.", check.Summary);

            var file = Assert.Single(check.Files);
            Assert.Equal('T', file.RecordType);
            Assert.Equal("PROG", file.Name);
            Assert.Equal(1, file.StartTrack);
            Assert.Equal(0, file.StartSector);
            Assert.Equal(0x9000, file.LoadAddress);
            Assert.Equal(0x90FF, file.EndAddress);
            Assert.True(file.StartSectorHasData);
            Assert.Null(file.Problem);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void ValidateFlatImage_ProblemsNameWhatIsWrong()
        {
            var flat = new byte[DiskImageImport.FlatImageSize];
            WriteDirectoryRecord(flat, 0, 'T', "PROG", 1, 0, 0x9000, 0x90FF);   //fine
            WriteDirectoryRecord(flat, 1, 'D', "GONE", 2, 0, 0, 0);             //sector 2 holds nothing
            WriteDirectoryRecord(flat, 2, 'T', "FLYING", 40, 5, 0, 0);          //off the disk
            for (var b = 0; b < 128; b++)
                flat[(0 * 16 + DiskImageFactory.SlotOfSector(15)) * 128 + b] = 0xFF;
            PutSectorData(flat, 1, 0, DiskImageFactory.Pattern(16));

            var check = DiskImageImport.ValidateFlatImage(flat, DiskImageFactory.StandardOrder);

            Assert.Equal(3, check.Files.Count);
            Assert.True(check.HasFileProblems);
            Assert.False(check.OrderLooksRight);
            Assert.Equal("The directory parses, but some files do not start on a sector holding data.", check.Summary);

            Assert.Equal("the start sector is empty", check.Files.First(f => f.Name == "GONE").Problem);
            Assert.Equal("start position is off the disk", check.Files.First(f => f.Name == "FLYING").Problem);
            Assert.Null(check.Files.First(f => f.Name == "PROG").Problem);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void ValidateFlatImage_TrackerProblems_AreReportedSeparately()
        {
            var flat = new byte[DiskImageImport.FlatImageSize];
            WriteDirectoryRecord(flat, 0, 'T', "PROG", 1, 0, 0x9000, 0x90FF);
            PutSectorData(flat, 1, 0, DiskImageFactory.Pattern(16));

            //No tracker at all: the sector stays zero.
            var noTracker = DiskImageImport.ValidateFlatImage(flat, DiskImageFactory.StandardOrder);
            Assert.False(noTracker.TrackerPresent);
            Assert.False(noTracker.OrderLooksRight);
            Assert.Equal("The disk looks sound, but there is no tracker on track 0 sector 15.", noTracker.Summary);

            //A tracker that is not the allocation bitmap: not half zeroes.
            for (var b = 0; b < 128; b++)
                flat[(0 * 16 + DiskImageFactory.SlotOfSector(15)) * 128 + b] = 0x01;
            var implausible = DiskImageImport.ValidateFlatImage(flat, DiskImageFactory.StandardOrder);
            Assert.True(implausible.TrackerPresent);
            Assert.False(implausible.TrackerPlausible);
            Assert.False(implausible.OrderLooksRight);
            Assert.Equal("Track 0 sector 15 does not look like an allocation bitmap - the sector order is probably wrong.",
                         implausible.Summary);
        }
    }
}