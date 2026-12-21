using System;
using System.IO;
using System.Linq;
using Xunit;
using VzEmulator.Peripherals;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Disk
{
    //The disk-image validator: what it finds in clean, blank, truncated and
    //corrupted images, and when its repair pass has something to work with.
    public class DiskImageValidatorTests
    {
        private static bool HasKind(DiskValidationReport report, DiskFindingKind kind)
        {
            return report.Findings.Any(f => f.Kind == kind);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Validate_NullOrEmpty_IsTheTruncatedImage()
        {
            var nullReport = DiskImageValidator.Validate(null, "null.dsk");
            Assert.True(nullReport.HasErrors);
            var finding = Assert.Single(nullReport.Findings);
            Assert.Equal(DiskFindingKind.TruncatedImage, finding.Kind);
            Assert.Equal(DiskFindingSeverity.Error, finding.Severity);

            var emptyReport = DiskImageValidator.Validate(new byte[0], "empty.dsk");
            Assert.True(emptyReport.HasErrors);
            finding = Assert.Single(emptyReport.Findings);
            Assert.Equal(DiskFindingKind.TruncatedImage, finding.Kind);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Validate_BlankImage_WarnsButDoesNotError()
        {
            var report = DiskImageValidator.Validate(new byte[99200], "blank.dsk");

            Assert.False(report.HasErrors);
            Assert.True(HasKind(report, DiskFindingKind.MissingIdam));
            Assert.Equal(DiskFindingSeverity.Warning, report.WorstSeverity);
            Assert.False(report.RepairAvailable);   //nothing readable, nothing to rebuild from
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Validate_CleanImage_FindsNothingAndCanStillRepair()
        {
            var report = DiskImageValidator.Validate(DiskImageFactory.BuildSlotImage(40), "clean.dsk");

            Assert.False(report.HasErrors);
            Assert.Empty(report.Findings);
            Assert.True(report.RepairAvailable);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Validate_FlippedDataByte_FailsTheDataChecksum()
        {
            var image = DiskImageFactory.BuildSlotImage(40);
            image[5 * DiskImageFactory.TrackLength
                  + DiskImageFactory.SlotOfSector(3) * DiskImageFactory.RecordSize + 30] ^= 0xFF;

            var report = DiskImageValidator.Validate(image, "corrupt.dsk");

            Assert.True(report.HasErrors);
            Assert.True(HasKind(report, DiskFindingKind.DataChecksumFail));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Validate_CorruptedIdamChecksum_FailsTheHeaderCheck()
        {
            var image = DiskImageFactory.BuildSlotImage(40);
            image[7 * DiskImageFactory.TrackLength
                  + DiskImageFactory.SlotOfSector(1) * DiskImageFactory.RecordSize + 13] ^= 0xFF;

            var report = DiskImageValidator.Validate(image, "corrupt.dsk");

            Assert.True(report.HasErrors);
            Assert.True(HasKind(report, DiskFindingKind.IdamChecksumFail));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Validate_ImageEndingMidTrack_IsTruncated()
        {
            //5000 bytes is 2 tracks plus 224 bytes - the middle of a sector record.
            var report = DiskImageValidator.Validate(
                DiskImageFactory.BuildSlotImage(40).Take(5000).ToArray(), "short.dsk");

            Assert.True(report.HasErrors);
            Assert.True(HasKind(report, DiskFindingKind.TruncatedImage));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Repair_KeepsTheSectorsThatSurvived()
        {
            var image = DiskImageFactory.BuildSlotImage(40);
            image[9 * DiskImageFactory.TrackLength
                  + DiskImageFactory.SlotOfSector(7) * DiskImageFactory.RecordSize + 40] ^= 0xFF;

            var repaired = DiskImageValidator.Repair(image, "repair.dsk");

            Assert.NotNull(repaired);
            Assert.Equal(99200, repaired.Length);
            Assert.False(DiskImageValidator.Validate(repaired, "repair.dsk").HasErrors);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Repair_GivesUpWhenThereIsNothingToKeep()
        {
            Assert.Null(DiskImageValidator.Repair(null, "null.dsk"));
            Assert.Null(DiskImageValidator.Repair(new byte[0], "empty.dsk"));
            Assert.Null(DiskImageValidator.Repair(new byte[99200], "blank.dsk"));

            var garbage = new byte[99200];
            for (var i = 0; i < garbage.Length; i++) garbage[i] = 0xFF;
            Assert.Null(DiskImageValidator.Repair(garbage, "garbage.dsk"));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Validate_DamagedImage_ReportsWhatRecoveryCanRebuild()
        {
            var image = DiskImageFactory.BuildSlotImage(40);
            image[5 * DiskImageFactory.TrackLength
                  + DiskImageFactory.SlotOfSector(3) * DiskImageFactory.RecordSize + 30] ^= 0xFF;

            var report = DiskImageValidator.Validate(image, "corrupt.dsk");

            //Every sector but the one whose data byte flipped.
            Assert.Equal(639, report.RecoverableSectors.Count);
            Assert.All(report.RecoverableSectors, r => Assert.True(r.InSlot));
            Assert.True(report.RepairAvailable);

            //One informational row per track that holds something, naming its sectors.
            var recoveryRows = report.Findings.Where(f => f.Kind == DiskFindingKind.RecoverableSectors).ToList();
            Assert.NotEmpty(recoveryRows);
            Assert.All(recoveryRows, f => Assert.Equal(DiskFindingSeverity.Informational, f.Severity));
            var track5 = Assert.Single(recoveryRows, r => r.TrackNo == 5);
            Assert.Contains("15 verified sectors", track5.Detail);
            Assert.Contains("recovery mode can rebuild 639 sectors", report.Summary);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Validate_ImageShortByTheTrailingGap_IsANoteNotAProblem()
        {
            //99,184 bytes: a stock 40-track image missing only the 16 formatter
            //bytes that trail track 39's last record - what the old writers left
            //behind, and the truncated images that report "ends 2464 bytes into
            //track 39". The final record is complete; only the gap is gone.
            var image = DiskImageFactory.BuildSlotImage(40).Take(99184).ToArray();

            var report = DiskImageValidator.Validate(image, "short.dsk");

            //A note, not a problem: the mount gate passes and the image mounts as
            //it stands, zero-filled out to the stock size.
            Assert.False(report.HasErrors);
            Assert.True(report.WorstSeverity < DiskFindingSeverity.Warning);
            Assert.DoesNotContain(report.Findings, f => f.Kind == DiskFindingKind.TruncatedImage);
            Assert.Contains("No problems found", report.Summary);

            var note = Assert.Single(report.Findings, f => f.Kind == DiskFindingKind.MissingTrailingGap);
            Assert.Equal(DiskFindingSeverity.Informational, note.Severity);
            Assert.Contains("16 bytes short", note.Detail);

            //The rebuild path still produces the same full-size image from it.
            var repaired = DiskImageValidator.Repair(image, "short.dsk");

            Assert.NotNull(repaired);
            Assert.Equal(99200, repaired.Length);
            var after = DiskImageValidator.Validate(repaired, "short.dsk");
            Assert.False(after.HasErrors);
            Assert.Contains("640 sectors readable", after.Summary);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Validate_ImageShortByMoreThanTheGap_IsStillTruncated()
        {
            //One byte more of shortfall than the gap can absorb: the final record
            //would no longer be complete, so this is the error it always was.
            var image = DiskImageFactory.BuildSlotImage(40).Take(99184 - 1).ToArray();

            var report = DiskImageValidator.Validate(image, "short.dsk");

            Assert.True(report.HasErrors);
            Assert.Equal(DiskFindingKind.TruncatedImage, Assert.Single(report.Findings,
                f => f.Kind == DiskFindingKind.TruncatedImage).Kind);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Repair_PutsASectorFoundOutsideItsSlot_BackInItsSlot()
        {
            //One track holding one valid record, parked at offset 100 - in the
            //gap between slots, where no sector belongs. Recovery reads it there
            //and rebuilds it into the slot the interleave gives sector 5.
            var image = new byte[DiskImageFactory.TrackLength];
            Array.Copy(DiskImageFactory.BuildRecord(0, 5, DiskImageFactory.Pattern(5)),
                       0, image, 100, DiskImageFactory.RecordSize);

            var report = DiskImageValidator.Validate(image, "odd.dsk");
            var recovered = Assert.Single(report.RecoverableSectors);
            Assert.Equal(5, recovered.SectorNo);
            Assert.False(recovered.InSlot);

            var repaired = DiskImageValidator.Repair(image, "odd.dsk");

            Assert.NotNull(repaired);
            Assert.Equal(99200, repaired.Length);
            Assert.False(DiskImageValidator.Validate(repaired, "odd.dsk").HasErrors);
            int slot = Array.IndexOf(DiskImageFactory.StandardOrder, (byte)5);
            Assert.Equal(DiskImageFactory.Pattern(5),
                repaired.Skip(slot * DiskImageFactory.RecordSize + DiskImageFactory.DataAt).Take(128).ToArray());
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Repair_CountsADuplicateSectorOnceAndKeepsTheFirstCopy()
        {
            //Track 0 sector 0 twice: once in its slot, once in the gap behind it
            //(far enough along that the two records do not overlap). Recovery
            //claims the sector once, with the first copy in file order.
            var image = new byte[DiskImageFactory.TrackLength];
            Array.Copy(DiskImageFactory.BuildRecord(0, 0, DiskImageFactory.Pattern(1)),
                       0, image, 0, DiskImageFactory.RecordSize);
            Array.Copy(DiskImageFactory.BuildRecord(0, 0, DiskImageFactory.Pattern(2)),
                       0, image, 160, DiskImageFactory.RecordSize);

            var report = DiskImageValidator.Validate(image, "dupe.dsk");
            Assert.Single(report.RecoverableSectors);

            var repaired = DiskImageValidator.Repair(image, "dupe.dsk");
            Assert.NotNull(repaired);
            int slot = Array.IndexOf(DiskImageFactory.StandardOrder, (byte)0);
            Assert.Equal(DiskImageFactory.Pattern(1),
                repaired.Skip(slot * DiskImageFactory.RecordSize + DiskImageFactory.DataAt).Take(128).ToArray());
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Validate_CleanImage_OfferedNoRecovery()
        {
            //A clean image needs no recovery: nothing is scattered, nothing is
            //lost, and the report stays silent about the offer.
            var report = DiskImageValidator.Validate(DiskImageFactory.BuildSlotImage(40), "clean.dsk");

            Assert.Empty(report.RecoverableSectors);
            Assert.DoesNotContain(report.Findings, f => f.Kind == DiskFindingKind.RecoverableSectors);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Validate_ScpTheParserRejects_IsRejected()
        {
            var report = DiskImageValidator.Validate(DiskImageFactory.ScpHeader(revolutions: 9), "bad.scp");

            Assert.True(report.HasErrors);
            Assert.True(HasKind(report, DiskFindingKind.ScpHeaderRejected));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Validate_ScpWithNoTrackTableEntries_IsInvalid()
        {
            var report = DiskImageValidator.Validate(DiskImageFactory.ScpHeader(), "empty.scp");

            Assert.True(report.HasErrors);
            Assert.True(HasKind(report, DiskFindingKind.ScpTableEntryInvalid));
        }
    }
}