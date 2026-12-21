using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using VzEmulator;
using VzEmulator.Peripherals;
using VzEmulator.Screen;

namespace VzDisasm
{
    // mode-trace: boots the real ROM headless, types text through the real keyboard
    // peripheral (the ROM's own tokenizer consumes it), and dumps everything that decides
    // the video mode - the Au/De port latches, the memory-mapped output latch at 0x6800,
    // the ROM's own copy of it at 0x783B, and video RAM - before and after each batch of
    // keys. The point is ground truth: what MODE() actually writes, versus what
    // GraphicsPainter.SetModeFromOutputLatch makes of it. The painter's real logic is
    // replayed on the dumped latch values (PainterProbe), not re-implemented.
    public static class ModeTraceCommand
    {
        private static readonly TimeSpan StageTimeout = TimeSpan.FromMinutes(30);

        // Every "LD (D6800),A" site found by disassembling the ROM, with the notes from
        // the static analysis. The execution-count diff below says which of them the
        // machine actually ran between two snapshots.
        private static readonly int[] LatchWriteSites =
        {
            0x0002, 0x2E87, 0x3098, 0x346D, 0x3478, 0x348C,
            0x3530, 0x3539, 0x3547, 0x3550, 0x35C2, 0x38D2, 0x38E3,
        };

        // Absolute-count watch addresses: the keyboard/IRQ path found by static analysis.
        // Whether the IRQ handler even runs decides the whole model, so these get a line
        // of their own in every report - totals, and the delta since the previous stage.
        private static readonly Dictionary<int, string> WatchSites = new Dictionary<int, string>
        {
            { 0x040C, "main-loop spin (hottest address in idle trace)" },
            { 0x048E, "reads 0x7818" },
            { 0x2EB8, "IRQ vector target (0038): cursor blink + key read + S3430" },
            { 0x2EFD, "second keyboard-read vector (0040)" },
            { 0x301B, "S301B: key handler (only entered with 0x7839 bit0 clear)" },
            { 0x3039, "S3039: keyword/code expansion called from S301B" },
            { 0x3157, "L3157: character dispatch (CR/BS/ESC/printable)" },
            { 0x31AB, "L31AB: store printable, 0x7818 nonzero path" },
            { 0x31B5, "L31B5: store printable, 0x7818 zero path" },
            { 0x3430, "S3430: key-waiting flag setter" },
            { 0x343B, "S3430 A==0 delay loop (runs only when the read was 0x00)" },
            { 0x3441, "S3430 A!=0 path" },
            { 0x3ECA, "L3ECA: printable echo entry (AND 0x3F / OR 0x40 branch)" },
            { 0x3FAB, "only writer of 0x7818" },
        };

        private static readonly Dictionary<int, string> LatchSiteNotes = new Dictionary<int, string>
        {
            { 0x0002, "boot: DI, clear output latch" },
            { 0x2E87, "in the unreferenced 0x2E68 region - attribution was suspect" },
            { 0x3098, "text CLS: clears bit 3" },
            { 0x346D, "S3469: XOR 0x21 pulse, write, delay, restore" },
            { 0x3478, "S3469: XOR 0x21 pulse" },
            { 0x348C, "init: writes 0x20 to output latch" },
            { 0x3530, "cassette" },
            { 0x3539, "cassette" },
            { 0x3547, "cassette" },
            { 0x3550, "cassette" },
            { 0x35C2, "graphics->text exit (clears bit 3)" },
            { 0x38D2, "unknown site" },
            { 0x38E3, "unknown site" },
        };

        // The BASIC interpreter's home turf: the statement loop and dispatch around 0x1CC0,
        // the expression helpers it calls (0x2337), the token handler tail (0x2AE7), the
        // MODE/CLS argument evaluator (0x2B1C) and the MODE handler region (0x2E63), plus
        // the 0x1997/0x197E exit paths the dispatcher branches to.
        private static readonly string DefaultPcRegions =
            "1C00-2000,2300-2400,2A00-3000,1900-1A00";

