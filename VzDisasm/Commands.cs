using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using VzEmulator.Debug;

namespace VzDisasm
{
    // disasm: one source, three modes. A .vz file boots the machine, runs it, then
    // disassembles all of memory; a .dsk/.scp image does the same with --boot; anything
    // else is disassembled offline with no CPU involved.
    public static class DisasmCommand
    {
        public static int Run(string[] args)
        {
            var options = CliOptions.Parse(args);

            var diskFile = options.DiskFile;
            string programFile = null;

            if (options.Source != null)
            {
                if (!File.Exists(options.Source))
                    throw new UsageException("source file not found: " + options.Source);

                var extension = Path.GetExtension(options.Source).ToLowerInvariant();

                //A .vz file is a program, not a snapshot: the only way to see where it
                //really lives is to let the machine run it.
                if (extension == ".vz")
                {
                    options.Boot = true;
                    programFile = options.Source;
                }
                else if (extension == ".dsk" || extension == ".scp")
                {
                    if (!options.Boot)
                        throw new UsageException(extension + " sources need --boot (they are disk images, not memory)");
                    diskFile = options.Source;
                }
            }

            if (options.Source == null)
            {
                //No source means boot anyway: the user may simply want a disassembly of
                //the machine's own ROMs, with or without a disk image.
                options.Boot = true;
            }
            byte[] memory;
            ushort start;
            ushort end;
            string mode;
            var provenance = new StringBuilder();
            var ports = new List<SidecarPort>();
            Dictionary<int, int> exec = null;
            Func<int, int> execAt = null;

            var labels = new AddressLabels();
            DefaultLabels.AssignGenerated(labels);

            if (options.Boot)
            {
                var headless = new HeadlessMachine();
                var recorder = new BusRecorder();
                recorder.Attach(headless.Machine.Cpu);

                var rom = options.RomFile ?? Path.Combine("Roms", "VZ300.ROM");
                provenance.Append("rom=").Append(rom)
                    .Append(" disk=").Append(diskFile ?? "(none)")
                    .Append(" program=").Append(programFile ?? "(none)")
                    .Append(" cycles=").Append(options.Cycles);

                headless.Boot(rom, diskFile, programFile, options.Cycles);
                memory = headless.Machine.Cpu.Memory.GetContents(0, 0x10000);

                foreach (var port in recorder.PortsTouched())
                    ports.Add(new SidecarPort
                    {
                        Address = port,
                        Name = DeviceMap.NameForPort(port),
                        Hits = recorder.PortHitsAt(port),
                    });

                //The most-written addresses get placeholder Dxxxx names so they are easy
                //to find and rename later.
                foreach (var address in recorder.MostWrittenAddresses(1024))
                    labels.AssignGenerated((ushort)address, "D" + address.ToString("X4"));

                if (options.Exec || options.Ai)
                {
                    exec = new Dictionary<int, int>();
                    for (var address = 0; address < 0x10000; address++)
                    {
                        var count = headless.Machine.ExecutionProfile.CountAt((ushort)address);
                        if (count > 0)
                            exec[address] = count;
                    }
                    execAt = ListingRenderer.MakeExecLookup(exec);
                }

                start = options.StartSet ? options.Start : (ushort)0;
                end = options.EndSet ? options.End : ushort.MaxValue;
                mode = "boot";
            }
            else
            {
                if (options.Exec)
                    Console.Error.WriteLine("VzDisasm: --exec has no effect offline; there is no execution data.");

                var bytes = File.ReadAllBytes(options.Source);
                byte[] content;
                ushort loadStart;
                if (VzFileReader.IsVzFile(bytes))
                {
                    var parsed = VzFileReader.Parse(bytes);
                    content = parsed.Content;
                    loadStart = parsed.StartAddress;
                    provenance.Append("file=").Append(Path.GetFileName(options.Source))
                        .Append(" vzfile type=0X").Append(parsed.FileType.ToString("X2"));
                }
                else
                {
                    content = bytes;
                    loadStart = (ushort)options.LoadAt;
                    provenance.Append("file=").Append(Path.GetFileName(options.Source)).Append(" raw");
                }

                var loadEnd = (long)loadStart + content.Length - 1;
                if (content.Length == 0 || loadEnd > 0xFFFF)
                    throw new UsageException("source does not fit in 64K from 0X" + loadStart.ToString("X4"));

                memory = new byte[0x10000];
                Array.Copy(content, 0, memory, loadStart, content.Length);

                start = options.StartSet ? options.Start : loadStart;
                end = options.EndSet ? options.End : (ushort)loadEnd;
                mode = "offline";
            }

            if (start > end)
                throw new UsageException("--start is after --end");

            var outFile = options.OutFile
                ?? (options.Source != null ? Path.ChangeExtension(options.Source, ".lst") : "boot.lst");
            var labelsPath = options.LabelsFile ?? outFile + ".labels";

            var sidecar = new Sidecar
            {
                Mode = mode,
                Provenance = provenance.ToString(),
                Memory = memory,
                Start = start,
                End = end,
                Exec = exec ?? new Dictionary<int, int>(),
                Ports = ports,
                RenderExec = options.Exec && execAt != null,
            };

            //Record every name the label table holds; the sidecar is the source of truth,
            //and AddressLabels has no enumeration of its own.
            for (var address = 0; address < 0x10000; address++)
            {
                var name = labels.NameAt((ushort)address);
                if (name != null)
                    sidecar.Labels.Add(new SidecarLabel
                    {
                        Address = (ushort)address,
                        Name = name,
                        Given = labels.IsRenamed((ushort)address),
                    });
            }

            if (options.Ai)
                sidecar.Ai = AnnotateListing(memory, labels, start, end, sidecar.Ai, execAt, options, mode == "boot", options.Force);

            ListingRenderer.RenderListingFile(outFile, sidecar, labels, execAt, sidecar.Ai);
            sidecar.Save(labelsPath);

            Console.WriteLine("wrote " + Path.GetFullPath(outFile));
            Console.WriteLine("wrote " + Path.GetFullPath(labelsPath));
            return 0;
        }

