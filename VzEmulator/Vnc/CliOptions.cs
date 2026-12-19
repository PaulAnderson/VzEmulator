using System;

namespace VzEmulator.Vnc
{
    //Command line for the headless VNC mode:
    //  VzEmulator.exe --headless [--vnc-port N] [--vnc-bind ADDRESS] [file]
    //The optional trailing file is a disk image (.dsk/.scp) or a program to
    //load and run at startup.
    internal class CliOptions
    {
        public bool Headless { get; private set; }
        public int VncPort { get; private set; } = 5900;
        public string VncBind { get; private set; } = "127.0.0.1";
        public string ProgramFile { get; private set; }

        public static CliOptions Parse(string[] args)
        {
            var options = new CliOptions();
            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                if (string.Equals(arg, "--headless", StringComparison.OrdinalIgnoreCase))
                {
                    options.Headless = true;
                }
                else if (string.Equals(arg, "--vnc-port", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    int port;
                    if (int.TryParse(args[i + 1], out port))
                        options.VncPort = port;
                    i++;
                }
                else if (string.Equals(arg, "--vnc-bind", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    options.VncBind = args[i + 1];
                    i++;
                }
                else
                {
                    options.ProgramFile = arg;
                }
            }
            return options;
        }
    }
}