        public static int Run(string[] args)
        {
            string romFile = null;
            string programFile = null;
            string renderPrefix = null;
            long bootCycles = 25000000;
            long runCycles = 5000000;
            var keyBatches = new List<string>();
            var pcTrace = false;
            string pcRegions = null;
            var toggleGraphicsBit = false;

            for (var i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--rom":
                        romFile = NextValue(args, ref i);
                        break;
                    case "--program":
                        programFile = NextValue(args, ref i);
                        break;
                    case "--render":
                        renderPrefix = NextValue(args, ref i);
                        break;
                    case "--toggle":
                        toggleGraphicsBit = true;
                        break;
                    case "--boot-cycles":
                        bootCycles = NextNumber(args, ref i);
                        break;
                    case "--run-cycles":
                        runCycles = NextNumber(args, ref i);
                        break;
                    case "--keys":
                        keyBatches.Add(Unescape(NextValue(args, ref i)));
                        break;
                    case "--pc-trace":
                        pcTrace = true;
                        break;
                    case "--pc-regions":
                        pcRegions = NextValue(args, ref i);
                        break;
                    default:
                        throw new UsageException("unknown option: " + args[i]);
                }
            }

            //The reported symptom came from MODE(1); that is also the default batch.
            if (keyBatches.Count == 0)
                keyBatches.Add("MODE(1)\\r");

            var rom = ResolveRom(romFile);
            Console.WriteLine("mode-trace: rom=" + Path.GetFullPath(rom));
            Console.WriteLine("             boot-cycles=" + bootCycles + " run-cycles=" + runCycles);
            if (programFile != null)
                Console.WriteLine("             program=" + Path.GetFullPath(programFile));

            //Same boot shape as HeadlessMachine: the runner sets the machine up with the
            //CPU held still, AutoStartCpu lets the task go, and a cycles callback stops
            //it after a fixed number of T-states. A --program file is loaded the same way
            //HeadlessMachine does - while the CPU is still held - so the ROM's own
            //program-start path runs it from the very first instruction.
            var machine = new Machine();
            var runner = new MachineRunner(machine);
            runner.Start(null, true, rom);
            if (programFile != null)
                runner.LoadAndRunFile(programFile);
            machine.AutoStartCpu = true;

            //The PC tracer subscribes to the CPU's after-instruction event once and filters
            //by address region, so boot (a tight idle loop) costs nothing and each key stage
            //records exactly the interpreter addresses it visited, in order.
            PcTracer tracer = null;
            if (pcTrace)
            {
                tracer = new PcTracer();
                foreach (var region in ParsePcRegions(pcRegions ?? DefaultPcRegions))
                    tracer.AddRegion(region);
                machine.Cpu.AfterInstructionExecution +=
                    (sender, e) => tracer.Record(e.Address);
                Console.WriteLine("             pc-trace regions: " + (pcRegions ?? DefaultPcRegions));
            }

            RunCycles(machine, bootCycles);
            var boot = Take(machine);
            Report("boot complete", boot, null);
            ReportReadyScan(boot.Image);
            RenderReport(boot, "boot", renderPrefix, "-boot");

            var previous = boot;
            for (var stage = 0; stage < keyBatches.Count; stage++)
            {
                var keys = keyBatches[stage];
                Console.WriteLine();
                Console.WriteLine("typing " + Quote(keys) + " through the keyboard peripheral...");
                if (tracer != null) tracer.Clear();
                machine.Keyboard.QueueKeys(keys);
                if (tracer != null) tracer.Enabled = true;
                RunCycles(machine, runCycles);
                if (tracer != null)
                {
                    tracer.Enabled = false;
                    tracer.Report("stage " + (stage + 1) + ": " + Quote(keys));
                }

                var snap = Take(machine);
                Report("stage " + (stage + 1) + ": after " + Quote(keys), snap, previous);
                RenderReport(snap, "stage " + (stage + 1), renderPrefix, "-stage" + (stage + 1));
                previous = snap;
            }

            //The decisive control: flip the graphics bit of the output latch by hand,
            //exactly what the menu's mode toggle does, and re-render. This path involves
            //no ROM code at all, so if this stage still renders wrong the defect is in
            //the pixel path, not in what MODE() leaves behind.
            if (toggleGraphicsBit)
            {
                Console.WriteLine();
                Console.WriteLine("toggling bit 3 of the output latch by hand (the menu toggle)...");
                machine.OutputLatch.Value ^= 0x08;
                RunCycles(machine, runCycles);
                var snap = Take(machine);
                Report("manual latch toggle", snap, previous);
                RenderReport(snap, "manual latch toggle", renderPrefix, "-toggle");
            }

            return 0;
        }

