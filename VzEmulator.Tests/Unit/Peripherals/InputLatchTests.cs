using Xunit;
using VzEmulator;
using VzEmulator.Peripherals;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Peripherals
{
    //The input latch combines the keyboard scan and the cassette bit into the
    //byte the Z80 reads from the keyboard window, adds the refresh bit from the
    //frame counter, and raises the maskable interrupt once per frame.
    public class InputLatchTests
    {
        private const int CyclesPerLine = 226;
        private const int LinesPerFrame = 312;

        private readonly FakeInterruptEnableFlag _interrupts = new FakeInterruptEnableFlag();
        private readonly FakeAudioInput _audio = new FakeAudioInput();
        private readonly InputLatch _latch;

        public InputLatchTests()
        {
            //A real idle keyboard scans 0x3F - no key down - which is exactly
            //what the mask expects an idle bus to look like.
            _latch = new InputLatch(new Keyboard(_interrupts), _audio, _interrupts);
        }

        private byte Read()
        {
            var value = _latch.HandleMemoryRead(0x6800);
            return value.HasValue ? value.Value : (byte)0;
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void IdleScan_ReadsTheKeyBitsWithoutTheRefreshBit()
        {
            Assert.Equal(0x3F, Read());
            Assert.Equal(0x3F, _latch.Value);   //and the read stores what it returned
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void CassetteBit_PassesThroughBitSix()
        {
            _audio.CassetteByte = 0xFF;

            Assert.Equal(0x7F, Read());
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void RefreshBit_IsSetOnceTheFramePassesTheMidpoint()
        {
            Assert.False(_latch.GetRefreshBit());

            _latch.ProcessClockCycles(CyclesPerLine * 150);   //line 150 is not past it
            Assert.False(_latch.GetRefreshBit());

            _latch.ProcessClockCycles(CyclesPerLine);         //line 151 is
            Assert.True(_latch.GetRefreshBit());
            Assert.Equal(0xBF, Read());
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Interrupt_RaisedOncePerFrame_OnTheLastUsefulLine()
        {
            Assert.False(_interrupts.IsEnabled);

            _latch.ProcessClockCycles(CyclesPerLine * 305);
            Assert.False(_interrupts.IsEnabled);

            _latch.ProcessClockCycles(CyclesPerLine);         //line 306
            Assert.True(_interrupts.IsEnabled);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void FrameCounter_WrapsAtTheLastLine()
        {
            _latch.ProcessClockCycles(CyclesPerLine * 311);
            Assert.True(_latch.GetRefreshBit());              //line 311

            _latch.ProcessClockCycles(CyclesPerLine);         //312 wraps to 0
            Assert.False(_latch.GetRefreshBit());
            Assert.Equal(0x3F, Read());
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void WritesAreIgnored_ResetClearsTheStoredValue()
        {
            Read();
            Assert.Equal(0x3F, _latch.Value);

            Assert.False(_latch.HandleMemoryWrite(0x6800, 0xFF));
            Assert.Equal(0x3F, _latch.Value);

            _latch.Reset();
            Assert.Equal(0, _latch.Value);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void KeyboardScanBits_FlowThroughTheMask()
        {
            //Whatever the keyboard reports gets trimmed to the six key bits;
            //the input latch owns the cassette bit and the refresh bit.
            var scan = new FakePeripheral();
            scan.MemoryRead = _ => (byte)0x6A;
            _latch.keyboard = scan;

            Assert.Equal(0x2A, Read());

            scan.MemoryRead = _ => (byte)0xFF;
            Assert.Equal(0x3F, Read());
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TheLatch_ClaimsTheKeyboardWindow_AndNoPorts()
        {
            Assert.Equal(0x6800, _latch.MemoryRange.Item1);
            Assert.Equal(0x6FFF, _latch.MemoryRange.Item2);
            Assert.Null(_latch.PortRange);
        }
    }
}