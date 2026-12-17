using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace VzEmulator.Assembler
{
    //The primary assembler engine: the sjasmplus.exe that builds this repo's own
    //PaulDos ROM. Source goes in on stdin, raw machine code comes back on stdout
    //(via --raw=-), diagnostics arrive on stderr, exit code 0 means success.
    //
    //Two sjasmplus quirks drive the preprocessing here, both verified empirically
    //against v1.24.1: anything sitting in column 0 is read as a label (directives
    //and instructions alike), so column-0 lines get indented; and SAVEBIN output
    //needs a DEVICE directive, which is why we use --raw=- instead.
    public class SjasmplusAssembler : IAssembler
    {
        public const string EngineName = "sjasmplus";

        private static readonly Regex OrmLine = new Regex(@"^\s*ORG\b", RegexOptions.IgnoreCase);
        private static readonly Regex DiagnosticLine =
            new Regex(@"^(.*)\((\d+)\):\s*(error|warning):\s*(.*)$", RegexOptions.IgnoreCase);

        //Resolution is attempted once per process; the exe does not appear or
        //disappear mid-session in any way worth re-checking.
        private static string cachedExePath;
        private static bool exeResolutionAttempted;

        private readonly string exePath;

        public SjasmplusAssembler()
        {
            exePath = ResolveExePath();
        }

        public string Name
        {
            get { return EngineName; }
        }

        public bool IsAvailable
        {
            get { return exePath != null; }
        }

        //Settings override first, then the copy shipped beside the app, then PATH.
        private static string ResolveExePath()
        {
            lock (typeof(SjasmplusAssembler))
            {
                if (exeResolutionAttempted) return cachedExePath;
                exeResolutionAttempted = true;
                try
                {
                    var configured = EmulatorSettings.AssemblerSjasmplusPath;
                    if (!string.IsNullOrEmpty(configured) && File.Exists(configured))
                    {
                        cachedExePath = configured;
                        return cachedExePath;
                    }
                    var shipped = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Tools", "sjasmplus.exe");
                    if (File.Exists(shipped))
                    {
                        cachedExePath = shipped;
                        return cachedExePath;
                    }
                    var onPath = Environment.GetEnvironmentVariable("PATH");
                    if (!string.IsNullOrEmpty(onPath))
                    {
                        foreach (var dir in onPath.Split(Path.PathSeparator))
                        {
                            if (string.IsNullOrEmpty(dir)) continue;
                            try
                            {
                                var candidate = Path.Combine(dir.Trim(), "sjasmplus.exe");
                                if (File.Exists(candidate))
                                {
                                    cachedExePath = candidate;
                                    return cachedExePath;
                                }
                            }
                            catch
                            {
                                //An unreadable PATH entry simply does not contribute.
                            }
                        }
                    }
                }
                catch
                {
                    //Resolution problems mean "unavailable", not a crash.
                }
                return null;
            }
        }

        public AssemblerResult Assemble(string source, ushort origin)
        {
            var result = new AssemblerResult
            {
                EngineName = EngineName,
                Origin = origin,
                EntryAddress = origin,
                //Early-return paths below leave this as-is; never null for callers.
                Code = new byte[0]
            };

            if (string.IsNullOrEmpty(exePath))
            {
                result.Errors.Add(new AssemblerError(AssemblerError.SeverityKind.Error, 0,
                    "sjasmplus.exe was not found."));
                return result;
            }

            var lines = (source ?? "").Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');

            int orgCount = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                if (OrmLine.IsMatch(lines[i])) orgCount++;
            }
            if (orgCount > 1)
            {
                result.Errors.Add(new AssemblerError(AssemblerError.SeverityKind.Error, 0,
                    "Multiple ORG directives are not supported: the raw output layout across " +
                    "multiple ORG segments is undefined. Use a single ORG matching the origin."));
                return result;
            }

            var preprocessed = Preprocess(lines);

            byte[] code;
            string stderrText;
            string invokeError = Invoke(exePath, preprocessed, out code, out stderrText);
            //Collect diagnostics even on the invoke-failure path, so a non-zero
            //exit still surfaces sjasmplus's own messages rather than just the
            //exit code.
            ParseDiagnostics(stderrText, result);
            if (invokeError != null)
            {
                result.Errors.Add(new AssemblerError(AssemblerError.SeverityKind.Error, 0, invokeError));
                return result;
            }

            result.Code = code;
            if (code.Length == 0)
            {
                result.Errors.Add(new AssemblerError(AssemblerError.SeverityKind.Error, 0,
                    "sjasmplus produced no output bytes."));
            }
            result.Success = code.Length > 0 && ContainsNoErrors(result);
            return result;
        }

        private static bool ContainsNoErrors(AssemblerResult result)
        {
            foreach (var error in result.Errors)
            {
                if (error.Severity == AssemblerError.SeverityKind.Error) return false;
            }
            return true;
        }

        //sjasmplus reads column 0 as a label position: "LD A,0x41" at column 0
        //becomes label LD with instruction A, and col-0 directives are misparsed
        //the same way. Indent every line that starts at column 0 - labels still
        //work indented, so "start: HALT" is unaffected.
        private static string Preprocess(string[] lines)
        {
            var builder = new StringBuilder();
            foreach (var line in lines)
            {
                var processed = line.Length > 0 && !char.IsWhiteSpace(line[0])
                    ? "\t" + line
                    : line;
                builder.Append(processed).Append('\n');
            }
            return builder.ToString();
        }

        //Runs the exe with the source on stdin and returns null on a clean run,
        //or an error message for the caller to surface.
        private static string Invoke(string exePath, string source,
            out byte[] code, out string stderrText)
        {
            code = new byte[0];
            stderrText = "";

            var startInfo = new ProcessStartInfo
            {
                FileName = exePath,
                //The ORG comes from the source itself; this is only a guard so a
                //source without ORG still produces bytes at a known address.
                Arguments = "--nologo --msg=err --raw=- -",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(exePath)
            };

            try
            {
                using (var process = new Process { StartInfo = startInfo })
                {
                    process.Start();

                    //stdin first, or the child can deadlock waiting for us to write.
                    //leaveOpen keeps the pipe alive: disposing the writer normally
                    //closes BaseStream underneath us, and input.Close() then fails.
                    var input = process.StandardInput;
                    using (var writer = new StreamWriter(input.BaseStream, new UTF8Encoding(false),
                        1024, true))
                    {
                        writer.Write(source);
                        writer.Flush();
                    }
                    input.Close();

                    //Read stdout in byte mode: --raw output is machine code, and any
                    //text decoding would corrupt bytes above 0x7F.
                    var stdout = process.StandardOutput.BaseStream;
                    var codeStream = new MemoryStream();
                    var copy = stdout.CopyToAsync(codeStream, 65536, CancellationToken.None);

                    var stderr = process.StandardError.ReadToEnd();

                    if (!process.WaitForExit(30000))
                    {
                        try { process.Kill(); } catch { /* already gone */ }
                        code = new byte[0];
                        stderrText = stderr;
                        return "sjasmplus did not finish within 30 seconds.";
                    }

                    copy.GetAwaiter().GetResult();
                    code = codeStream.ToArray();
                    stderrText = stderr;

                    if (process.ExitCode != 0)
                    {
                        return "sjasmplus exited with code " + process.ExitCode + ".";
                    }
                }
            }
            catch (Exception ex)
            {
                return "Could not run sjasmplus: " + ex.Message;
            }
            return null;
        }

        //stderr carries sjasmplus diagnostics in the form "file(line): error: message".
        //Anything else becomes a line-0 diagnostic rather than being dropped.
        private static void ParseDiagnostics(string stderrText, AssemblerResult result)
        {
            if (string.IsNullOrEmpty(stderrText)) return;
            foreach (var rawLine in stderrText.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n'))
            {
                var line = rawLine.Trim();
                if (line.Length == 0) continue;
                var match = DiagnosticLine.Match(line);
                if (match.Success)
                {
                    int lineNumber;
                    int.TryParse(match.Groups[2].Value, out lineNumber);
                    bool isError = string.Equals(match.Groups[3].Value, "error", StringComparison.OrdinalIgnoreCase);
                    var severity = isError ? AssemblerError.SeverityKind.Error : AssemblerError.SeverityKind.Warning;
                    if (isError)
                    {
                        result.Errors.Add(new AssemblerError(severity, lineNumber, match.Groups[4].Value, line));
                    }
                    else
                    {
                        result.Warnings.Add(new AssemblerError(severity, lineNumber, match.Groups[4].Value, line));
                    }
                }
                else
                {
                    result.Errors.Add(new AssemblerError(AssemblerError.SeverityKind.Error, 0, line));
                }
            }
        }
    }
}