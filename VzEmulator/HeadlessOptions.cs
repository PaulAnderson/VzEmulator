using System;

namespace VzEmulator
{
    //Thrown when the command line cannot be understood. IsHelp distinguishes a
    //--help request (print the usage, exit 0) from a genuine mistake (exit 1).
    internal class UsageException : Exception
    {
        public UsageException(string message) : base(message) { }
        public UsageException(string message, bool isHelp) : base(message) { IsHelp = isHelp; }
        public bool IsHelp { get; private set; }
    }

    //Command line for the console mode:
    //  VzEmulator.exe --console [program.vz] [options]
    //Run a .vz program with no window, feed it keyboard input from a file or the
    //host console, and capture everything the emulated code writes to the screen
    //in the order it wrote it. --console selects the mode; the console-only flags
    //below (used with or without the old --headless spelling) select it too, so
    //a bare --headless keeps meaning the VNC server mode.
    internal class HeadlessOptions
    {
        public const int ExitOk = 0;
        public const int ExitUsage = 1;
        public const int ExitStoppedByLimit = 2; //cycle limit, timeout or Ctrl+C
        public const int ExitFatal = 3;

        public bool ConsoleMode { get; private set; }
        public string Program { get; private set; }       //positional .vz file
        public string Rom { get; private set; }           //--rom, main ROM override
        public string Disk { get; private set; }          //--disk, .dsk/.scp image
        public string Keys { get; private set; }          //--keys, scripted input file
        public bool Interactive { get; private set; }     //--interactive, forward stdin
        public bool Timestamps { get; private set; }      //--timestamps
        public bool Positions { get; private set; }       //--positions
        public double ClockMhz { get; private set; }      //--clock, real-time pacing
        public long Cycles { get; private set; }          //--cycles, T-state backstop
        public int TimeoutMs { get; private set; }        //--timeout, wall-clock watchdog
        public bool ExitCmdLevel { get; private set; } = true; //stop when BASIC returns to the prompt
        public string Out { get; private set; }           //--out, output file instead of stdout

        public static string UsageText =
            "usage: VzEmulator.exe --console [program.vz] [options]\n" +
            "\n" +
            "  program.vz         BASIC (.vz 0xF0) or machine-code (.vz 0xF1) file to load and run\n" +
            "  --rom <file>       main ROM override (default: Roms/VZ300.ROM)\n" +
            "  --disk <file>      mount a .dsk/.scp disk image on drive 1\n" +
            "  --keys <file>      scripted keyboard input; the whole file is queued up front.\n" +
            "                     \\r, \\n and \\\\ escapes are accepted.\n" +
            "  --interactive      forward host console keystrokes to the emulated keyboard\n" +
            "  --timestamps       prefix each captured character with emulated ms since start\n" +
            "  --positions        prefix each captured character with its X,Y screen position\n" +
            "  --clock <mhz>      pace the CPU to wall-clock speed (default: unthrottled)\n" +
            "  --cycles <n>       stop after n T-states (deterministic backstop)\n" +
            "  --timeout <ms>     stop after n milliseconds of wall-clock time\n" +
            "  --exit-cmdlevel    stop when the program returns to the BASIC prompt (default)\n" +
            "  --no-exit-cmdlevel never stop at the prompt; run until Ctrl+C or another limit\n" +
            "  --out <file>       write captured output to a file instead of stdout\n" +
            "\n" +
            "exit codes: 0 ok, 1 usage error, 2 stopped by a limit or Ctrl+C, 3 fatal error\n" +
            "\n" +
            "Note: a bare --headless [program.vz] still starts the VNC server mode.\n";

