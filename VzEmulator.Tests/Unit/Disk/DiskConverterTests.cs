using System;
using System.IO;
using System.Linq;
using Xunit;
using VzEmulator.Peripherals;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Disk
{
    //The namespace's own name hides the Peripherals.Disk type from simple-name
    //lookup inside this folder, so the alias puts the type back under that name.
    using Disk = VzEmulator.Peripherals.Disk;

    //The disk converter: turning a slot-framed image into an SCP capture and
    //back again, plus the reporting the conversion pass shares with the UI.
    public class DiskConverterTests
    {
        private static void DeleteFiles(params string[] paths)
        {
            foreach (var path in paths)
                if (File.Exists(path)) File.Delete(path);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void WriteFluxImage_ProducesAValidOneRevolutionPerTrackCapture()
        {
            var dsk = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".dsk");
            var scp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".scp");
            try
            {
                File.WriteAllBytes(dsk, DiskImageFactory.BuildSlotImage(3));
                DiskConverter.WriteFluxImage(dsk, scp);

                var capture = new ScpImage(File.ReadAllBytes(scp));
                Assert.True(capture.ChecksumValid);
                Assert.Equal(1, capture.RevolutionsPerTrack);
                Assert.Equal(1, capture.Heads);
                Assert.Equal(0, capture.StartTrack);
                Assert.Equal(4, capture.EndTrack);   //the header stores lastTrack * 2, in position space
                Assert.Equal((int)ScpImage.FlagIndexMode, capture.Flags);
                Assert.Equal(3, capture.Captures.Count);
                Assert.Equal(new[] { 0, 2, 4 }, capture.Captures.Select(c => c.position));
                Assert.Equal(new[] { 0, 1, 2 }, capture.Captures.Select(c => c.trackNo));
                foreach (var track in capture.Captures)
                    Assert.NotEmpty(track.fluxValues);
            }
            finally
            {
                DeleteFiles(dsk, scp);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TheCaptureDecodesBackToTheSectorsThatWentIn()
        {
            var dsk = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".dsk");
            var scp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".scp");
            var back = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".dsk");
            try
            {
                File.WriteAllBytes(dsk, DiskImageFactory.BuildSlotImage(3));
                DiskConverter.WriteFluxImage(dsk, scp);

                var flux = new FluxDisk(new ScpImage(File.ReadAllBytes(scp)));
                flux.DecodeAll();
                Assert.True(flux.HasFlux(0));
                Assert.True(flux.HasFlux(2));
                Assert.True(flux.HasFlux(4));
                Assert.False(flux.HasFlux(6));   //only three tracks were captured

                var sectorsWritten = DiskConverter.WriteDiskImage(flux, back);
                Assert.Equal(48, sectorsWritten);

                var disk = new Disk();
                disk.LoadDiskImage(back);
                var found = disk.FindSoftSectors(quiet: true).ToList();
                //WriteDiskImage rebuilds through the sector-list constructor,
                //which formats the whole geometry: all 640 slots carry a valid
                //header, the 48 the capture held their patterns, and the other
                //592 zero data.
                Assert.Equal(640, found.Count);
                var written = found.Where(record => record.data.Any(byteValue => byteValue != 0)).ToList();
                Assert.Equal(48, written.Count);
                foreach (var record in written)
                    Assert.Equal(DiskImageFactory.Pattern(record.trackNo * 16 + record.sectorNo), record.data);
            }
            finally
            {
                DeleteFiles(dsk, scp, back);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void LayoutDescribesAFixtureDisk()
        {
            var fixture = TestPaths.Fixture("RTTest1.dsk");
            if (!File.Exists(fixture)) return;   //ROM-and-fixture-dependent test

            var disk = new Disk();
            disk.LoadDiskImage(fixture);
            var report = DiskConverter.Layout(disk);

            Assert.True(report.SectorsFound > 0);
            Assert.NotEmpty(report.Placements);
            Assert.NotEmpty(report.Summary);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void PartialSummary_ExplainsWhatWasWritten()
        {
            var disk = new Disk();
            disk.LoadDiskImage(DiskImageFactory.BuildSlotImage(1));
            var report = DiskConverter.Layout(disk);

            var summary = DiskConverter.PartialSummary(report, 8);

            Assert.Contains("Wrote 8 sectors", summary);
        }
    }
}