using System;
using System.IO;
using System.Threading;
using Xunit;
using VzEmulator;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Integration
{
    //The real VZ ROM's cold start, headless: nothing runs until the test releases
    //the CPU, so the pre-release state is observable and the boot itself is
    //bounded instead of trusted.
    public class RomBootTests
    {
        private const string MainRom = "VZ300.ROM";
        private static readonly TimeSpan BootTimeout = TimeSpan.FromSeconds(30);

        //Boots the machine with the real ROM installed and the CPU held at reset:
        //Setup has placed the ROM image, but no instruction has run.
        private static Machine BootHeadless(out MachineRunner runner)
        {
            TestPaths.EnsureWorkingDirectory();
            var machine = new Machine();
            runner = new MachineRunner(machine);
            runner.Start(null, headless: true, TestPaths.RomPath(MainRom));
            return machine;
        }

        //Polls for the command level the boot banner ends with: the current-line
        //pointer filled with 0xFFFF, the same signal HeadlessRunner waits for.
        private static bool ReachedCommandLevel(Machine machine)
        {
            var deadline = DateTime.UtcNow + BootTimeout;
            while (DateTime.UtcNow < deadline)
            {
                if (machine.Memory.GetWordAtAddress(VzConstants.CurrentBasicLinePtr) == 0xFFFF)
                    return true;
                Thread.Sleep(15);
            }
            return false;
        }

        [Trait("Category", Categories.Integration)]
        [Trait("Category", Categories.Rom)]
        [Fact]
        public void PowerOn_StopsAtReset_WithTheRomImageInPlace()
        {
            if (!TestPaths.RomAvailable(MainRom)) return;   //untracked ROM: skip when absent

            var machine = BootHeadless(out _);
            try
            {
                //The boot banner has not run: the pointer the ROM fills in when it
                //reaches the command level is still zero, and the CPU has not moved.
                Assert.Equal((ushort)0, machine.Memory.GetWordAtAddress(VzConstants.CurrentBasicLinePtr));
                Assert.NotEqual(CpuState.Running, machine.Cpu.State);

                //Setup wrote the ROM image into the low memory exactly as the socket
                //assembly says it should be. VZ300.ROM is the combined 24K ROM, so no
                //separate DOS ROM is ever plugged over its own 0x4000 area.
                var rom = File.ReadAllBytes(TestPaths.RomPath(MainRom));
                Assert.Equal(rom, machine.Cpu.Memory.GetContents(0, rom.Length));
            }
            finally
            {
                machine.StopCpuAfterNextInstruction();
                machine.WaitForCpuStop();
            }
        }

        [Trait("Category", Categories.Integration)]
        [Trait("Category", Categories.Rom)]
        [Fact]
        public void ReleasingTheCpu_BootsToTheBasicCommandLevel()
        {
            if (!TestPaths.RomAvailable(MainRom)) return;

            var machine = BootHeadless(out var runner);
            try
            {
                //A headless start holds the CPU at Setup; release it the way the GUI does.
                machine.AutoStartCpu = true;
                runner.UnPause();

                Assert.True(ReachedCommandLevel(machine),
                    "The ROM did not reach the Basic command level within "
                    + BootTimeout.TotalSeconds + " seconds.");
            }
            finally
            {
                machine.StopCpuAfterNextInstruction();
                machine.WaitForCpuStop();
            }
        }
    }
}