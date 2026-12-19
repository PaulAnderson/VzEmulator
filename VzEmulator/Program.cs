using System;
using System.Windows.Forms;
using VzEmulator.Vnc;

namespace VzEmulator
{
    static class Program
    {
        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main(string[] args)
        {
            //Console mode: run a .vz program with no window, scripted or live
            //keyboard input, capturing screen output in output order. --console
            //selects it; a console-only flag (used with or without the old
            //--headless spelling) selects it too.
            HeadlessOptions consoleOptions;
            try
            {
                consoleOptions = HeadlessOptions.Parse(args);
            }
            catch (UsageException ex)
            {
                var target = System.Console.Error;
                if (ex.IsHelp)
                {
                    target = System.Console.Out;
                }
                target.WriteLine(ex.Message);
                Environment.Exit(ex.IsHelp ? HeadlessOptions.ExitOk : HeadlessOptions.ExitUsage);
                return; //unreachable after Exit; marks consoleOptions assigned on every path
            }
            if (consoleOptions.ConsoleMode)
            {
                //Exit explicitly: the CPU task and the audio device would
                //otherwise keep the process alive after the run ends.
                Environment.Exit(RunConsoleMode(consoleOptions));
            }

            //Headless VNC mode: no window at all, the screen goes out over TCP.
            var options = CliOptions.Parse(args);
            if (options.Headless)
            {
                Environment.ExitCode = HeadlessVncRunner.Run(options.VncBind, options.VncPort, options.ProgramFile);
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var form = new frmMain();
            var presenter = new MachinePresenter(new Machine(), form);
            form.Presenter = presenter;
            Application.Run(form);
        }

        private static int RunConsoleMode(HeadlessOptions options)
        {
            try
            {
                return HeadlessRunner.Run(options);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Fatal error: " + ex.Message);
                return HeadlessOptions.ExitFatal;
            }
        }
    }
}