using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using VzEmulator.Debug;

namespace VzDisasm
{
    // Draws listing text from a memory image and a label table, in the same columns the
    // GUI memory view uses, plus NAME: lines and a '; exec=' / '; ai:' comment column.
    // Rendering is a pure function of (memory, labels), so regenerating from a sidecar
    // reproduces the listing byte-for-byte.
    public static class ListingRenderer
    {
        public const string RegionMap =
            "# memory: 0000-5FFF ROM (VZ300 / VZDOS), 6800-6FFF memory latches, 7000-77FF video RAM\r\n" +
            "# io: 000E printer, 0010-001F disk drive, 0020-002F AU/keyboard latches, 00D0-00DF DE latches";

        public static void Render(TextWriter writer, byte[] memory, AddressLabels labels,
            ushort start, ushort end, IEnumerable<string> headerComments,
            Func<int, int> execAt, Dictionary<int, string> ai)
        {
            var disassembler = new Z80Disassembler(new ByteArrayMemoryAccessor(memory));
            disassembler.UseLabels(labels);
            var lines = disassembler.Disassemble(start, end, int.MaxValue);

            if (headerComments != null)
            {
                foreach (var comment in headerComments)
                    writer.WriteLine(comment);
            }

            //Two passes: every jump and call target gets its name before any row is drawn,
            //so a target that is first referenced by a later line still gets its NAME: line.
            foreach (var line in lines)
                disassembler.NameTarget(line);

            //A NAME: line can only sit in front of an address that starts a decoded row;
            //an address reached by jumping into the middle of an instruction shows its
            //name in the operand text instead.
            var previousEnd = (int)start;
            foreach (var line in lines)
            {
                if (line.Address != previousEnd)
                    break;

                var name = labels.NameAt((ushort)line.Address);
                if (name != null)
                    writer.WriteLine(name + ":");

                var text = disassembler.Text(line);
                text = LabelAddressOperands(memory, labels, line, text);

                writer.WriteLine(string.Format("{0:X4}   {1,-12}{2}", line.Address, line.Bytes, text)
                    + BuildComment(line.Address, execAt, ai));

                previousEnd = line.Address + line.Length;
            }

            if (disassembler.StoppedEarly)
                writer.WriteLine(string.Format("# listing stopped early at {0:X4}", disassembler.TruncatedAt));
        }

        public static void RenderListingFile(string path, Sidecar sidecar, AddressLabels labels,
            Func<int, int> execAt, Dictionary<int, string> ai)
        {
            using (var writer = new StreamWriter(path, false, new UTF8Encoding(false)))
            {
                Render(writer, sidecar.Memory, labels, sidecar.Start, sidecar.End,
                    BuildHeaderComments(sidecar), execAt, ai);
            }
        }

        public static List<string> BuildHeaderComments(Sidecar sidecar)
        {
            var comments = new List<string> { "# vzdisasm listing", RegionMap };

            if (!string.IsNullOrEmpty(sidecar.Mode))
                comments.Add("# mode=" + sidecar.Mode);
            if (!string.IsNullOrEmpty(sidecar.Provenance))
                comments.Add("# provenance=" + sidecar.Provenance);

            //Sorted by address so the same set of ports renders the same way whatever
            //order the boot happened to touch them in.
            foreach (var port in sidecar.Ports.OrderBy(p => p.Address))
                comments.Add(string.Format("# io {0:X4}  {1}  hits={2}", port.Address, port.Name, port.Hits));

            return comments;
        }

        //The shared disassembler names only flow-of-control targets: the address in an
        //LD A,(nn) style operand is a data operand, so it stays raw hex there. A listing
        //reads those addresses as addresses, though, so where the label table has a name
        //it is substituted into the operand — the name, not the address with a comment,
        //because that is how the JP and CALL rows already read, and the hex bytes column
        //to the left always keeps the raw address.
        //
        //The substitution is opcode-driven rather than a search for 0X text, because not
        //every 16-bit operand names a location: the port in IN A,(n) is a port (and 0x10
        //happens to be RST10, which would mislabel it), and LD BC,nn loads a constant.
        //Every instruction listed here carries its word at address+length-2.
        public static string LabelAddressOperands(byte[] memory, AddressLabels labels,
            DecodedInstruction line, string text)
        {
            if (line.IsData)
                return text;

            var first = memory[line.Address];
            var second = line.Length > 1 ? memory[line.Address + 1] : 0;
            bool carriesAddress;

            if (first == 0xDD || first == 0xFD)
            {
                //Behind an index prefix only these four keep a word, and the word still
                //sits at the end of the instruction.
                carriesAddress = second == 0x22 || second == 0x2A || second == 0x32 || second == 0x3A;
            }
            else if (first == 0xED)
            {
                carriesAddress = second == 0x43 || second == 0x4B || second == 0x53 || second == 0x5B;
            }
            else
            {
                carriesAddress = first == 0x0A || first == 0x1A || first == 0x22
                    || first == 0x2A || first == 0x32 || first == 0x3A;
            }

            if (!carriesAddress)
                return text;

            var operand = line.Address + line.Length - 2;
            var address = (ushort)(memory[operand] | (memory[operand + 1] << 8));
            var name = labels.NameAt(address);
            if (name == null || name == "")
                return text;

            return text.Replace("0X" + address.ToString("X4"), name);
        }

        //The default listing path drops a ".labels" suffix for ".lst" when there is one.
        public static string DefaultListingPath(string sidecarPath)
        {
            return Path.ChangeExtension(sidecarPath, ".lst");
        }

        //An exec lookup that reports zero, or null when there is nothing to report, so
        //the renderer never prints an empty comment column.
        public static Func<int, int> MakeExecLookup(Dictionary<int, int> exec)
        {
            if (exec == null || exec.Count == 0)
                return null;
            return address =>
            {
                int count;
                return exec.TryGetValue(address, out count) ? count : 0;
            };
        }

        private static string BuildComment(int address, Func<int, int> execAt, Dictionary<int, string> ai)
        {
            var parts = new List<string>();

            if (execAt != null)
            {
                var count = execAt(address);
                if (count > 0)
                    parts.Add("exec=" + count);
            }

            string annotation;
            if (ai != null && ai.TryGetValue(address, out annotation) && annotation.Length > 0)
                parts.Add("ai: " + annotation);

            if (parts.Count == 0)
                return string.Empty;
            return "   ; " + string.Join("; ", parts.ToArray());
        }
    }
}