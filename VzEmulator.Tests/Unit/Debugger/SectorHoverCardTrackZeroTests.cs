using Xunit;
using VzEmulator.Debugger;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Debugger
{
    //Track 0's sectors carry the file system's own map - the directory and the
    //allocation table - and the card labels and renders them by sector number. The
    //sector a slot holds depends on the interleave (under the stock one slot 13
    //holds sector 15), so the classification these tests pin is what keeps the
    //bitmap's card from being read as binary.
    public class SectorHoverCardTrackZeroTests
    {
        [Fact]
        [Trait("Category", Categories.Unit)]
        public void SectorsZeroThroughFourteen_AreDirectorySectors()
        {
            for (var sector = 0; sector <= 14; sector++)
            {
                Assert.True(SectorHoverCard.IsDirectorySector(sector));
                Assert.False(SectorHoverCard.IsAllocationSector(sector));
            }
        }

        [Fact]
        [Trait("Category", Categories.Unit)]
        public void SectorFifteen_IsTheAllocationTable()
        {
            Assert.True(SectorHoverCard.IsAllocationSector(15));
            Assert.False(SectorHoverCard.IsDirectorySector(15));
        }

        [Fact]
        [Trait("Category", Categories.Unit)]
        public void DirectoryFileCount_CountsTheLettersAndStopsAtTheFirstOtherRecord()
        {
            //Two file records then a zero (the directory's end): two files.
            var data = new byte[128];
            data[0] = (byte)'T';     // Text
            data[16] = (byte)'B';    // Binary
            Assert.Equal(2, SectorHoverCard.DirectoryFileCount(data));

            //A record type outside the letters ends the count where the record does.
            data[32] = 0x01;         // a skip record
            Assert.Equal(2, SectorHoverCard.DirectoryFileCount(data));

            //Bitmap-shaped bytes - a sector that is not the directory's at all.
            var notDirectory = new byte[128];
            for (var i = 0; i < notDirectory.Length; i++)
                notDirectory[i] = 0x80;
            Assert.Equal(0, SectorHoverCard.DirectoryFileCount(notDirectory));
        }
    }
}