        //Renders the snapshot's VRAM through the app's own GraphicsModeRenderer, using the
        //same PainterProbe flag decode the report above prints. A console sketch shows what
        //the picture looks like (downsampled 2x2, luminance mapped to characters); with a
        //--render prefix each stage also writes a PGM next to where the report ran.
        private static void RenderReport(Snapshot snap, string title, string renderPrefix, string suffix)
        {
            var probe = new PainterProbe(snap.Vram, snap.AuLatch);
            var flags = probe.Probe(snap.OutputLatch);
            var graphics = (flags & ScreenConstants.ExtendedGraphicsModeFlags.G_A_graphics) != 0;

            Console.WriteLine("  render [" + title + "]:");
            if (!graphics)
            {
                Console.WriteLine("    not graphics mode - the painter would show text, no graphics render");
                return;
            }

            Bitmap bitmap;
            try
            {
                bitmap = probe.GraphicsModeRenderer.Render(null, flags);
            }
            catch (Exception ex)
            {
                Console.WriteLine("    render FAILED: " + ex.Message);
                return;
            }

            //Non-black pixel census plus bounding box: "mostly black with a green line at
            //the top" is a count and a y-range before it is a picture.
            var nonBlack = 0;
            var minX = int.MaxValue;
            var minY = int.MaxValue;
            var maxX = -1;
            var maxY = -1;
            for (var y = 0; y < bitmap.Height; y++)
                for (var x = 0; x < bitmap.Width; x++)
                {
                    var px = bitmap.GetPixel(x, y);
                    if (px.R == 0 && px.G == 0 && px.B == 0) continue;
                    nonBlack++;
                    if (x < minX) minX = x;
                    if (y < minY) minY = y;
                    if (x > maxX) maxX = x;
                    if (y > maxY) maxY = y;
                }

            Console.WriteLine("    {0}x{1}px, {2} non-black pixels ({3:P1})",
                bitmap.Width, bitmap.Height, nonBlack,
                bitmap.Width * bitmap.Height == 0 ? 0d : (double)nonBlack / (bitmap.Width * bitmap.Height));
            if (nonBlack > 0)
                Console.WriteLine("    bounding box: x {0}..{1}, y {2}..{3}", minX, maxX, minY, maxY);

            //Console sketch: mean luminance per 2x2 block, 2x downsampled.
            var chars = " .:-=+*#%@";
            var sketch = new StringBuilder();
            for (var y = 0; y < bitmap.Height; y += 2)
            {
                for (var x = 0; x < bitmap.Width; x += 2)
                {
                    long sum = 0;
                    for (var dy = 0; dy < 2 && y + dy < bitmap.Height; dy++)
                        for (var dx = 0; dx < 2 && x + dx < bitmap.Width; dx++)
                        {
                            var px = bitmap.GetPixel(x + dx, y + dy);
                            sum += (long)(px.R * 299 + px.G * 587 + px.B * 114) / 1000;
                        }
                    var level = sum / 4; //0..255 across the 4 samples
                    var index = (int)(level * (chars.Length - 1) / 255);
                    sketch.Append(chars[index]);
                }
                sketch.Append('\n');
            }
            foreach (var line in sketch.ToString().Split('\n'))
                Console.WriteLine("    |" + line + "|");

            if (renderPrefix != null)
            {
                var path = renderPrefix + suffix + ".pgm";
                WritePgm(path, bitmap);
                Console.WriteLine("    wrote " + Path.GetFullPath(path));

                //The VRAM the render actually read, as raw bytes - the console dump above
                //decodes text and can hide non-printable values, and telling "what bytes"
                //from "what the renderer did with them" apart needs both sides on disk.
                var vramPath = renderPrefix + suffix + "-vram.bin";
                File.WriteAllBytes(vramPath, snap.Vram);
                Console.WriteLine("    wrote " + Path.GetFullPath(vramPath));
            }
        }

        //Minimal binary PGM: the renderer's picture as grayscale, viewable with any image
        //viewer and diffable with plain tools.
        private static void WritePgm(string path, Bitmap bitmap)
        {
            using (var writer = new BinaryWriter(File.Create(path)))
            {
                writer.Write(System.Text.Encoding.ASCII.GetBytes("P5\n"));
                writer.Write(System.Text.Encoding.ASCII.GetBytes(
                    bitmap.Width + " " + bitmap.Height + "\n255\n"));
                for (var y = 0; y < bitmap.Height; y++)
                    for (var x = 0; x < bitmap.Width; x++)
                    {
                        var px = bitmap.GetPixel(x, y);
                        writer.Write((byte)((px.R * 299 + px.G * 587 + px.B * 114) / 1000));
                    }
            }
        }

