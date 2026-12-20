using Xunit;
using VzEmulator.Peripherals;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Peripherals
{
    //The port latch mirrors a write on an I/O port into its own value, and -
    //when linked to another latch - copies just the masked bits across.
    public class PortLatchTests
    {
        [Trait("Category", Categories.Unit)]
        [Fact]
        public void CtorWithDefault_StartsAtTheDefaultAndRemembersIt()
        {
            var latch = new PortLatch(0x08, 0x0B, 0xA5);

            Assert.Equal(0xA5, latch.Value);
            Assert.Equal((byte)0xA5, latch.DefaultValue);
            Assert.Equal(0x08, latch.PortRange.Item1);
            Assert.Equal(0x0B, latch.PortRange.Item2);
            Assert.Null(latch.MemoryRange);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void CtorWithoutDefault_StartsAtZeroWithNoDefault()
        {
            var latch = new PortLatch(0x08, 0x0B);

            Assert.Equal(0, latch.Value);
            Assert.Null(latch.DefaultValue);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void CtorForOnePort_ClaimsJustThatPort()
        {
            var latch = new PortLatch(0x0E);

            Assert.Equal(0x0E, latch.PortRange.Item1);
            Assert.Equal(0x0E, latch.PortRange.Item2);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void PortWriteInsideTheRange_SetsTheValue()
        {
            var latch = new PortLatch(0x08, 0x0B);

            latch.HandlePortWrite(0x08, 0x5A);
            Assert.Equal(0x5A, latch.Value);

            latch.HandlePortWrite(0x0B, 0xA5);   //top of the window
            Assert.Equal(0xA5, latch.Value);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void PortWriteOutsideTheRange_IsIgnored()
        {
            var latch = new PortLatch(0x08, 0x0B);
            latch.HandlePortWrite(0x0A, 0x33);

            latch.HandlePortWrite(0x07, 0x44);
            latch.HandlePortWrite(0x0C, 0x44);

            Assert.Equal(0x33, latch.Value);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void LinkedLatch_ReceivesJustTheMaskedBits()
        {
            var linked = new FakeLatchValue { Value = 0xFF };
            var latch = new PortLatch(0x08, 0x0B);
            latch.LinkedLatch = linked;
            latch.LinkedLatchCopyMask = 0x0F;

            latch.HandlePortWrite(0x08, 0x5A);

            //0xFF keeps its high nibble (mask says so); the low nibble comes
            //from the written byte.
            Assert.Equal(0xFA, linked.Value);
            Assert.Equal(0x5A, latch.Value);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Reset_RestoresTheDefault_AndCopiesItThroughToTheLinkedLatch()
        {
            var linked = new FakeLatchValue { Value = 0xFF };
            var latch = new PortLatch(0x08, 0x0B, 0xA5);
            latch.LinkedLatch = linked;
            latch.LinkedLatchCopyMask = 0x03;

            latch.HandlePortWrite(0x08, 0x5A);
            latch.Reset();

            Assert.Equal(0xA5, latch.Value);
            //0xFF & ~0x03 keeps 0xFC; the default's low bits (0xA5 & 0x03 = 1)
            //come through.
            Assert.Equal(0xFD, linked.Value);
        }
    }
}