using System;

namespace VzEmulator.Peripherals
{
    //The RS-232 cartridge's slice of the bus: a memory-mapped device at
    //0x5000-0x5FFF with no port registers at all - the ROM has no IN/OUT
    //instructions, everything goes through its two memory registers.
    //
    // - Read 0x5000-0x57FF -> bit 7 is the current receive line level (idle high).
    // - Write 0x5800-0x5FFF -> consume the write and feed the value to the framer.
    // - Every instruction the Z80 executes advances the receive bit stream by the
    //   T-states just executed, so line pacing follows the emulator's clock -
    //   honest under turbo and pause alike.
    //
    //Deliberately thin: the protocol lives in Rs232Registers, the transport lives
    //in the Rs232Link implementations. Coexistence with the DOS ROM needs no
    //changes elsewhere: reads of 0x5000-0x57FF are answered here (the Rom answers
    //null to everything), and writes there were already "complete" for the Rom.
    internal class Rs232Device : IPeripheral, IClockSynced
    {
        internal const ushort ReceiveRegisterStart = 0x5000;
        internal const ushort ReceiveRegisterEnd = 0x57FF;
        internal const ushort TransmitRegisterStart = 0x5800;
        internal const ushort TransmitRegisterEnd = 0x5FFF;

        private readonly Rs232Registers _registers;

        public Rs232Device(IMemoryAccessor memory, Rs232Link link)
        {
            _registers = new Rs232Registers(memory, link);
        }

        Tuple<ushort, ushort> IPeripheral.PortRange => null;
        Tuple<ushort, ushort> IPeripheral.MemoryRange => new Tuple<ushort, ushort>(0x5000, 0x5FFF);
        bool IPeripheral.DebugEnabled { get; set; }

        public decimal ClockFrequency { get; set; } = VzConstants.ClockFrequencyMhz;
        public bool ClockSyncEnabled { get; set; }

        public void ProcessClockCycles(int periodLengthInCycles)
        {
            _registers.ProcessClockCycles(periodLengthInCycles);
        }

        byte? IPeripheral.HandlePortRead(ushort address)
        {
            return null;                                //the ROM has no IN/OUT instructions
        }

        void IPeripheral.HandlePortWrite(ushort address, byte value)
        {
            //Nothing to do: every register of this cartridge is memory-mapped.
        }

        byte? IPeripheral.HandleMemoryRead(ushort address)
        {
            if (address >= ReceiveRegisterStart && address <= ReceiveRegisterEnd)
                return _registers.ReadLine();
            return null;
        }

        bool IPeripheral.HandleMemoryWrite(ushort address, byte value)
        {
            if (address >= TransmitRegisterStart && address <= TransmitRegisterEnd)
            {
                _registers.HandleWrite(value);
                return true;
            }
            return false;
        }

        public void Reset()
        {
            //Reset clears the framer's state, not the wire: bytes already queued on
            //the link stay queued across a machine reset. (Reset is not disconnect.)
            _registers.Reset();
        }

        //Flow-control honesty: characters out, characters in, and bytes dropped
        //because a queue was full (the far end could not keep up, or was gone).
        public long SentBytes => _registers.SentBytes;
        public long ReceivedBytes => _registers.ReceivedBytes;
        public long DroppedBytes => _registers.DroppedBytes;
    }
}