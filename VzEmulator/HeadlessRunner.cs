using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using VzEmulator.Vnc;

namespace VzEmulator
{
    //Boots the machine with no window, mounts the disk image and .vz program,
    //feeds keyboard input from a file or the host console, and captures screen
    //output in output order until a stop condition fires. Modelled on the
    //headless VNC runner, with the stop conditions (cycle limit, timeout,
    //BASIC returning to command level, Ctrl+C) added.
    internal static class HeadlessRunner
    {
        private const int CmdLevelPollIntervalMs = 15;
        //Wall-clock cap on the boot wait. An unthrottled ROM reaches its command
        //level in a couple of seconds; a --clock-paced boot takes real time. Sixty
        //seconds is generous headroom, and still a finite wait.
        private const int BootTimeoutMs = 60000;

        public static int Run(HeadlessOptions options)
        {
            //The ROM loader and the font renderer resolve relative paths against
            //the current directory; normalise it to the executable's directory so
            //a run works no matter where it was launched from.
            Directory.SetCurrentDirectory(AppDomain.CurrentDomain.BaseDirectory);

            Machine machine;
            MachineRunner runner;
            try
            {
                machine = new Machine();
                runner = new MachineRunner(machine);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Could not start the emulator: " + ex.Message);
                return HeadlessOptions.ExitFatal;
            }

            //Any stop condition sets this once (first caller wins) and signals the
            //main wait. ManualResetEventSlim's signal provides the ordering the
            //main thread needs to read stopCode safely.
            var stop = new ManualResetEventSlim(false);
            var stopCode = HeadlessOptions.ExitOk;
            var stopReason = "";
            void RequestStop(int code, string reason)
            {
                if (stopCode == HeadlessOptions.ExitOk)
                {
                    stopCode = code;
                    stopReason = reason;
                }
                stop.Set();
            }

            Console.CancelKeyPress += (sender, args) =>
            {
                args.Cancel = true; //suppress the default kill; stop cleanly below
                RequestStop(HeadlessOptions.ExitStoppedByLimit, "Ctrl+C");
            };

            try
            {
                runner.Start(null, headless: true, options.Rom);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Could not boot the ROM: " + ex.Message);
                return HeadlessOptions.ExitFatal;
            }

            if (options.Disk != null)
            {
                try
                {
                    runner.LoadDiskImage(options.Disk);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("Could not mount disk '" + options.Disk + "': " + ex.Message);
                    return HeadlessOptions.ExitFatal;
                }
            }

            if (options.ClockMhz > 0)
            {
                //Real-time pacing: swap AudioOut's output-buffer busy-wait for a
                //wall-clock pacer, the same one the headless VNC session uses. An
                //audio-less host disables AudioOut's sync, which turbo-runs the CPU.
                machine.ClockSynced = false;
                var pacer = new RealtimeClockPacer { ClockFrequency = (decimal)options.ClockMhz };
                machine.Cpu.ClockSync = pacer;
            }

            //Attach the capture before anything can run. Program loads write through
            //IMemoryAccessor rather than the router, so they emit no events anyway.
            TextWriter writer = Console.Out;
            StreamWriter outFile = null;
            if (options.Out != null)
            {
                try
                {
                    outFile = new StreamWriter(File.Create(options.Out));
                    writer = outFile;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("Could not open output file '" + options.Out + "': " + ex.Message);
                    return HeadlessOptions.ExitFatal;
                }
            }
            var capturer = new ScreenOutputCapturer(machine, options.Timestamps, options.Positions);
            capturer.Attach();
            capturer.StartPump(writer);

            //Boot phase: release the CPU from the reset vector and wait for the ROM
            //to reach its BASIC command level (0x78A2 = 0xFFFF, the prompt the boot
            //banner ends with) before anything else runs. The program entry point
            //MachineRunner.SetRunRegisters jumps to assumes a booted machine:
            //entered cold it prints the banner and sits at READY without running
            //the program. This mirrors the GUI, which boots to READY first.
            machine.AutoStartCpu = true;
            runner.UnPause();
            if (!WaitForCommandLevel(machine, stop))
            {
                machine.StopCpuAfterNextInstruction();
                var bootCode = stop.IsSet ? HeadlessOptions.ExitStoppedByLimit : HeadlessOptions.ExitFatal;
                var bootReason = stop.IsSet
                    ? "Ctrl+C"
                    : "ROM did not reach command level within " + (BootTimeoutMs / 1000) + "s";
                Finish(machine, capturer, writer, outFile, bootCode, bootReason);
                return bootCode;
            }

            if (options.Program != null)
            {
                try
                {
                    //Event-driven command-level exit. The interpreter writes the
                    //executing line number to 0x78A2 (0xFFFF at the prompt), so
                    //watch it after every instruction: once the line leaves 0xFFFF
                    //the program is running, and its next return to 0xFFFF is the
                    //program finishing. A ~15 ms poll of the word instead can miss
                    //a program that starts and finishes within one poll window,
                    //leaving the run hanging with no stop condition left. Machine
                    //-code programs (0xF1) never write the word, so the gate stays
                    //inert for them and --cycles remains the deterministic backstop.
                    if (options.ExitCmdLevel)
                    {
                        var seenRunning = false;
                        machine.Cpu.AfterInstructionExecution += (sender, e) =>
                        {
                            if (stop.IsSet)
                                return;
                            var line = machine.Memory.GetWordAtAddress(VzConstants.CurrentBasicLinePtr);
                            if (!seenRunning)
                            {
                                if (line != 0xFFFF)
                                    seenRunning = true;
                                return;
                            }
                            if (line == 0xFFFF)
                            {
                                machine.StopCpuAfterNextInstruction();
                                RequestStop(HeadlessOptions.ExitOk, "returned to command level");
                            }
                        };
                    }

                    //Stop the CPU before touching anything, the same pattern
                    //MachineRunner.LoadImage uses. SetRunRegisters writes PC, HL,
                    //SP and friends one at a time; doing that while the CPU thread
                    //is mid-instruction at the command level lets it execute with a
                    //half-updated register set - it showed up as a mix of clean
                    //runs, random "?SYNTAX ERROR" lines (the interpreter reading a
                    //line header from a stale pointer) and outright hangs, all from
                    //identical program bytes.
                    machine.StopCpuAfterNextInstruction();
                    while (machine.Cpu.State == CpuState.Running)
                        Thread.Sleep(0);

                    //Same prelude as MachineRunner.LoadAndRunFile, but with
                    //RunAndKeepRunning: Run's own start-up pauses the CPU after a
                    //second and grabs a screenshot for the GUI, which would freeze
                    //a headless run.
                    machine.Cpu.Memory[VzConstants.StartBasicProgramPtr] = 0;
                    machine.Cpu.Memory[VzConstants.StartBasicProgramPtr + 1] = 0;
                    machine.Cpu.Memory[VzConstants.UserExecWordPtr] = 0;
                    machine.Cpu.Memory[VzConstants.UserExecWordPtr + 1] = 0;
                    var range = runner.LoadFile(options.Program);
                    runner.RunAndKeepRunning(range.Start);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("Could not start '" + options.Program + "': " + ex.Message);
                    machine.StopCpuAfterNextInstruction();
                    Finish(machine, capturer, writer, outFile);
                    return HeadlessOptions.ExitFatal;
                }
            }

            if (options.Keys != null)
            {
                try
                {
                    //Queued now that the machine is up and the program (if any) has
                    //started: at the command level the ROM's keyboard scan consumes
                    //queued keys as command-line typing, which would eat a script's
                    //input before the program's INPUT ever sees it. With no program
                    //the keys type into the ROM's own prompt, which is the point.
                    var text = NormalizeNewlines(Unescape(File.ReadAllText(options.Keys)));
                    machine.Keyboard.QueueKeys(text);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("Could not read key file '" + options.Keys + "': " + ex.Message);
                    machine.StopCpuAfterNextInstruction();
                    Finish(machine, capturer, writer, outFile);
                    return HeadlessOptions.ExitFatal;
                }
            }

            //Install the cycle callback last: Machine has a single slot, and the
            //start-up paths above may have taken it (they don't when headless).
            if (options.Cycles > 0)
            {
                machine.SetCyclesCallback(() =>
                {
                    machine.StopCpuAfterNextInstruction();
                    RequestStop(HeadlessOptions.ExitStoppedByLimit, "cycle limit");
                }, (int)Math.Min(options.Cycles, int.MaxValue));
            }

            //Wall-clock watchdog for --timeout. The BASIC command-level exit is
            //handled by the per-instruction gate above, which cannot miss a fast
            //program the way a poll would.
            if (options.TimeoutMs > 0)
            {
                var watchdog = new Thread(() =>
                {
                    var watch = Stopwatch.StartNew();
                    while (!stop.IsSet)
                    {
                        if (watch.ElapsedMilliseconds >= options.TimeoutMs)
                        {
                            machine.StopCpuAfterNextInstruction();
                            RequestStop(HeadlessOptions.ExitStoppedByLimit, "timeout");
                            return;
                        }
                        Thread.Sleep(CmdLevelPollIntervalMs);
                    }
                }) { IsBackground = true };
                watchdog.Start();
            }

            //Console input, when interactive: forward printable stdin characters to
            //the emulated keyboard as they arrive. Background thread - a blocking
            //read on an open console must not keep the process alive.
            if (options.Interactive)
            {
                var stdinPump = new Thread(() => PumpStdin(machine, stop)) { IsBackground = true };
                stdinPump.Start();
            }

            stop.Wait();

            return Finish(machine, capturer, writer, outFile, stopCode, stopReason);
        }