        //Annotates listing lines through the AI endpoint. Consecutive candidate lines are
        //batched (at most options.AiBatch lines and about 700 characters each); a line
        //that is not a candidate ends the current batch. Returns the merged annotation
        //dictionary, existing entries preserved.
        public static Dictionary<int, string> AnnotateListing(
            byte[] memory, AddressLabels labels, ushort start, ushort end,
            Dictionary<int, string> existingAi, Func<int, int> execAt,
            CliOptions options, bool boot, bool force)
        {
            var ai = new Dictionary<int, string>(existingAi ?? new Dictionary<int, string>());

            string warning;
            AiAnnotator annotator;
            if (!AiAnnotator.TryCreate(out annotator, out warning))
            {
                Console.Error.WriteLine("VzDisasm: --ai requested but not available: " + warning);
                return ai;
            }

            var disassembler = new Z80Disassembler(new ByteArrayMemoryAccessor(memory));
            disassembler.UseLabels(labels);
            var lines = disassembler.Disassemble(start, end, int.MaxValue);
            foreach (var line in lines)
                disassembler.NameTarget(line);

            var batchAddresses = new List<int>();
            var batchRows = new List<string>();
            var batchChars = 0;

            foreach (var line in lines)
            {
                var address = line.Address;
                var candidate = force
                    || (!ai.ContainsKey(address) && (boot ? execAt == null || execAt(address) >= options.AiMinExec : true));

                if (!candidate)
                {
                    FlushBatch(annotator, ai, batchAddresses, batchRows, batchChars, force);
                    batchAddresses.Clear();
                    batchRows.Clear();
                    batchChars = 0;
                    continue;
                }

                var row = string.Format("{0:X4}   {1}", address,
                    ListingRenderer.LabelAddressOperands(memory, labels, line, disassembler.Text(line)));
                batchAddresses.Add(address);
                batchRows.Add(row);
                batchChars += row.Length + 1;

                if (batchRows.Count >= options.AiBatch || batchChars > 700)
                {
                    FlushBatch(annotator, ai, batchAddresses, batchRows, batchChars, force);
                    batchAddresses.Clear();
                    batchRows.Clear();
                    batchChars = 0;
                }
            }

            FlushBatch(annotator, ai, batchAddresses, batchRows, batchChars, force);
            return ai;
        }

