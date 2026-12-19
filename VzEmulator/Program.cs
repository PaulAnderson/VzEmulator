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
    }
}
