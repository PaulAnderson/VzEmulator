using System;
using System.IO;

namespace VzDisasm
{
    // Entry point for the command line disassembler. The three subcommands share the
    // disassembler core that lives in the VzEmulator assembly, so there is no second
    // copy of the decode, label or render code to keep in step with the GUI.
    public static class Program
    {
        public static int Main(string[] args)
        {
            //The emulator's text renderer loads Fonts/Font.png relative to the current
            //directory, and boot mode runs it, so the working directory moves to the
            //exe's directory before anything else happens.
            Directory.SetCurrentDirectory(AppDomain.CurrentDomain.BaseDirectory);

            //A boot run leaves the emulator's audio and CPU machinery alive after the
            //work is done, and a normal return from Main would wait for it and hang
            //instead of exiting. Exit terminates the process outright.
            Environment.Exit(Run(args));
            return 0; //unreachable: Exit never returns
        }

        private static int Run(string[] args)
        {
            if (args.Length == 0)
            {
                Help();
                return 1;
            }

            foreach (var arg in args)
            {
                if (arg == "-h" || arg == "--help" || arg == "help")
                {
                    Help();
                    return 0;
                }
            }

            try
            {
                switch (args[0].ToLowerInvariant())
                {
                    case "disasm":
                        return DisasmCommand.Run(Without(args, 1));
                    case "regen":
                        return RegenCommand.Run(Without(args, 1));
                    case "annotate":
                        return AnnotateCommand.Run(Without(args, 1));
                    case "mode-trace":
                        return ModeTraceCommand.Run(Without(args, 1));
                    default:
                        Console.Error.WriteLine("VzDisasm: unknown command '" + args[0] + "'.");
                        Help();
                        return 1;
                }
            }
            catch (UsageException ex)
            {
                Console.Error.WriteLine("VzDisasm: " + ex.Message);
                return 1;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("VzDisasm: " + ex);
                return 2;
            }
            finally
            {
                Console.Out.Flush();
                Console.Error.Flush();
            }
        }

        private static string[] Without(string[] args, int count)
        {
            var rest = new string[args.Length - count];
            Array.Copy(args, count, rest, 0, rest.Length);
            return rest;
        }

        private static void Help()
        {
            Console.WriteLine(@"VzDisasm - headless disassembler for the VZ-300 emulator

usage:
  VzDisasm.exe disasm [source] [options]     disassemble a program, image or booted machine
  VzDisasm.exe regen --labels <sidecar>      regenerate the listing from a saved sidecar
  VzDisasm.exe annotate --labels <sidecar>   add AI annotations to a saved sidecar
  VzDisasm.exe mode-trace [options]          boot the ROM, type text through the keyboard
                                             peripheral and dump the video-mode latches
                                             and video RAM around each batch of keys

disasm options:
  --boot                boot the machine (ROMs + disk) before disassembling.
                        Automatic for .vz sources and when no source is given;
                        required for .dsk/.scp sources
  --rom <file>          ROM to load at 0x0000 (default Roms/VZ300.ROM)
  --disk <file>         disk image to mount (.dsk or .scp)
  --cycles <n>          T-states to run before stopping in boot mode (default 25000000)
  --start <addr>        first address to disassemble
  --end <addr>          last address to disassemble (inclusive)
  --out <file>          listing output (default <source>.lst)
  --labels <file>       sidecar output (default <out>.labels)
  --exec                add '; exec=N' execution counts to the listing (boot runs)
  --ai                  annotate snippets through an OpenAI-compatible endpoint
  --ai-batch <n>        listing lines per AI request (default 16)
  --ai-min-exec <n>     only annotate lines executed at least n times (default 1)
  --load-at <addr>      offline mode: address to load raw bytes at (default 0x0000)

regen options:
  --labels <file>       sidecar to read (required)
  --renames <file>      rename commands to apply and save back into the sidecar
  --out <file>          listing output (default <sidecar minus .labels>.lst)

annotate options:
  --labels <file>       sidecar to read and update (required)
  --batch <n>           listing lines per AI request (default 16)
  --min-exec <n>        only annotate lines executed at least n times (default 1)
  --force               re-annotate addresses that already have a comment
  --out <file>          listing output (default <sidecar minus .labels>.lst)

mode-trace options:
  --rom <file>          ROM to boot (default Roms/VZ300.ROM beside the exe)
  --program <file>      load and run a program file (e.g. .vz) before the
                        boot cycles, the way the runner does it for the GUI
  --render <prefix>     also write each stage's graphics render as a PGM:
                        <prefix>-boot.pgm, <prefix>-stage1.pgm, ...
  --toggle              after the last key stage, flip bit 3 of the output
                        latch by hand (the menu toggle) and render again -
                        a pixel-path test with no ROM code involved
  --boot-cycles <n>     T-states for the boot stage (default 25000000)
  --run-cycles <n>      T-states per keystage (default 5000000)
  --keys <text>         text to type, one per stage, repeatable (\r and \n
                        escapes); default MODE(1) then enter
  --pc-trace            record executed addresses inside the interpreter
                        regions per key stage (see --pc-regions)
  --pc-regions <list>   comma-separated hex ranges for --pc-trace, e.g.
                        1C00-2000,2AE0-2C00 (default 1C00-2000,2300-2400,
                        2A00-3000,1900-1A00)

Addresses are hexadecimal; the 0x prefix is optional, so 0x7AE9 and 7AE9 agree.
With no source the machine boots the default ROMs (plus --disk, if given) and
disassembles the result. .vz sources boot the machine, load the program at its
start address and run it; other files are disassembled offline (parsed as a VzFile
if the header matches, otherwise treated as raw bytes).

AI configuration: environment variables VZDISASM_AI_KEY (required),
VZDISASM_AI_URL (default https://api.openai.com/v1) and VZDISASM_AI_MODEL
(default gpt-4o-mini), or a vzdisasm.config beside the exe with ai.url=,
ai.key= and ai.model= lines.

exit codes: 0 ok, 1 usage error, 2 fatal I/O or runtime error");
        }
    }
}