        private static void FlushBatch(AiAnnotator annotator, Dictionary<int, string> ai,
            List<int> addresses, List<string> rows, int chars, bool force)
        {
            if (rows.Count == 0)
                return;

            var comments = annotator.Annotate(rows);
            if (comments == null)
                return; //the annotator already warned; this batch stays unannotated

            for (var i = 0; i < rows.Count; i++)
            {
                var comment = comments[i];
                if (string.IsNullOrEmpty(comment))
                    continue;
                if (force || !ai.ContainsKey(addresses[i]))
                    ai[addresses[i]] = comment;
            }
        }
    }

    // regen: rebuild the listing from a sidecar alone. With --renames, the commands are
    // applied and saved back into the sidecar first, so the rename survives this and every
    // later run.
    public static class RegenCommand
    {
        public static int Run(string[] args)
        {
            var options = CliOptions.Parse(args);
            if (options.LabelsFile == null)
                throw new UsageException("regen needs --labels");
            if (!File.Exists(options.LabelsFile))
                throw new UsageException("sidecar file not found: " + options.LabelsFile);

            var sidecar = Sidecar.Load(options.LabelsFile);

            if (options.RenamesFile != null)
            {
                var renames = RenameFile.Load(options.RenamesFile);
                foreach (var rename in renames)
                {
                    if (rename.Clear)
                        sidecar.Labels.RemoveAll(label => label.Address == rename.Address);
                    else
                    {
                        var existing = sidecar.Labels.Find(label => label.Address == rename.Address);
                        if (existing != null)
                        {
                            existing.Name = rename.Name;
                            existing.Given = true;
                        }
                        else
                            sidecar.Labels.Add(new SidecarLabel
                            {
                                Address = rename.Address,
                                Name = rename.Name,
                                Given = true,
                            });
                    }
                }
                sidecar.Save(options.LabelsFile);
                Console.WriteLine("wrote " + Path.GetFullPath(options.LabelsFile));
            }

            var labels = new AddressLabels();
            sidecar.ApplyTo(labels);

            //Exec counts render only when the sidecar says so; the data itself is inert.
            var execAt = sidecar.RenderExec ? ListingRenderer.MakeExecLookup(sidecar.Exec) : null;

            var outFile = options.OutFile ?? ListingRenderer.DefaultListingPath(options.LabelsFile);
            ListingRenderer.RenderListingFile(outFile, sidecar, labels, execAt, sidecar.Ai);
            Console.WriteLine("wrote " + Path.GetFullPath(outFile));
            return 0;
        }
    }

    // annotate: add AI comments to a sidecar in place, then re-render the listing. Runs
    // with no source file because the sidecar embeds the memory image.
    public static class AnnotateCommand
    {
        public static int Run(string[] args)
        {
            var options = CliOptions.Parse(args);
            if (options.LabelsFile == null)
                throw new UsageException("annotate needs --labels");
            if (!File.Exists(options.LabelsFile))
                throw new UsageException("sidecar file not found: " + options.LabelsFile);

            var sidecar = Sidecar.Load(options.LabelsFile);
            var labels = new AddressLabels();
            sidecar.ApplyTo(labels);

            var boot = sidecar.Mode == "boot";
            var execAt = ListingRenderer.MakeExecLookup(sidecar.Exec);
            if (boot && execAt == null)
                Console.Error.WriteLine("VzDisasm: sidecar has no execution counts; annotating every unannotated line.");

            var ai = DisasmCommand.AnnotateListing(sidecar.Memory, labels, sidecar.Start, sidecar.End,
                sidecar.Ai, execAt, options, boot, options.Force);

            if (ai.Count > sidecar.Ai.Count)
            {
                sidecar.Ai = ai;
                sidecar.Save(options.LabelsFile);
                Console.WriteLine("wrote " + Path.GetFullPath(options.LabelsFile));
            }

            var outFile = options.OutFile ?? ListingRenderer.DefaultListingPath(options.LabelsFile);
            ListingRenderer.RenderListingFile(outFile, sidecar, labels, execAt, sidecar.Ai);
            Console.WriteLine("wrote " + Path.GetFullPath(outFile));
            return 0;
        }
    }
}