        //Waits for the ROM to reach its BASIC command level: 0x78A2 holds the
        //executing line number while a program runs and 0xFFFF at the prompt. At
        //power-on that word reads 0x0000 (zeroed RAM), so the first 0xFFFF there
        //can only come from the ROM itself. Returns false on timeout or Ctrl+C.
        private static bool WaitForCommandLevel(Machine machine, ManualResetEventSlim stop)
        {
            var watch = Stopwatch.StartNew();
            while (!stop.IsSet && watch.ElapsedMilliseconds < BootTimeoutMs)
            {
                if (machine.Memory.GetWordAtAddress(VzConstants.CurrentBasicLinePtr) == 0xFFFF)
                    return true;
                Thread.Sleep(CmdLevelPollIntervalMs);
            }
            return false;
        }

        private static int Finish(Machine machine, ScreenOutputCapturer capturer, TextWriter writer,
            StreamWriter outFile, int stopCode = HeadlessOptions.ExitOk, string stopReason = null)
        {
            //Let the CPU wind down, then drain: unsubscribing only after the stop
            //guarantees nothing captured between stop and drain is lost.
            machine.WaitForCpuStop();
            capturer.Detach();
            capturer.StopAndDrain();
            if (writer != null)
                writer.Flush();
            if (outFile != null)
                outFile.Dispose();
            if (stopCode != HeadlessOptions.ExitOk)
                Console.Error.WriteLine("Stopped: " + stopReason + " (exit " + stopCode + ")");
            return stopCode;
        }

