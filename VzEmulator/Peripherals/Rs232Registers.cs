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
    //   then data bits LSB-first (a 1 written as 0x00, a 0 as 0x80), then a parity
    //   write if parity is on, then 1-2 stop writes of 0x00 - each paced by the
    //   ROM's software delay.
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
    //always packs 7 data bits LSB-first. The 8th position only idles; it is
    //never sampled, so its level must never be a spurious start edge.
    internal class Rs232Registers
    {
        internal const ushort DataBitsAddress = 0x8031;
        internal const ushort StopBitsAddress = 0x8049;
        internal const ushort ParityAddress = 0x8061;

        //T-states between the guest receiver's bit samples, counted from the v1.6
        //listing: sub_628F pre-waits one sub_632E (5577) plus one sub_6323 (11224)
        //= 16801, then samples at sub_6323 + loop overhead = 11297 per bit. Using
        //the guest's own interval keeps the sampling windows aligned with zero
        //drift: its first sample lands mid data-bit 0, and the line must stay low
        //only one period so that sample finds the bit, not the start. ~314 baud.
        //
        //These delay constants are the empirically validated set: with them an
        //isolated character always decodes, which it could not do at any smaller
        //bit period (the first sample would land a whole bit early). A fresh
        //hand-count of the pure register loops comes out ~1.4x smaller; whatever
        //the Z80 core actually charges, the guest's own cadence is what these
        //constants model, and that cadence is what the gate below is sized from.
        internal const int BitPeriodCycles = 11297;

        //Worst-case cycles from a receive edge until the guest is back in the idle
        //poll loop, in the same validated constants: detection latency (under one
        //poll period, <= 5793 - the same fact that makes isolated characters
        //always decode), sub_628F (~101500), printing including a screen scroll
        //(sub_6404 ldirs 480 + 31 bytes, ~11500), the keyboard scan (~2500), and
        //margin for the optional printer-echo path (flag 80DF, off by default).
        //
        //A new frame may not begin before this has elapsed since the last busy
        //event. An edge that lands inside the guest's busy window is seen mid-
        //frame when it returns to polling, and the receiver locks onto mid-frame
        //bit positions - a phantom character plus garbling for everything after,
        //exactly the "first character of each line works, the rest garble" bug.
        //Holding the line idle until the gate opens defers the byte instead (the
        //link's bounded queue absorbs the wait), so nothing is ever garbled.
        internal const int GuestBusyAfterReceiveCycles = 130000;

        //Same idea for the transmit side: sub_62C6 paces every write with its own
        //software delay, so from the 0xFF delimiter the guest is busy ~113000
        //cycles at 8N1 (more with parity or a second stop bit) and never polls the
        //line. A frame started inside that window would be seen mid-frame when it
        //returns; the delimiter re-arms the gate from the far end's perspective.
        internal const int GuestBusyAfterTransmitCycles = 150000;

        internal const byte IdleLine = 0x80;           //bit 7 set = line high
        //The transmitter's write convention is INVERTED relative to the receiver's:
        //sub_62C6 writes 0x00 for a data bit of 1 and 0x80 for 0 (the TX half of an
        //inverting transceiver), while sub_628F packs a HIGH line sample as 1.
        private const byte TxDataOne = 0x00;
        private const byte TxDataZero = 0x80;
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

        //Device-local cycle clock, and the earliest moment a new frame may start.
        //Both busy events - a receive edge and a transmit delimiter - push the
        //gate forward; ProcessClockCycles only opens a frame once it has elapsed.
        private long _cyclesObserved;
        private long _guestBusyUntil;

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
            return CurrentReceiveBitIsSet() ? IdleLine : (byte)0x00;
        }

        //A HIGH sample packs as 1 in sub_628F. The parity position always idles
        //HIGH: the ROM never samples it, and driving it LOW would look like a
        //start bit and lure sub_631D into a phantom character.
        private bool CurrentReceiveBitIsSet()
        {
            if (_rxBitIndex == 0) return false;                            //start bit: low
            if (_rxBitIndex <= 7) return (_rxValue & (1 << (_rxBitIndex - 1))) != 0;
            return true;
        }

        //Advances the receive bit stream by the T-states the CPU just executed, and
        //starts a new character whenever the line is idle, the guest's own busy
        //window has elapsed, and the link has a byte. The link's bounded queue
        //absorbs far-end bursts; the line advances only at the cartridge's own bit
        //period, and never inside a window where the guest could miss the start
        //edge - the honest flow control for a port with no CTS/RTS lines.
        public void ProcessClockCycles(int periodLengthInCycles)
        {
            _cyclesObserved += periodLengthInCycles;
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
            if (!_rxActive && _cyclesObserved >= _guestBusyUntil && _link.TryReceive(out byte value))
            {
                _rxValue = value;
                _rxBitIndex = 0;
                _rxCyclesLeft = BitPeriodCycles;
                _rxBitCount = ParitySettingEnabled() ? 9 : 8;
                _rxActive = true;
                _rxBytes++;
                _guestBusyUntil = _cyclesObserved + GuestBusyAfterReceiveCycles;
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
                //The guest is about to spend ~113000+ cycles inside sub_62C6,
                //blind to the receive line: hold off starting any new frame
                //until it could be back in the poll loop.
                _guestBusyUntil = Math.Max(_guestBusyUntil, _cyclesObserved + GuestBusyAfterTransmitCycles);
                return;
            }
            if (!_txFrameOpen || (value != TxDataOne && value != TxDataZero)) return;

            if (!_txSettingsLoaded)
            {
                _txDataBits = ReadDataBitsSetting();
                _txStopRemaining = ReadStopBitsSetting();
                _txParityOn = ReadParitySetting() != 'N';
                _txSettingsLoaded = true;
            }
            if (_txBitIndex < _txDataBits)
            {
                if (value == TxDataOne) _txValue |= (byte)(1 << _txBitIndex);   //0x00 = a one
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
            _cyclesObserved = 0;
            _guestBusyUntil = 0;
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