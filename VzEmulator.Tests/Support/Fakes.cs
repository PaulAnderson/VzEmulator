using System;
using System.Collections.Generic;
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

    //Register storage that goes nowhere, so a test that only cares about state and
    //event plumbing does not have to stand up a real register bank.
    internal sealed class FakeRegisters : IRegisters
    {
        public ushort PC { get; set; }
        public byte A { get; set; }
        public byte F { get; set; }
        public short AF { get; set; }
        public short BC { get; set; }
        public short DE { get; set; }
        public short HL { get; set; }
        public short SP { get; set; }
        public short IX { get; set; }
        public short IY { get; set; }
        public short AltAF { get; set; }
        public short AltBC { get; set; }
        public short AltDE { get; set; }
        public short AltHL { get; set; }
        public bool IFF1 { get; set; }
        public bool IFF2 { get; set; }
    }

    //A CPU that does nothing but hold a state and let a test fire the instruction
    //events. Pause() records that it was asked rather than stopping anything, which is
    //the whole of what the debugger's stop path needs from a CPU in a unit test.
    internal sealed class FakeCpu : ICpu
    {
        public FakeCpu(IMemoryAccessor memory)
        {
            Memory = memory;
        }

        public IMemoryAccessor Memory { get; set; }
        public IInterruptEnableFlag InterruptEnableFlag { get; set; }
        public IRegisters Registers { get; } = new FakeRegisters();
        public IClockSynced ClockSync { get; set; }
        public decimal ClockSpeedMhz { get; set; }

        //The state the controller reads. Tests set it to drive IsRunning both ways.
        public CpuState State { get; set; } = CpuState.Stopped;

        public bool IsHalted { get; set; }
        public int PauseCalls { get; private set; }
        public int ResumeCalls { get; private set; }
        public int ResetCalls { get; private set; }
        public readonly List<ushort> Calls = new List<ushort>();

        public event EventHandler<BusEventArgs> MemoryAccess;
        public event EventHandler<BusEventArgs> PortAccess;
        public event EventHandler<InstructionEventArgs> AfterInstructionExecution;
        public event EventHandler<InstructionEventArgs> BeforeInstructionExecution;

        public void Reset() { ResetCalls++; }

        public void ExecuteCall(ushort address) { Calls.Add(address); }

        public void Continue() { ResumeCalls++; }

        public void Pause() { PauseCalls++; }

        //Stand in for the adapter firing its per-instruction event, which is how the real
        //CPU reaches the controller's hook.
        public void RaiseBeforeInstruction(ushort address = 0)
        {
            var handler = BeforeInstructionExecution;
            if (handler != null)
                handler(this, new InstructionEventArgs(address, new byte[] { 0 }));
        }
    }
}