        public static HeadlessOptions Parse(string[] args)
        {
            var options = new HeadlessOptions();
            var sawConsoleFlag = false;

            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                if (string.Equals(arg, "--console", StringComparison.OrdinalIgnoreCase))
                {
                    sawConsoleFlag = true;
                }
                else if (string.Equals(arg, "--headless", StringComparison.OrdinalIgnoreCase))
                {
                    //Recognised so the old spelling does not error here; the VNC
                    //parser still owns --headless when no console flag is present.
                }
                else if (string.Equals(arg, "--help", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(arg, "-h", StringComparison.OrdinalIgnoreCase))
                {
                    throw new UsageException(UsageText, isHelp: true);
                }
                else if (string.Equals(arg, "--rom", StringComparison.OrdinalIgnoreCase))
                {
                    options.Rom = NextValue(args, ref i);
                    sawConsoleFlag = true;
                }
                else if (string.Equals(arg, "--disk", StringComparison.OrdinalIgnoreCase))
                {
                    options.Disk = NextValue(args, ref i);
                    sawConsoleFlag = true;
                }
                else if (string.Equals(arg, "--keys", StringComparison.OrdinalIgnoreCase))
                {
                    options.Keys = NextValue(args, ref i);
                    sawConsoleFlag = true;
                }
                else if (string.Equals(arg, "--interactive", StringComparison.OrdinalIgnoreCase))
                {
                    options.Interactive = true;
                    sawConsoleFlag = true;
                }
                else if (string.Equals(arg, "--timestamps", StringComparison.OrdinalIgnoreCase))
                {
                    options.Timestamps = true;
                    sawConsoleFlag = true;
                }
                else if (string.Equals(arg, "--positions", StringComparison.OrdinalIgnoreCase))
                {
                    options.Positions = true;
                    sawConsoleFlag = true;
                }
                else if (string.Equals(arg, "--clock", StringComparison.OrdinalIgnoreCase))
                {
                    var mhz = NextNumber(args, ref i);
                    if (mhz <= 0 || mhz > 100)
                        throw new UsageException("--clock needs a frequency in MHz between 0 and 100, got: " + mhz);
                    options.ClockMhz = mhz;
                    sawConsoleFlag = true;
                }
                else if (string.Equals(arg, "--cycles", StringComparison.OrdinalIgnoreCase))
                {
                    var cycles = NextNumber(args, ref i);
                    if (cycles <= 0)
                        throw new UsageException("--cycles needs a positive T-state count, got: " + cycles);
                    options.Cycles = (long) cycles;
                    sawConsoleFlag = true;
                }
                else if (string.Equals(arg, "--timeout", StringComparison.OrdinalIgnoreCase))
                {
                    var ms = NextNumber(args, ref i);
                    if (ms <= 0)
                        throw new UsageException("--timeout needs a positive millisecond count, got: " + ms);
                    options.TimeoutMs = (int)Math.Min(ms, int.MaxValue);
                    sawConsoleFlag = true;
                }
                else if (string.Equals(arg, "--exit-cmdlevel", StringComparison.OrdinalIgnoreCase))
                {
                    options.ExitCmdLevel = true;
                    sawConsoleFlag = true;
                }
                else if (string.Equals(arg, "--no-exit-cmdlevel", StringComparison.OrdinalIgnoreCase))
                {
                    options.ExitCmdLevel = false;
                    sawConsoleFlag = true;
                }
                else if (string.Equals(arg, "--out", StringComparison.OrdinalIgnoreCase))
                {
                    options.Out = NextValue(args, ref i);
                    sawConsoleFlag = true;
                }
                else if (arg.StartsWith("--", StringComparison.Ordinal))
                {
                    throw new UsageException("Unknown option: " + arg);
                }
                else
                {
                    if (options.Program != null)
                        throw new UsageException("Only one program file can be given, got: " + options.Program + " and " + arg);
                    options.Program = arg;
                }
            }

            //--console selects the mode outright; any console-only flag selects it
            //too. A bare --headless with nothing else keeps the old VNC meaning.
            options.ConsoleMode = sawConsoleFlag;
            return options;
        }

        private static string NextValue(string[] args, ref int i)
        {
            if (i + 1 >= args.Length)
                throw new UsageException(args[i] + " needs a value");
            i++;
            return args[i];
        }

        private static double NextNumber(string[] args, ref int i)
        {
            var value = NextValue(args, ref i);
            double parsed;
            if (!double.TryParse(value, out parsed))
                throw new UsageException(args[i - 1] + " needs a number, got: " + value);
            return parsed;
        }
    }
}