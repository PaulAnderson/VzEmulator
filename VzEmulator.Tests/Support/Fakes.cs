using System;
using VzEmulator.Peripherals;

namespace VzEmulator.Tests.Support
{
    //Small configurable fakes for the interfaces the peripherals talk to: the
    //bank-switch latch, the cassette input, the interrupt-enable flag, and any
    //peripheral whose behaviour a test needs to pin down (the keyboard scan the
    //input latch reads, for one).
    internal sealed class FakeLatchValue : ILatchValue
    {
        public byte Value { get; set; }
    }

    internal sealed class FakeAudioInput : IAudioInput
    {
        public byte CassetteByte;

        public byte HandleMemoryRead(ushort address) { return CassetteByte; }
    }

    internal sealed class FakeInterruptEnableFlag : IInterruptEnableFlag
    {
        public bool IsEnabled { get; set; }
    }

    //A peripheral that answers with whatever the test wires up, and records
    //nothing else. Null hooks mean "always answer null/false".
    internal sealed class FakePeripheral : IPeripheral
    {
        public Tuple<ushort, ushort> PortRange { get; set; }
        public Tuple<ushort, ushort> MemoryRange { get; set; }
        public bool DebugEnabled { get; set; }

        public Func<ushort, byte?> MemoryRead;
        public Func<ushort, byte, bool> MemoryWrite;
        public Func<ushort, byte?> PortRead;
        public Action<ushort, byte> PortWrite;

        public byte? HandleMemoryRead(ushort address) { return MemoryRead == null ? null : MemoryRead(address); }
        public bool HandleMemoryWrite(ushort address, byte value) { return MemoryWrite == null ? false : MemoryWrite(address, value); }
        public byte? HandlePortRead(ushort address) { return PortRead == null ? null : PortRead(address); }
        public void HandlePortWrite(ushort address, byte value) { if (PortWrite != null) PortWrite(address, value); }
        public void Reset() { }
    }
}