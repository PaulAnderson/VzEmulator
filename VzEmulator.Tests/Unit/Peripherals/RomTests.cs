using Xunit;
using VzEmulator.Peripherals;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Peripherals
{
    //The ROM device gates writes to the three ROM sockets: by default every
    //socket byte refuses the write (the return true means "blocked"), and
    //test/tooling code can open a region once to patch it. Reads never come
    //back through this device - the ROM contents live in the main image.
    public class RomTests
    {
        private static readonly ushort[] BlockedAddresses =
        {
            0x0000, 0x0100, 0x3FFF,   //main ROM area
            0x4000, 0x5000, 0x5FFF,   //DOS ROM area
            0x6000, 0x67FF            //extra ROM area
        };

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void ByDefault_EverySocketAddressBlocksWrites()
        {
            var rom = new Rom();

            foreach (var address in BlockedAddresses)
                Assert.True(rom.HandleMemoryWrite(address, 0xFF),
                    string.Format("Write to 0x{0:X4} should have been blocked", address));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void WritesAboveTheLastRomSocket_AreNotBlockedHere()
        {
            var rom = new Rom();

            //Past 0x67FF there is no ROM socket, so the write belongs to someone else.
            Assert.False(rom.HandleMemoryWrite(0x6800, 0xFF));
            Assert.False(rom.HandleMemoryWrite(0xFFFF, 0xFF));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void OpeningTheMainRegion_LetsItsWritesThrough()
        {
            var rom = new Rom();
            rom.SetRomRegionWritable(0, true);

            Assert.False(rom.HandleMemoryWrite(0x0000, 0xFF));
            Assert.False(rom.HandleMemoryWrite(0x0100, 0xFF));
            Assert.False(rom.HandleMemoryWrite(0x3FFF, 0xFF));   //top of region 0

            //The other sockets stay locked.
            Assert.True(rom.HandleMemoryWrite(0x4000, 0xFF));
            Assert.True(rom.HandleMemoryWrite(0x6000, 0xFF));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TheSocketBoundaries_FallWhereTheSocketLayoutSays()
        {
            var rom = new Rom();

            //Region 1 (DOS) covers 0x4000-0x5FFF; region 2 (extra) 0x6000-0x67FF.
            rom.SetRomRegionWritable(1, true);
            Assert.False(rom.HandleMemoryWrite(0x4000, 0xFF));
            Assert.False(rom.HandleMemoryWrite(0x5FFF, 0xFF));
            Assert.True(rom.HandleMemoryWrite(0x3FFF, 0xFF));    //still region 0
            Assert.True(rom.HandleMemoryWrite(0x6000, 0xFF));    //already region 2

            rom.SetRomRegionWritable(2, true);
            Assert.False(rom.HandleMemoryWrite(0x6000, 0xFF));
            Assert.False(rom.HandleMemoryWrite(0x67FF, 0xFF));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Reads_NeverAnswer()
        {
            var rom = new Rom();

            Assert.Null(rom.HandleMemoryRead(0x0000));
            Assert.Null(rom.HandleMemoryRead(0x67FF));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TheDevice_ClaimsTheRomImageRange_AndNoPorts()
        {
            var rom = new Rom();

            Assert.Equal(0, rom.MemoryRange.Item1);
            Assert.Equal(0x67FF, rom.MemoryRange.Item2);
            Assert.Null(rom.PortRange);
        }
    }
}