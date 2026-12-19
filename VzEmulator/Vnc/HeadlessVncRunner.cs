using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;

namespace VzEmulator.Vnc
{
    //Headless entry point: boot the VZ300 ROM with no window, pace the CPU to
    //wall-clock speed, and serve the screen over VNC until Ctrl+C. Mirrors what
    //the GUI does, minus the forms: start the machine with the CPU parked,
    //mount the startup file if there is one, run it, install the clock pacer
    //in place of AudioOut's busy-wait, then start the server.
    internal static class HeadlessVncRunner
    {
        public static int Run(string bindAddress, int port, string programFile)
        {
            //The text renderer loads Fonts/Font.png relative to the current
            //directory; normalise it to the executable's directory so a headless
            //run works no matter where it was launched from.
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
                return 2;
            }

            runner.Start(null, headless: true);

            try
            {
                if (programFile != null)
                {
                    if (IsDiskImage(programFile))
                    {
                        runner.LoadDiskImage(programFile);
                    }
                    else
                    {
                        var range = runner.LoadFile(programFile);
                        //Run's own start-up path pauses the CPU after a second
                        //and grabs a screenshot for the GUI; a VNC session has
                        //no GUI and must run forever.
                        runner.RunAndKeepRunning(range.Start);
                    }
                }

                //Start(headless: true) leaves the CPU parked so the caller can
                //mount everything first; a VNC session wants it running.
                machine.AutoStartCpu = true;
                runner.UnPause();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Could not start '" + programFile + "': " + ex.Message);
                //Keep serving: the boot screen is still a useful fallback.
            }

            //Replace AudioOut's output-buffer busy-wait with a wall-clock pacer:
            //the VZ then runs at real speed with no audio device requirement,
            //and keyboard pulses age in real time instead of expiring instantly.
            machine.Cpu.ClockSync = new RealtimeClockPacer();

            var controller = new VncController(machine);
            try
            {
                controller.Start(bindAddress, port);
            }
            catch (SocketException ex)
            {
                Console.Error.WriteLine("Could not start the VNC server on "
                    + bindAddress + ":" + port + ": " + ex.Message);
                return 2;
            }

            Console.WriteLine("VZ300 Emulator headless - VNC server listening on "
                + bindAddress + ":" + port);
            Console.WriteLine("Press Ctrl+C to exit.");

            var stopping = new ManualResetEventSlim(false);
            Console.CancelKeyPress += (sender, args) =>
            {
                args.Cancel = true; //suppress the default kill; stop cleanly below
                stopping.Set();
            };

            stopping.Wait();
            controller.Stop();
            return 0;
        }

        private static bool IsDiskImage(string fileName)
        {
            var extension = Path.GetExtension(fileName).ToLowerInvariant();
            return extension == ".dsk" || extension == ".scp";
        }
    }
}