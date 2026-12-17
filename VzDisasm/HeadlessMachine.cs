using System;
using System.Threading;
using VzEmulator;

namespace VzDisasm
{
    // Boots the real emulator with no windows: same Machine, same MachineRunner the GUI
    // uses, but the CPU is only started once the caller says so, and a cycles callback
    // installed last stops it after a fixed number of T-states. The stop callback has to
    // be installed last because Machine keeps a single callback slot (Machine.cs).
    public class HeadlessMachine
    {
        private static readonly TimeSpan BootTimeout = TimeSpan.FromMinutes(30);

        private readonly Machine machine;
        private readonly MachineRunner runner;
        private readonly ManualResetEvent stopped = new ManualResetEvent(false);

        public HeadlessMachine()
        {
            machine = new Machine();
            runner = new MachineRunner(machine);
        }

        public Machine Machine
        {
            get { return machine; }
        }

        // romFile / diskFile / programFile may each be null. The CPU holds still until
        // UnPause, so the bus recorder can be attached before any instruction runs.
        public void Boot(string romFile, string diskFile, string programFile, long cycles)
        {
            runner.Start(null, true, romFile);

            if (diskFile != null)
                runner.LoadDiskImage(diskFile);

            if (programFile != null)
                runner.LoadAndRunFile(programFile);

            //Run() armed the CPU behind AutoStartCpu=false; let it go now.
            machine.AutoStartCpu = true;

            //The cycles callback is a single field and Run() just installed one of its
            //own; ours wins, so the boot stops after exactly 'cycles' T-states.
            var stopCycles = cycles;
            machine.SetCyclesCallback(delegate
            {
                machine.StopCpuAfterNextInstruction();
                stopped.Set();
            }, (int)Math.Min(cycles, int.MaxValue));

            runner.UnPause();

            if (!stopped.WaitOne(BootTimeout))
                throw new TimeoutException("boot did not stop after " + cycles + " cycles within " + BootTimeout);

            //The stop event fires on the instruction *before* the last one; let the CPU
            //finish so profile counts and bus hits are complete.
            machine.WaitForCpuStop();
        }
    }
}