        //Parses "1C00-2000,2A00-3000" into inclusive-of-start/exclusive-of-end ranges.
        //A bare hex value ("1D5A") becomes a one-instruction range.
        private static List<int[]> ParsePcRegions(string text)
        {
            var regions = new List<int[]>();
            foreach (var part in text.Split(','))
            {
                var piece = part.Trim();
                if (piece.Length == 0)
                    continue;
                var dash = piece.IndexOf('-');
                if (dash < 0)
                    regions.Add(new[] { Convert.ToInt32(piece, 16), Convert.ToInt32(piece, 16) + 1 });
                else
                    regions.Add(new[]
                    {
                        Convert.ToInt32(piece.Substring(0, dash), 16),
                        Convert.ToInt32(piece.Substring(dash + 1), 16),
                    });
            }
            if (regions.Count == 0)
                throw new UsageException("--pc-regions contained no usable ranges");
            return regions;
        }

        //Runs exactly 'cycles' more T-states and waits for the CPU task to finish. The
        //cycles callback is a single slot (Machine.cs), so each stage installs its own;
        //it fires one instruction early, StopCpuAfterNextInstruction lets the last one
        //finish, and WaitForCpuStop joins the task.
        private static void RunCycles(Machine machine, long cycles)
        {
            var done = new ManualResetEvent(false);
            machine.SetCyclesCallback(delegate
            {
                machine.StopCpuAfterNextInstruction();
                done.Set();
            }, (int)Math.Min(cycles, int.MaxValue));

            //The previous stage's stop ends the CPU task; Continue() can start it again
            //(this is the same check MachineRunner's capture methods make).
            if (machine.Cpu.State != CpuState.Running)
                machine.StartCpuTask();

            if (!done.WaitOne(StageTimeout))
                throw new TimeoutException("the machine did not stop after " + cycles + " cycles");
            machine.WaitForCpuStop();
        }

        private static Snapshot Take(Machine machine)
        {
            var image = machine.Cpu.Memory.GetContents(0, 0x10000);

            var exec = new int[0x10000];
            for (var address = 0; address < 0x10000; address++)
                exec[address] = machine.ExecutionProfile.CountAt((ushort)address);

            return new Snapshot
            {
                Cycles = machine.ClockCycleCount,
                Instructions = machine.InstructionCount,
                OutputLatch = machine.OutputLatch.Value,
                AuLatch = machine.AuExtendedGraphicsLatch.Value,
                DeLatch = machine.DeExtendedGraphicsLatch.Value,
                OutLatchCopy = image[0x783B],
                Vram = (byte[])machine.VideoMemory.Content.Clone(),
                Exec = exec,
                Image = image,
            };
        }

        private static void Report(string title, Snapshot snap, Snapshot previous)
        {
            Console.WriteLine();
            Console.WriteLine("== " + title + " ==");
            Console.WriteLine("  cycles={0:N0}  instructions={1:N0}", snap.Cycles, snap.Instructions);
            Console.WriteLine("  OutputLatch (mem 0x6800) = 0x{0:X2}", snap.OutputLatch);
            Console.WriteLine("  Au latch (ports 0x20-2F) = 0x{0:X2}", snap.AuLatch);
            Console.WriteLine("  De latch (ports 0xD0-DF) = 0x{0:X2}", snap.DeLatch);
            Console.WriteLine("  OUT_LATCH_COPY (0x783B)  = 0x{0:X2}", snap.OutLatchCopy);
            Console.WriteLine("  0x7800: " + Hex(snap.Image, 0x7800, 32) + "   (0x7818 = 0x" +
                snap.Image[0x7818].ToString("X2") + ")");
            Console.WriteLine("  0x7830: " + Hex(snap.Image, 0x7830, 32));

            DescribePainterMode(snap);
            ReportVram(snap.Vram);
            ReportWatch(snap, previous);

            if (previous != null)
            {
                ReportExecDiff(previous, snap);
                ReportVramDiff(previous.Vram, snap.Vram);
            }
        }

