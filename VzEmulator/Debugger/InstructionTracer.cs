using Konamiman.Z80dotNet;
using System;


namespace VzEmulator.Debug
{
    //One line of trace per instruction the machine executed.
    //
    //The instruction and its length both come from the disassembler rather than from a table
    //worked out here. The version this replaced guessed the length from the first byte and was
    //wrong for every prefixed form: it called DD ED a three-byte instruction and DD CB a two-byte
    //one, neither of which is a thing, and it gave no room for the displacement in any indexed
    //form. The symptom was the trace drifting off instruction boundaries.
    internal class InstructionTracer
    {
        ICpu _z80;
        Z80Disassembler _disassembler;

        public InstructionTracer(ICpu z80)
        {
            _z80 = z80;
            _disassembler = new Z80Disassembler(z80.Memory);
        }

        //args rather than the CPU's current PC, because the after-instruction event fires once the
        //instruction has run: the stack may already have been popped and a jump may already have
        //been taken, so Registers.PC is somewhere else by now. args.Address is the instruction that
        //was executed, which is the one the trace is about.
        public void TraceNextInstruction(InstructionEventArgs args)
        {
            var address = args.Address;
            var line = _disassembler.Decode(address);

#if DEBUG
            CheckLength(address, line, args.OpCode);
#endif

            var flags = GetFlags(_z80.Registers);
            WriteTrace(_z80.Registers, address, line, flags, _z80.InterruptEnableFlag);
        }

        //The decoder's length against the one the CPU fetched, printed when they disagree. This is
        //the check that keeps the two from drifting apart in a running machine, which is a thing a
        //table of fixtures cannot see.
        //
        //DD and FD are skipped, and the reason is worth keeping rather than deleting. Z80dotNet
        //reports one byte for DD 01 and four bytes for DD 21, where the hardware fetches three of
        //each; the event fires once per instruction, so that is not a doubled-up notification.
        //Everything outside the indexed group agreed with the decoder across all 3054 one-instruction
        //programs, so for those the comparison is a gate. For the indexed group the rule and the
        //fixtures are the authority, not the library.
        //
        //A false positive is still possible where an instruction writes over its own operands,
        //because by now those bytes are the new ones rather than the ones that were decoded.
        private void CheckLength(ushort address, DecodedInstruction line, byte[] fetched)
        {
            if (fetched == null || fetched.Length == 0)
                return;
            if (fetched[0] == 0xDD || fetched[0] == 0xFD)
                return;

            if (line.Length != fetched.Length)
            {
                Console.WriteLine("length mismatch at " + String.Format("0X{0:X4}", address)
                    + ": decoder says " + line.Length + ", cpu fetched " + fetched.Length);
            }
        }

        private string GetFlags(IRegisters registers)
        {
            var flags = Convert.ToString(registers.F, 2).PadLeft(8, '0');
            flags = flags.Substring(0, 2) + "X" + flags.Substring(3, 1) + "X" + flags.Substring(5, 3);
            return flags;
        }

        private void WriteTrace(IRegisters registers, ushort address, DecodedInstruction line,
                                string flags, IInterruptEnableFlag interruptsEnabled)
        {
            //The bytes come after the text and are still the bytes, so a trace line can be pasted
            //straight back into the memory view.
            Console.WriteLine("{0:X4} : {1}   {2}   FLG: {3} A:{4:X2} BC:{5:X4} DE:{6:X4} HL:{7:X4} IX:{8:X4} IY:{9:X4} IFF1: {10} IFF2: {11} IntState: {12} ",
            address,
            _disassembler.Text(line),
            line.Bytes,
            flags,
            registers.A, registers.BC,
            registers.DE, registers.HL,
            registers.IX, registers.IY,
            registers.IFF1, registers.IFF2,
            interruptsEnabled.IsEnabled ? 0 : 1);
        }
    }
}