        private static void PumpStdin(Machine machine, ManualResetEventSlim stop)
        {
            try
            {
                var stdin = Console.OpenStandardInput();
                var buffer = new byte[256];
                var pending = new StringBuilder();
                while (!stop.IsSet)
                {
                    int read;
                    try
                    {
                        read = stdin.Read(buffer, 0, buffer.Length);
                    }
                    catch
                    {
                        return; //console closed underneath us
                    }
                    if (read <= 0)
                        return; //EOF: a pipe ended; the program runs on without input

                    for (var i = 0; i < read; i++)
                    {
                        var b = buffer[i];
                        if (b == '\n')
                            pending.Append('\r'); //the emulated keyboard's Enter is CR
                        else if (b >= 0x20 && b < 0x7F)
                            pending.Append((char)b);
                        //Other control bytes are dropped; the ROM has no use for them.
                    }
                    if (pending.Length > 0)
                    {
                        machine.Keyboard.QueueKeysAppend(pending.ToString());
                        pending.Clear();
                    }
                }
            }
            catch
            {
                //Interactive input is best-effort; the run continues without it.
            }
        }

        //The command line cannot carry a real carriage return, so \r and \n are
        //accepted as escapes in key files (same spelling as the disassembler's).
        private static string Unescape(string value)
        {
            var builder = new StringBuilder(value.Length);
            for (var i = 0; i < value.Length; i++)
            {
                if (value[i] == '\\' && i + 1 < value.Length)
                {
                    switch (value[i + 1])
                    {
                        case 'r': builder.Append('\r'); i++; continue;
                        case 'n': builder.Append('\n'); i++; continue;
                        case '\\': builder.Append('\\'); i++; continue;
                    }
                }
                builder.Append(value[i]);
            }
            return builder.ToString();
        }

        //CRLF and lone LF both become CR: that is the key the ROM's keyboard scan
        //sees as Enter, and QueueKeys has no other mapping for line endings.
        private static string NormalizeNewlines(string value)
        {
            return value.Replace("\r\n", "\r").Replace('\n', '\r');
        }
    }
}