        // The keyboard/IRQ watch addresses, absolute and since the previous stage. A zero
        // total at 0x2EB8 would mean the interrupt line never actually fires; heavy totals
        // at 0x343B with a read value that is never 0x00 would mean something else is going
        // on with what the ROM sees.
        private static void ReportWatch(Snapshot snap, Snapshot previous)
        {
            Console.WriteLine("  keyboard/IRQ watch addresses:");
            foreach (var site in WatchSites)
            {
                var total = snap.Exec[site.Key];
                var delta = previous == null ? -1 : snap.Exec[site.Key] - previous.Exec[site.Key];
                string deltaText = delta < 0 ? "" : "+" + delta.ToString("N0");
                Console.WriteLine("    {0:X4}  total x{1,-9} since-prev {2,-12} {3}",
                    site.Key, total, deltaText, site.Value);
            }
        }

        //The app's painter, fed the dumped latches: whatever this says is what the window
        //shows for these latch values - mode flags, the M6847 mode they select, and
        //whether it is even in graphics mode.
        private static void DescribePainterMode(Snapshot snap)
        {
            var probe = new PainterProbe(snap.Vram, snap.AuLatch);
            var flags = probe.Probe(snap.OutputLatch);

            var gm0 = (flags & ScreenConstants.ExtendedGraphicsModeFlags.GM0) != 0;
            var gm1 = (flags & ScreenConstants.ExtendedGraphicsModeFlags.GM1) != 0;
            var gm2 = (flags & ScreenConstants.ExtendedGraphicsModeFlags.GM2) != 0;
            var mode = ModeGeometryFor(gm0, gm1, gm2);

            var names = new List<string>();
            if (gm0) names.Add("GM0");
            if (gm1) names.Add("GM1");
            if (gm2) names.Add("GM2");
            if ((flags & ScreenConstants.ExtendedGraphicsModeFlags.CSS_BackColour) != 0) names.Add("CSS");
            if ((flags & ScreenConstants.ExtendedGraphicsModeFlags.SG6) != 0) names.Add("SG6");

            var graphics = (flags & ScreenConstants.ExtendedGraphicsModeFlags.G_A_graphics) != 0;
            Console.WriteLine("  Painter decodes: flags=0x{0:X2} [{1}] -> {2} {3}x{4} - {5}",
                (byte)flags, names.Count == 0 ? "no GM/CSS bits" : string.Join("+", names.ToArray()),
                mode.Name, mode.Width, mode.PixelRows,
                graphics ? "GRAPHICS MODE" : "TEXT MODE (G_A_graphics clear)");
        }

        //The report only needs the mode's name and pixel geometry, so the GM truth table
        //lives here rather than in a referenced package: index = gm2*4 + gm1*2 + gm0.
        private struct ModeGeometry
        {
            public readonly string Name;
            public readonly int Width;
            public readonly int PixelRows;

            public ModeGeometry(string name, int width, int pixelRows)
            {
                Name = name;
                Width = width;
                PixelRows = pixelRows;
            }
        }

        private static ModeGeometry ModeGeometryFor(bool gm0, bool gm1, bool gm2)
        {
            switch ((gm2 ? 4 : 0) | (gm1 ? 2 : 0) | (gm0 ? 1 : 0))
            {
                case 0: return new ModeGeometry("CG1", 64, 64);    // Colour Graphics 1
                case 1: return new ModeGeometry("RG1", 128, 64);   // Resolution Graphics 1
                case 2: return new ModeGeometry("CG2", 128, 64);   // Colour Graphics 2
                case 3: return new ModeGeometry("RG2", 128, 96);   // Resolution Graphics 2
                case 4: return new ModeGeometry("CG3", 128, 96);   // Colour Graphics 3
                case 5: return new ModeGeometry("RG3", 128, 192);  // Resolution Graphics 3
                case 6: return new ModeGeometry("CG6", 128, 192);  // Colour Graphics 6
                default: return new ModeGeometry("RG6", 256, 192); // Resolution Graphics 6
            }
        }

