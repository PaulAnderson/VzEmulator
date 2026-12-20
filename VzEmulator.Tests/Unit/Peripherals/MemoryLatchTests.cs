using Xunit;
using VzEmulator.Peripherals;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Peripherals
{
    //The output latch: writes inside the 0x6800-0x6FFF window set the value the
    //machine's output devices read; reads never come back through it.
    public class MemoryLatchTests
    {
        [Trait("Category", Categories.Unit)]
        [Fact]
        public void WriteInsideTheRange_SetsTheValue_AndNeverClaimsTheBus()
        {
            var latch = new MemoryLatch();

            Assert.False(latch.HandleMemoryWrite(0x6800, 0x5A));
            Assert.Equal(0x5A, latch.Value);

            Assert.False(latch.HandleMemoryWrite(0x6FFF, 0xA5));   //top of the window
            Assert.Equal(0xA5, latch.Value);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void WriteOutsideTheRange_IsIgnored()
        {
            var latch = new MemoryLatch();
            latch.Value = 0x11;

            latch.HandleMemoryWrite(0x67FF, 0x22);
            latch.HandleMemoryWrite(0x7000, 0x22);

            Assert.Equal(0x11, latch.Value);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Reads_NeverAnswer()
        {
            var latch = new MemoryLatch();
            latch.Value = 0x5A;

            Assert.Null(latch.HandleMemoryRead(0x6800));
            Assert.Equal(0x5A, latch.Value);   //and reading does not disturb the value
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Reset_ClearsTheLatch()
        {
            var latch = new MemoryLatch();
            latch.HandleMemoryWrite(0x6800, 0xFF);

            latch.Reset();

            Assert.Equal(0, latch.Value);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TheLatch_ClaimsTheOutputWindow_AndNoPorts()
        {
            var latch = new MemoryLatch();

            Assert.Equal(0x6800, latch.MemoryRange.Item1);
            Assert.Equal(0x6FFF, latch.MemoryRange.Item2);
            Assert.Null(latch.PortRange);
        }
    }
}