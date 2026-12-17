using System;
using System.Threading;

namespace VzEmulator.Peripherals
{
    //The cartridge's entire hardware, in one class: two memory registers and the
    //bit-level protocol between them and a byte-oriented Rs232Link. Every uncertain
    //hardware decision (polarity, delimiter, bit period, 7-bit packing) lives here,
    //so a wrong guess is a constants-only fix.
    //
    //Register contract, from the v1.6 disassembly (Downloads\RS232v1.6_6000.txt):
    // - Read 0x5000 (bit 7): receive line level. Idle is HIGH; the receiver
    //   (sub_628F via sub_631D) treats LOW as "a start bit is arriving".
    // - Write 0x5800: transmit line. sub_62C6 writes 0xFF before every character,
    //   then data bits LSB-first as 0x00/0x80, then a parity write if parity is on,
    //   then 1-2 stop writes of 0x00 - each paced by the ROM's software delay.
    // - Format settings live in guest RAM, and unlike the original plan assumed,
    //   the device CAN read them, through the memory accessor: 0x8031 data bits
    //   ('7'/'8'), 0x8049 stop bits ('1'/'2'), 0x8061 parity ('N'/'E'/'O').
    //   Invalid values fall back to the ROM's own initial values (8/N/1).
    //
    //Because the transmitter always writes the 0xFF delimiter first, and only ever
    //writes 0xFF/0x00/0x80, frame boundaries are 100% deterministic - no timeout
    //inference is needed on either side.
    //
    //Thread rules: ReadLine/HandleWrite/ProcessClockCycles run on the CPU thread
    //only, so none of them lock. Bytes from the far end wait in the link's bounded
    //queue; ProcessClockCycles pulls them at the cartridge's own bit period.
    //
    //Receive quirk, matched rather than fixed: sub_628F samples bit 7 of 0x5000
    //exactly 7 times regardless of the parity/stop settings - the ROM's receiver
    //always packs 7 data bits LSB-first. The 8th position carries only the parity
    //level the ROM never reads.
    internal class Rs232Registers
    {
        internal const ushort DataBitsAddress = 0x8031;
        internal const ushort StopBitsAddress = 0x8049;
        internal const ushort ParityAddress = 0x8061;

        //T-states of the ROM's inter-bit delay (sub_6323: two nested sub_632E
        //delays plus call overhead) - ~2.2 ms, i.e. ~445 baud at 3.5469 MHz. Using
        //the ROM's own period keeps every sampling window honest: the receiver's
        //first sample lands ~1.5 periods after the line goes low, mid data-bit 0.
        internal const int BitPeriodCycles = 7974;

        internal const byte IdleLine = 0x80;           //bit 7 set = line high
        private const byte BitOneLevel = 0x80;
        private const byte BitZeroLevel = 0x00;
        private const byte Delimiter = 0xFF;           //written before every character

        private readonly IMemoryAccessor _memory;
        private readonly Rs232Link _link;

        //Receive state (CPU thread). Bit positions: 0 = start (low),
        //1..7 = data bits LSB-first, 8 = parity position (ROM never samples it).
        private bool _rxActive;
        private byte _rxValue;
        private int _rxBitIndex;
        private int _rxBitCount;                       //8 with no parity, 9 with
        private int _rxCyclesLeft;

        //Transmit state (CPU thread), one frame at a time, opened by the delimiter.
        private bool _txFrameOpen;
        private bool _txSettingsLoaded;
        private byte _txValue;
        private int _txBitIndex;                       //data bits accumulated so far
        private int _txDataBits;
        private int _txStopRemaining;
        private bool _txParityOn;
        private bool _txParityWritten;

        private long _rxBytes;
        private long _txBytes;

        //Characters the framer actually put on the wire, and characters it actually
        //pulled off the link. (Link-level drop counts live on the link.)
        public long SentBytes => _txBytes;
        public long ReceivedBytes => _rxBytes;
        public long DroppedBytes => _link.DroppedBytes;

        public Rs232Registers(IMemoryAccessor memory, Rs232Link link)
        {
            _memory = memory;
            _link = link;
        }

        //Bit 7 of the value returned for reads of the receive register: the current
        //line level. All other bits are zero.
        public byte ReadLine()
        {
            if (!_rxActive) return IdleLine;
            return CurrentReceiveBitIsSet() ? IdleLine : BitZeroLevel;
        }

