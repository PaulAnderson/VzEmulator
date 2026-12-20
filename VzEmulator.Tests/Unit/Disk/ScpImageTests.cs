using System;
using System.IO;
using System.Linq;
using Xunit;
using VzEmulator.Peripherals;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Disk
{
    //The SCP parser: header guards, the geometry the header declares, track-block
    //flux decoding (including spacer folding and multi-revolution tracks), and the
    //header checksum.
    public class ScpImageTests
    {
        [Trait("Category", Categories.Unit)]
        [Fact]
        public void IsScpFormat_RecognisesOnlyTheThreeLetterSignature()
        {
            Assert.True(ScpImage.IsScpFormat(DiskImageFactory.ScpHeader()));

            var wrong = new byte[20];
            wrong[0] = (byte)'S'; wrong[1] = (byte)'C'; wrong[2] = (byte)'X';
            Assert.False(ScpImage.IsScpFormat(wrong));

            //Three bytes is not enough to hold even a signature plus the header length.
            Assert.False(ScpImage.IsScpFormat(new byte[] { (byte)'S', (byte)'C', (byte)'P' }));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void IsScpFile_ChecksTheHeaderOnDisk()
        {
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".scp");
            try
            {
                File.WriteAllBytes(path, DiskImageFactory.ScpHeader());
                Assert.True(ScpImage.IsScpFile(path));

                File.WriteAllBytes(path, new byte[20]);
                Assert.False(ScpImage.IsScpFile(path));
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Ctor_RejectsBadHeaders()
        {
            Assert.Throws<Exception>(() => new ScpImage(new byte[20]));
            Assert.Throws<Exception>(() => new ScpImage(DiskImageFactory.ScpHeader(revolutions: 9)));
            Assert.Throws<Exception>(() => new ScpImage(DiskImageFactory.ScpHeader(flags: ScpImage.FlagExtended)));
            Assert.Throws<Exception>(() => new ScpImage(DiskImageFactory.ScpHeader(cellWidth: 1)));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void AMinimalValidCapture_ParsesTheDeclaredGeometry()
        {
            var capture = new ScpImage(DiskImageFactory.ScpHeader());

            Assert.True(capture.ChecksumValid);   //a zero checksum means "none declared"
            Assert.Equal(1, capture.RevolutionsPerTrack);
            Assert.Equal(0, capture.StartTrack);
            Assert.Equal(0, capture.EndTrack);
            Assert.Equal(1, capture.Heads);
            Assert.Equal(0, capture.PrimarySide);
            Assert.False(capture.TwoSidesCaptured);
            Assert.Equal(1, capture.SidesPresent);
            Assert.Equal(0, capture.PositionsPresent);
            Assert.True(capture.IndexAtCaptureStart);
            Assert.Equal(25, capture.ResolutionUnitNs);   //(0 + 1) * 25
            Assert.Empty(capture.Captures);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void SingleRevolutionTrack_FoldsSpacersIntoFluxValues()
        {
            //A raw 0 flux value means a spacer: 65536 units that carry no edges,
            //folded into the next value rather than emitted.
            var capture = new ScpImage(DiskImageFactory.ScpWithSingleTrack(0, 0, new[] { 100, 0, 200 }));

            Assert.Equal(1, capture.Captures.Count);
            var track = capture.Captures.Single();
            Assert.Equal(0, track.position);
            Assert.Equal(0, track.halfStep);
            Assert.Equal(0, track.trackNo);
            Assert.Equal(0, track.side);
            Assert.Equal(3, track.fluxCount);
            Assert.Equal(new[] { 100, 65736 }, track.fluxValues);
            Assert.Equal(8150000, track.indexTimeUnits);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TwoRevolutions_KeepTheirOwnFluxAndTiming()
        {
            var capture = new ScpImage(DiskImageFactory.ScpWithTwoRevolutions(
                0, 0, new[] { 100, 200 }, new[] { 300, 400 }, 8000000, 8100000));

            var track = capture.Captures.Single();
            Assert.Equal(2, track.fluxCount);
            Assert.Equal(new[] { 100, 200 }, track.fluxValues);          //the first revolution only
            Assert.Equal(8000000, track.indexTimeUnits);
            Assert.Equal(2, track.revolutionValues.Count);
            Assert.Equal(new[] { 100, 200 }, track.revolutionValues[0]);
            Assert.Equal(new[] { 300, 400 }, track.revolutionValues[1]);
            Assert.Equal(new[] { 8000000, 8100000 }, track.revolutionDurations);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void HeaderChecksum_WhenDeclared_MustMatchTheFile()
        {
            var capture = DiskImageFactory.ScpHeader();
            //Table entry 0 points at the all-zero block right after the table;
            //ParseTrack skips it quietly, so the capture list stays empty.
            capture[0x10] = 0x10;
            capture[0x11] = 0x01;

            var sum = 0;
            for (var i = ScpImage.HeaderLength; i < capture.Length; i++)
                sum += capture[i];
            capture[0x0C] = (byte)(sum & 0xFF);
            capture[0x0D] = (byte)(sum >> 8);

            var withChecksum = new ScpImage(capture);
            Assert.True(withChecksum.ChecksumValid);
            Assert.Empty(withChecksum.Captures);

            capture[0x0C] ^= 0xFF;
            Assert.False(new ScpImage(capture).ChecksumValid);
        }
    }
}