        private static void ReportVram(byte[] vram)
        {
            var nonZero = 0;
            var first = -1;
            var last = -1;
            for (var i = 0; i < vram.Length; i++)
                if (vram[i] != 0)
                {
                    nonZero++;
                    if (first < 0) first = i;
                    last = i;
                }

            if (nonZero == 0)
            {
                Console.WriteLine("  VRAM 0x7000-0x77FF: all zero");
                return;
            }

            Console.WriteLine("  VRAM 0x7000-0x77FF: {0} non-zero bytes, 0x{1:X4}..0x{2:X4}",
                nonZero, 0x7000 + first, 0x7000 + last);

            //Up to 16 non-zero screen rows, decoded with the app's own GetText rules
            //(c < 0x20 -> c + 0x40; 0x60..0x7F -> c - 0x40; else unchanged) so echoes and
            //CLS fill are readable straight from the dump. A text row is 64 bytes; print
            //it in two 32-byte halves so nothing past column 16 hides.
            var rows = 0;
            for (var rowStart = 0; rowStart < vram.Length && rows < 16; rowStart += 64)
            {
                var nonZeroInRow = false;
                for (var i = rowStart; i < rowStart + 64 && i < vram.Length; i++)
                    if (vram[i] != 0) { nonZeroInRow = true; break; }
                if (!nonZeroInRow) continue;
                rows++;
                Console.WriteLine("    {0:X4}: |{1}|", 0x7000 + rowStart, DecodeVramLine(vram, rowStart, 64));
            }
            if (rows >= 16)
                Console.WriteLine("    ... (more non-zero rows)");
        }

        //Applies TextModeRenderer.GetText's code map to one row of 'count' bytes.
        private static string DecodeVramLine(byte[] vram, int offset, int count)
        {
            var builder = new StringBuilder();
            for (var i = 0; i < count && offset + i < vram.Length; i++)
            {
                var c = vram[offset + i];
                if (c == 0) { builder.Append("."); continue; }
                if (c < 0x20)
                {
                    c += 0x40; // control codes keep their meaning after the map
                    if (c < 0x20 || c >= 0x7F) builder.Append("<" + c.ToString("X2") + ">");
                    else builder.Append(c);
                    continue;
                }
                if (c >= 0x60 && c < 0x80) c -= 0x40;
                builder.Append((char)c);
            }
            return builder.ToString();
        }

        private static void ReportVramDiff(byte[] before, byte[] after)
        {
            var changed = 0;
            var first = -1;
            var last = -1;
            for (var i = 0; i < after.Length; i++)
                if (after[i] != before[i])
                {
                    changed++;
                    if (first < 0) first = i;
                    last = i;
                }

            if (changed == 0)
            {
                Console.WriteLine("  VRAM since previous stage: unchanged");
                return;
            }

            Console.WriteLine("  VRAM since previous stage: {0} bytes changed, 0x{1:X4}..0x{2:X4}",
                changed, 0x7000 + first, 0x7000 + last);

            //Dump the screen rows that changed, at most 24 of them, as decoded text.
            var rows = 0;
            for (var rowStart = 0; rowStart < after.Length && rows < 24; rowStart += 64)
            {
                var rowChanged = false;
                for (var i = rowStart; i < rowStart + 64 && i < after.Length; i++)
                    if (after[i] != before[i]) { rowChanged = true; break; }
                if (!rowChanged) continue;
                rows++;
                Console.WriteLine("    {0:X4}: |{1}|", 0x7000 + rowStart, DecodeVramLine(after, rowStart, 64));
            }
            if (rows >= 24)
                Console.WriteLine("    ... (more changed rows)");
        }

        //Which ROM instructions ran between the two snapshots. The thirteen known output
        //-latch write sites get their own list; everything else is summarised by the
        //hottest addresses, so an unexpected write path cannot hide.
        private static void ReportExecDiff(Snapshot before, Snapshot after)
        {
            var latchHits = new List<int>();
            var others = new List<KeyValuePair<int, int>>(); // delta, address
            var changed = 0;

            for (var address = 0; address < 0x10000; address++)
            {
                var delta = after.Exec[address] - before.Exec[address];
                if (delta <= 0) continue;
                changed++;
                if (Array.BinarySearch(LatchWriteSites, address) >= 0)
                    latchHits.Add(address);
                else
                    others.Add(new KeyValuePair<int, int>(delta, address));
            }

            Console.WriteLine("  instructions executed since previous stage: {0:N0} across {1} addresses",
                after.Instructions - before.Instructions, changed);

            if (latchHits.Count == 0)
                Console.WriteLine("  output-latch write sites (LD (6800),A): none executed");
            else
            {
                Console.WriteLine("  output-latch write sites (LD (6800),A) executed:");
                foreach (var address in latchHits)
                {
                    var delta = after.Exec[address] - before.Exec[address];
                    string note;
                    LatchSiteNotes.TryGetValue(address, out note);
                    Console.WriteLine("    {0:X4}  x{1,-6} {2}", address, delta, note);
                }
            }

            others.Sort(delegate (KeyValuePair<int, int> a, KeyValuePair<int, int> b)
            {
                return b.Key.CompareTo(a.Key);
            });

            Console.WriteLine("  hottest other addresses:");
            for (var i = 0; i < others.Count && i < 12; i++)
                Console.WriteLine("    {0:X4}  x{1}", others[i].Value, others[i].Key);
        }

