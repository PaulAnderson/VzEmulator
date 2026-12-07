using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using VzEmulator.Debug;

namespace VzDisasm
{
    public class SidecarLabel
    {
        public ushort Address;
        public string Name;
        public bool Given;
    }

    public class SidecarPort
    {
        public int Address;
        public string Name;
        public int Hits;
    }

    //The sidecar is the source of truth for a listing: the embedded memory image, every
    //label (given or generated), the ports the boot touched, execution counts and AI
    //comments all live here, so 'regen' and 'annotate' need nothing but this file.
    //Lines starting with '#' are comments; everything else is one directive per line.
    public class Sidecar
    {
        public const string Magic = "# vzdisasm sidecar v1";

        private static readonly Regex NamePattern = new Regex(@"^[A-Za-z_.][A-Za-z0-9_.]*$");

        public List<SidecarLabel> Labels = new List<SidecarLabel>();
        public List<SidecarPort> Ports = new List<SidecarPort>();
        public Dictionary<int, int> Exec = new Dictionary<int, int>();
        public Dictionary<int, string> Ai = new Dictionary<int, string>();
        public byte[] Memory;
        public string Mode = "offline";
        public string Provenance = "";
        public ushort Start;
        public ushort End = 0xFFFF;

        //Set only by the '# render=exec' comment: exec lines are data, and this comment
        //is the only thing that makes the listing show them.
        public bool RenderExec;

        public static void ValidateName(string name)
        {
            if (name == null || !NamePattern.IsMatch(name))
                throw new UsageException("invalid label name '" + name + "' (letters, digits, _ and ., starting with a letter or _)");
        }

        public static Sidecar Load(string path)
        {
            var sidecar = new Sidecar();
            var lines = File.ReadAllLines(path);

            var index = 0;
            while (index < lines.Length && lines[index].Trim().Length == 0)
                index++;
            if (index >= lines.Length || lines[index].Trim() != Magic)
                throw new InvalidDataException("not a vzdisasm sidecar (first line is not '" + Magic + "'): " + path);
            index++;

            for (; index < lines.Length; index++)
            {
                var trimmed = lines[index].Trim();
                if (trimmed.Length == 0)
                    continue;

                if (trimmed.StartsWith("#"))
                {
                    ParseHeaderComment(sidecar, trimmed);
                    continue;
                }

                var tokens = trimmed.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                switch (tokens[0])
                {
                    case "data":
                        if (tokens.Length < 3 || tokens[1] != "10000")
                            throw new InvalidDataException("malformed 'data' line in " + path);
                        sidecar.Memory = Convert.FromBase64String(tokens[2]);
                        if (sidecar.Memory.Length != 0x10000)
                            throw new InvalidDataException("memory image is not 64K in " + path);
                        break;

                    case "label":
                        RequireTokens(tokens, 4);
                        var address = ParseHexAddress(tokens[1], path);
                        ValidateName(tokens[2]);
                        if (tokens[3] != "given" && tokens[3] != "generated")
                            throw new InvalidDataException("label kind must be 'given' or 'generated' in " + path);
                        sidecar.Labels.Add(new SidecarLabel
                        {
                            Address = address,
                            Name = tokens[2],
                            Given = tokens[3] == "given",
                        });
                        break;

                    case "port":
                        RequireTokens(tokens, 4);
                        sidecar.Ports.Add(new SidecarPort
                        {
                            Address = ParseHexAddress(tokens[1], path),
                            Name = tokens[2],
                            Hits = ParseCount(tokens[3], path),
                        });
                        break;

                    case "exec":
                        RequireTokens(tokens, 3);
                        sidecar.Exec[ParseHexAddress(tokens[1], path)] = ParseCount(tokens[2], path);
                        break;

                    case "ai":
                        RequireTokens(tokens, 2);
                        var space = trimmed.IndexOf(' ', trimmed.IndexOf(' ') + 1);
                        sidecar.Ai[ParseHexAddress(tokens[1], path)] =
                            space < 0 ? "" : trimmed.Substring(space + 1).Trim();
                        break;

                    default:
                        throw new InvalidDataException("unrecognised directive '" + tokens[0] + "' in " + path);
                }
            }

            if (sidecar.Memory == null)
                throw new InvalidDataException("sidecar has no memory image: " + path);

            return sidecar;
        }

        public void Save(string path)
        {
            if (Memory == null)
                throw new InvalidDataException("sidecar has no memory image to save");

            using (var writer = new StreamWriter(path, false, new UTF8Encoding(false)))
            {
                writer.WriteLine(Magic);
                writer.WriteLine("# mode=" + Mode);
                writer.WriteLine("# provenance=" + Provenance);
                writer.WriteLine(string.Format("# range={0:X4}-{1:X4}", Start, End));
                if (RenderExec)
                    writer.WriteLine("# render=exec");
                writer.WriteLine("data 10000 " + Convert.ToBase64String(Memory));

                foreach (var label in Labels.OrderBy(l => l.Address))
                    writer.WriteLine("label {0:X4} {1} {2}", label.Address, label.Name, label.Given ? "given" : "generated");

                foreach (var port in Ports.OrderBy(p => p.Address))
                    writer.WriteLine("port {0:X4} {1} {2}", port.Address, port.Name, port.Hits);

                foreach (var pair in Exec.OrderBy(p => p.Key))
                    writer.WriteLine("exec {0:X4} {1}", pair.Key, pair.Value);

                foreach (var pair in Ai.OrderBy(p => p.Key))
                    writer.WriteLine("ai {0:X4} {1}", pair.Key, pair.Value);
            }
        }

        //Rebuilds the label table this sidecar describes. Given names are set first so a
        //generated name can never take their place.
        public void ApplyTo(AddressLabels labels)
        {
            foreach (var label in Labels)
            {
                if (label.Given)
                    labels.SetName(label.Address, label.Name);
            }
            foreach (var label in Labels)
            {
                if (!label.Given)
                    labels.AssignGenerated(label.Address, label.Name);
            }
        }

        private static void ParseHeaderComment(Sidecar sidecar, string comment)
        {
            if (comment.StartsWith("# mode="))
                sidecar.Mode = comment.Substring(7).Trim();
            else if (comment.StartsWith("# provenance="))
                sidecar.Provenance = comment.Substring(13).Trim();
            else if (comment.StartsWith("# range="))
            {
                var range = comment.Substring(8).Trim();
                var dash = range.IndexOf('-');
                if (dash > 0)
                {
                    sidecar.Start = ParseHexAddress(range.Substring(0, dash), "range");
                    sidecar.End = ParseHexAddress(range.Substring(dash + 1), "range");
                }
            }
            else if (comment.Trim() == "# render=exec")
                sidecar.RenderExec = true;
            //Any other comment (the region map, port hits from an older listing) is ignored.
        }

        private static void RequireTokens(string[] tokens, int count)
        {
            if (tokens.Length < count)
                throw new InvalidDataException("directive needs " + count + " fields: '" + tokens[0] + "'");
        }

        private static ushort ParseHexAddress(string hex, string path)
        {
            int value;
            if (hex.Length != 4 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value))
                throw new InvalidDataException("bad hex address '" + hex + "' in " + path);
            return (ushort)value;
        }

        private static int ParseCount(string text, string path)
        {
            int value;
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                throw new InvalidDataException("bad number '" + text + "' in " + path);
            return value;
        }
    }
}