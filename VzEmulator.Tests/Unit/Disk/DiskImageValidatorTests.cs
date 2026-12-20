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