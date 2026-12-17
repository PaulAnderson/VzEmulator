using System;
using System.Globalization;

namespace VzDisasm
{
    // Thrown for a bad command line; Program exits with 1 rather than 2.
    public class UsageException : Exception
    {
        public UsageException(string message) : base(message)
        {
        }
    }

    // Hand-rolled command line parsing: one flat list of --flags with known shapes,
    // no libraries. Unknown --flags and stray positional arguments are usage errors.
    public class CliOptions
    {
        public string Source;
        public bool Boot;
        public string RomFile;
        public string DiskFile;
        public long Cycles = 25000000;
        public ushort Start;
        public bool StartSet;
        public ushort End;
        public bool EndSet;
        public string OutFile;
        public string LabelsFile;
        public bool Exec;
        public bool Ai;
        public int AiBatch = 16;
        public int AiMinExec = 1;
        public int LoadAt;
        public string RenamesFile;
        public bool Force;

        public static CliOptions Parse(string[] args)
        {
            var options = new CliOptions();

            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];

                switch (arg)
                {
                    case "--boot":
                        options.Boot = true;
                        break;
                    case "--exec":
                        options.Exec = true;
                        break;
                    case "--ai":
                        options.Ai = true;
                        break;
                    case "--force":
                        options.Force = true;
                        break;
                    case "--rom":
                        options.RomFile = RequireValue(args, ref i, arg);
                        break;
                    case "--disk":
                        options.DiskFile = RequireValue(args, ref i, arg);
                        break;
                    case "--out":
                        options.OutFile = RequireValue(args, ref i, arg);
                        break;
                    case "--labels":
                        options.LabelsFile = RequireValue(args, ref i, arg);
                        break;
                    case "--renames":
                        options.RenamesFile = RequireValue(args, ref i, arg);
                        break;
                    case "--cycles":
                        options.Cycles = ParseLong(RequireValue(args, ref i, arg), arg);
                        break;
                    case "--ai-batch":
                    case "--batch":
                        options.AiBatch = ParseInt(RequireValue(args, ref i, arg), arg);
                        break;
                    case "--ai-min-exec":
                    case "--min-exec":
                        options.AiMinExec = ParseInt(RequireValue(args, ref i, arg), arg);
                        break;
                    case "--start":
                        options.Start = ParseAddress(RequireValue(args, ref i, arg), arg);
                        options.StartSet = true;
                        break;
                    case "--end":
                        options.End = ParseAddress(RequireValue(args, ref i, arg), arg);
                        options.EndSet = true;
                        break;
                    case "--load-at":
                        options.LoadAt = ParseAddress(RequireValue(args, ref i, arg), arg);
                        break;
                    default:
                        if (arg.StartsWith("--"))
                            throw new UsageException("unknown option '" + arg + "'");
                        if (options.Source == null)
                            options.Source = arg;
                        else
                            throw new UsageException("unexpected argument '" + arg + "'");
                        break;
                }
            }

            return options;
        }

        private static string RequireValue(string[] args, ref int i, string flag)
        {
            if (i + 1 >= args.Length)
                throw new UsageException("option '" + flag + "' needs a value");
            return args[++i];
        }

        private static int ParseInt(string value, string flag)
        {
            int result;
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out result))
                throw new UsageException("option '" + flag + "' needs a number: '" + value + "'");
            return result;
        }

        private static long ParseLong(string value, string flag)
        {
            long result;
            if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out result))
                throw new UsageException("option '" + flag + "' needs a number: '" + value + "'");
            return result;
        }

        //Addresses are hex, matching the listings' own 0X7AE9 notation; the 0x prefix is
        //accepted but not required.
        public static ushort ParseAddress(string value, string flag)
        {
            var hex = value.StartsWith("0x") || value.StartsWith("0X") ? value.Substring(2) : value;
            int result;
            if (hex.Length == 0 || hex.Length > 4
                || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out result)
                || result < 0)
                throw new UsageException("option '" + flag + "' needs a hex address: '" + value + "'");
            return (ushort)result;
        }
    }
}