using Xunit;
using VzEmulator;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Integration
{
    //Hand-assembled programs running on a bare Machine - no ROM, no runner, no GUI -
    //driven for an exact instruction count by CpuRunHelper. These tests prove the
    //parts every other integration test stands on: that the CPU actually executes
    //what Setup put at address zero, and that CPU bus accesses actually travel
    //through the peripheral router.
    public class Z80ProgramTests
    {
        [Trait("Category", Categories.Integration)]
        [Fact]
        public void AProgramAtZero_Executes_AndItsStoreReachesUnclaimedMemory()
        {
            //0000: 3E 2A        LD A,0x2A
            //0002: 11 2A 00     LD DE,0x002A     (D=0x00, E=0x2A)
            //0005: ED 53 00 81  LD (0x8100),DE - E lands at 0x8100, D at 0x8101
            //0008: C3 00 00     JP 0000
            var program = new byte[] { 0x3E, 0x2A, 0x11, 0x2A, 0x00, 0xED, 0x53, 0x00, 0x81, 0xC3, 0x00, 0x00 };

            var machine = new Machine();
            machine.AutoStartCpu = false;
            machine.Setup(program);

            //Four instructions per pass through the loop; two full passes and the
            //CPU is back at the start with every store in place.
            CpuRunHelper.RunInstructions(machine, 8);

            Assert.Equal((byte)0x2A, machine.Cpu.Registers.A);
            Assert.Equal((ushort)0, machine.Cpu.Registers.PC);

            //0x8100 is claimed by no peripheral, so the store travelled through the
            //bus handler, the router had no opinion about it, and the write landed
            //in plain RAM where the test can read it back.
            Assert.Equal((byte)0x2A, machine.Cpu.Memory[0x8100]);
            Assert.Equal((byte)0x00, machine.Cpu.Memory[0x8101]);
        }

        [Trait("Category", Categories.Integration)]
        [Fact]
        public void AWriteIntoTheRomSocketSpan_IsSuppressed_ByTheRouter()
        {
            //0000: 3E 55        LD A,0x55
            //0002: 21 00 21     LD HL,0x2100 - inside the main ROM socket's span
            //0005: 77           LD (HL),A
            //0006: 21 00 81     LD HL,0x8100 - unclaimed memory
            //0009: 77           LD (HL),A
            //000A: C3 00 00     JP 0000
            var program = new byte[] { 0x3E, 0x55, 0x21, 0x00, 0x21, 0x77,
                                       0x21, 0x00, 0x81, 0x77, 0xC3, 0x00, 0x00 };

            var machine = new Machine();
            machine.AutoStartCpu = false;
            machine.Setup(program);

            //Seven instructions per pass; two passes so neither store can be a fluke.
            CpuRunHelper.RunInstructions(machine, 14);

            //A bare machine never marks any ROM region writable, so the store at
            //0x2100 is swallowed by the ROM device - while the byte-identical store
            //outside the socket's span lands.
            Assert.Equal((byte)0, machine.Cpu.Memory[0x2100]);
            Assert.Equal((byte)0x55, machine.Cpu.Memory[0x8100]);
        }
    }
}