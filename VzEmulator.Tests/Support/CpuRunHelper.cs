using System;
using System.Threading.Tasks;

namespace VzEmulator.Tests.Support
{
    //Runs a fixed number of instructions through a machine whose CPU was started
    //with AutoStartCpu=false, so tests stay deterministic: no background CPU task,
    //no wall-clock waits, no races with the machine's own threads.
    internal static class CpuRunHelper
    {
        public static void RunInstructions(Machine machine, int count)
        {
            if (count <= 0)
                throw new ArgumentOutOfRangeException(nameof(count), "Instruction count must be positive.");

            int executed = 0;
            EventHandler<InstructionEventArgs> stopAtCount = (sender, e) =>
            {
                if (++executed >= count)
                    e.StopWhenComplete = true;
            };

            machine.Cpu.AfterInstructionExecution += stopAtCount;
            try
            {
                //The CPU adapter's Continue() blocks the calling thread and honours
                //StopWhenComplete after each instruction, so running it on a worker
                //and waiting turns "exactly N instructions" into a synchronous step.
                //The wait timeout exists only so a surprise fails the test instead
                //of hanging the whole run.
                var running = Task.Run(() => machine.Cpu.Continue());
                if (!running.Wait(TimeSpan.FromSeconds(60)))
                    throw new TimeoutException(
                        "The CPU did not stop after " + count + " instructions within 60 s.");
            }
            finally
            {
                machine.Cpu.AfterInstructionExecution -= stopAtCount;
            }
        }
    }
}