        private static void ReportReadyScan(byte[] image)
        {
            var hits = new List<string>();
            for (var i = 0; i + 5 <= image.Length; i++)
                if (image[i] == 'R' && image[i + 1] == 'E' && image[i + 2] == 'A' &&
                    image[i + 3] == 'D' && image[i + 4] == 'Y')
                    hits.Add(i.ToString("X4"));
            Console.WriteLine("  'READY' literals in memory: " +
                (hits.Count == 0 ? "none" : string.Join(", ", hits.ToArray())));
        }

        private static string ResolveRom(string requested)
        {
            if (requested != null)
            {
                if (!File.Exists(requested))
                    throw new UsageException("ROM not found: " + requested);
                return requested;
            }

            //Next to the exe first, then the emulator's own output and source folders.
            var candidates = new[]
            {
                Path.Combine("Roms", "VZ300.ROM"),
                Path.Combine("..", "..", "..", "VzEmulator", "bin", "Debug", "Roms", "VZ300.ROM"),
                Path.Combine("..", "..", "..", "VzEmulator", "Roms", "VZ300.Rom"),
            };
            foreach (var candidate in candidates)
                if (File.Exists(candidate))
                    return candidate;

            throw new UsageException("VZ300.ROM not found next to the exe or in the VzEmulator folders; pass --rom <file>");
        }

        private static string NextValue(string[] args, ref int i)
        {
            if (i + 1 >= args.Length)
                throw new UsageException(args[i] + " needs a value");
            i++;
            return args[i];
        }

        private static long NextNumber(string[] args, ref int i)
        {
            var value = NextValue(args, ref i);
            long parsed;
            if (!long.TryParse(value, out parsed))
                throw new UsageException(args[i - 1] + " needs a number, got: " + value);
            return parsed;
        }

        //The command line cannot carry a real carriage return, so \r and \n are accepted
        //as escapes in --keys.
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

        private static string Quote(string value)
        {
            var builder = new StringBuilder("\"");
            foreach (var c in value)
            {
                switch (c)
                {
                    case '\r': builder.Append("\\r"); break;
                    case '\n': builder.Append("\\n"); break;
                    case '"': builder.Append("\\\""); break;
                    default: builder.Append(c); break;
                }
            }
            return builder.Append('"').ToString();
        }

        private static string Hex(byte[] data, int start, int count)
        {
            var builder = new StringBuilder();
            for (var i = start; i < start + count && i < data.Length; i++)
            {
                if (builder.Length > 0) builder.Append(' ');
                builder.Append(data[i].ToString("X2"));
            }
            return builder.ToString();
        }

        //Records the sequence of executed addresses that fall inside the configured regions,
        //one stage at a time. The record runs on the CPU thread, so the enable flag is
        //volatile and the list is only read after the stage has stopped.
        // Region-filtered instruction recorder. A flat ordered trace fills its cap within
        // a few thousand instructions when a spin loop (0x040C/0x040E) is hot, so this
        // records a per-address histogram plus the transition edges between recorded
        // addresses. The edges answer "what is the control flow" even when the addresses
        // repeat a hundred thousand times; repeated edge (A->B) entries are collapsed to
        // the first occurrence with a loop count.
        private sealed class PcTracer
        {
            private const int EdgeCap = 32768;
            private readonly List<int[]> _regions = new List<int[]>();
            private readonly Dictionary<ushort, int> _counts = new Dictionary<ushort, int>();
            private readonly Dictionary<int, int> _edges = new Dictionary<int, int>();
            private ushort _last;
            private long _total;
            private int _truncatedEdges;

            public volatile bool Enabled;

            public void AddRegion(int[] region)
            {
                _regions.Add(region);
            }