        private bool CurrentReceiveBitIsSet()
        {
            if (_rxBitIndex == 0) return false;                            //start bit: low
            if (_rxBitIndex <= 7) return (_rxValue & (1 << (_rxBitIndex - 1))) != 0;
            return EvenParityOfDataBits();                                 //parity position
        }

        //Even parity over the 7 bits the ROM's receiver actually collects.
        private bool EvenParityOfDataBits()
        {
            bool parity = false;
            for (int i = 0; i < 7; i++)
                if ((_rxValue & (1 << i)) != 0) parity = !parity;
            return parity;
        }

        //Advances the receive bit stream by the T-states the CPU just executed, and
        //starts a new character whenever the line is idle and the link has a byte.
        //The link's bounded queue absorbs far-end bursts; the line advances only at
        //the cartridge's own bit period, which is the honest flow control for a port
        //with no CTS/RTS lines.
        public void ProcessClockCycles(int periodLengthInCycles)
        {
            if (_rxActive)
            {
                _rxCyclesLeft -= periodLengthInCycles;
                while (_rxCyclesLeft <= 0)
                {
                    _rxBitIndex++;
                    _rxCyclesLeft += BitPeriodCycles;
                    if (_rxBitIndex >= _rxBitCount)
                    {
                        _rxActive = false;                                  //line back to idle
                        return;
                    }
                }
            }
            if (!_rxActive && _link.TryReceive(out byte value))
            {
                _rxValue = value;
                _rxBitIndex = 0;
                _rxCyclesLeft = BitPeriodCycles;
                _rxBitCount = ParitySettingEnabled() ? 9 : 8;
                _rxActive = true;
                _rxBytes++;
            }
        }

        //Every write the device sees (0x5800-0x5FFF): the framer's entire input.
        //The 0xFF delimiter re-synchronises before every character; the writes that
        //follow are data bits (LSB-first), then parity (if on), then stop bits -
        //counts read live from guest memory at the frame's first data write.
        public void HandleWrite(byte value)
        {
            if (value == Delimiter)
            {
                _txFrameOpen = true;
                _txSettingsLoaded = false;
                _txValue = 0;
                _txBitIndex = 0;
                _txParityWritten = false;
                return;
            }
            if (!_txFrameOpen || (value != BitOneLevel && value != BitZeroLevel)) return;

            if (!_txSettingsLoaded)
            {
                _txDataBits = ReadDataBitsSetting();
                _txStopRemaining = ReadStopBitsSetting();
                _txParityOn = ReadParitySetting() != 'N';
                _txSettingsLoaded = true;
            }
            if (_txBitIndex < _txDataBits)
            {
                if (value == BitOneLevel) _txValue |= (byte)(1 << _txBitIndex);
                _txBitIndex++;
                return;
            }
            if (_txParityOn && !_txParityWritten)
            {
                _txParityWritten = true;
                return;
            }
            if (_txStopRemaining > 0 && --_txStopRemaining == 0)
            {
                _link.Send(_txValue);
                _txFrameOpen = false;
                _txBytes++;
            }
        }

        public void Reset()
        {
            //Reset clears the framer's half-finished state, not the wire: bytes
            //already queued on the link stay queued across a machine reset.
            _rxActive = false;
            _rxValue = 0;
            _rxBitIndex = 0;
            _rxBitCount = 0;
            _rxCyclesLeft = 0;
            _txFrameOpen = false;
            _txSettingsLoaded = false;
            _txValue = 0;
            _txBitIndex = 0;
            _txDataBits = 8;
            _txStopRemaining = 1;
            _txParityOn = false;
            _txParityWritten = false;
        }

        private int ReadDataBitsSetting()
        {
            byte value = ReadByteFromGuestMemory(DataBitsAddress);
            return (value == (byte)'7' || value == (byte)'8') ? value - (byte)'0' : 8;
        }

        private int ReadStopBitsSetting()
        {
            byte value = ReadByteFromGuestMemory(StopBitsAddress);
            return (value == (byte)'1' || value == (byte)'2') ? value - (byte)'0' : 1;
        }

        private byte ReadParitySetting()
        {
            byte value = ReadByteFromGuestMemory(ParityAddress);
            return (value == (byte)'E' || value == (byte)'O') ? value : (byte)'N';
        }

        private bool ParitySettingEnabled() => ReadParitySetting() != (byte)'N';

        private byte ReadByteFromGuestMemory(ushort address)
        {
            int size = _memory.Size;
            if (address < 0 || address >= size) return 0;
            return _memory[address];
        }
    }
}