            public void Record(ushort address)
            {
                if (!Enabled)
                    return;
                int count;
                var inRegion = false;
                foreach (var region in _regions)
                {
                    if (address >= region[0] && address < region[1]) { inRegion = true; break; }
                }
                if (!inRegion)
                    return;
                _counts.TryGetValue(address, out count);
                _counts[address] = count + 1;
                _total++;
                if (_last != 0)
                {
                    var key = (_last << 16) | address;
                    int n;
                    if (_edges.TryGetValue(key, out n))
                    {
                        if (n < int.MaxValue)
                            _edges[key] = n + 1;
                    }
                    else if (_edges.Count < EdgeCap)
                    {
                        _edges[key] = 1;
                    }
                    else
                    {
                        _truncatedEdges++;
                    }
                }
                _last = address;
            }

            public void Clear()
            {
                lock (_counts)
                {
                    _counts.Clear();
                    _edges.Clear();
                    _last = 0;
                    _total = 0;
                    _truncatedEdges = 0;
                }
            }

            public void Report(string title)
            {
                lock (_counts)
                {
                    Console.WriteLine();
                    Console.WriteLine("== pc trace " + title + " == " + _total +
                        " in-region instructions, " + _counts.Count + " unique addresses" +
                        (_truncatedEdges > 0 ? " (" + _truncatedEdges + " edges beyond cap)" : ""));

                    // Hot addresses first: the spin loops are the signal-to-noise story.
                    var ranked = new List<KeyValuePair<ushort, int>>(_counts);
                    ranked.Sort((a, b) => b.Value.CompareTo(a.Value));
                    Console.WriteLine("  hot addresses:");
                    for (var i = 0; i < ranked.Count && i < 24; i++)
                    {
                        Console.WriteLine("    {0:X4} x{1}", ranked[i].Key, ranked[i].Value);
                    }

                    // Control flow: every transition seen, hottest first, then the
                    // single-occurrence ones as a compact sorted set.
                    Console.WriteLine("  edges (from->to xN), hottest 40:");
                    var rankedEdges = new List<KeyValuePair<int, int>>(_edges);
                    rankedEdges.Sort((a, b) => b.Value.CompareTo(a.Value));
                    var line = new StringBuilder();
                    for (var i = 0; i < rankedEdges.Count && i < 40; i++)
                    {
                        var k = rankedEdges[i].Key;
                        line.Append(((k >> 16) & 0xFFFF).ToString("X4")).Append("->")
                            .Append((k & 0xFFFF).ToString("X4"))
                            .Append(" x").Append(rankedEdges[i].Value).Append("  ");
                        if (line.Length > 96)
                        {
                            Console.WriteLine("    " + line);
                            line.Length = 0;
                        }
                    }
                    if (line.Length > 0)
                    {
                        Console.WriteLine("    " + line);
                        line.Length = 0;
                    }
                    var once = new List<int>();
                    foreach (var kv in _edges)
                    {
                        if (kv.Value == 1)
                            once.Add(kv.Key);
                    }
                    once.Sort();
                    if (once.Count > 0)
                    {
                        line.Append("single-use transitions: ");
                        for (var i = 0; i < once.Count; i++)
                        {
                            var k = once[i];
                            line.Append(((k >> 16) & 0xFFFF).ToString("X4")).Append("->")
                                .Append((k & 0xFFFF).ToString("X4")).Append("  ");
                            if (line.Length > 96 || i + 1 == once.Count)
                            {
                                Console.WriteLine("    " + line);
                                line.Length = 0;
                            }
                        }
                    }
                }
            }
        }

        private sealed class Snapshot
        {
            public double Cycles;
            public double Instructions;
            public byte OutputLatch;
            public byte AuLatch;
            public byte DeLatch;
            public byte OutLatchCopy;
            public byte[] Vram;
            public byte[] Image;
            public int[] Exec;
        }
    }

    //A GraphicsPainter whose only job is to expose the protected SetModeFromOutputLatch:
    //the harness replays the painter's real flag logic on the dumped latch values, so its
    //prediction is the app's actual behaviour, not a re-implementation of it.
    internal sealed class PainterProbe : GraphicsPainter
    {
        public PainterProbe(byte[] vram, byte auLatchValue)
            : base(vram, new ByteLatch(), 0, new ByteLatch { Value = auLatchValue })
        { }

        public ScreenConstants.ExtendedGraphicsModeFlags Probe(byte outputLatchValue)
        {
            SetModeFromOutputLatch(outputLatchValue);
            return ExtendedGraphicsMode;
        }
    }

    //A fixed-value latch stand-in for the probe painter.
    internal sealed class ByteLatch : ILatchValue
    {
        private byte _value;

        public byte Value
        {
            get { return _value; }
            set { _value = value; }
        }
    }
}