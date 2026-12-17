using System;
using System.Collections.Generic;
using System.IO;

namespace VzDisasm
{
    public class RenameEntry
    {
        public ushort Address;
        public string Name;
        public bool Clear;
    }

    //Rename commands, one per line: an address (hex, 0x prefix optional) and a name, or
    //- to clear a given name. '#' starts a comment.
    //
    //  8A40     CLEAR_SCREEN
    //  0x78A4   BASIC_START_PTR
    //  1A2F     -        # "-" clears the given name
    public static class RenameFile
    {
        public static List<RenameEntry> Load(string path)
        {
            var entries = new List<RenameEntry>();

            foreach (var original in File.ReadAllLines(path))
            {
                var comment = original.IndexOf('#');
                var raw = comment >= 0 ? original.Substring(0, comment) : original;
                var trimmed = raw.Trim();
                if (trimmed.Length == 0)
                    continue;

                var parts = trimmed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2)
                    throw new UsageException("rename line needs an address and a name: '" + trimmed + "'");
                if (parts.Length > 2)
                    throw new UsageException("unexpected text on rename line: '" + trimmed + "'");

                var entry = new RenameEntry
                {
                    Address = CliOptions.ParseAddress(parts[0], "rename"),
                };
                if (parts[1] == "-")
                    entry.Clear = true;
                else
                {
                    entry.Name = parts[1];
                    VzDisasm.Sidecar.ValidateName(entry.Name);
                }

                entries.Add(entry);
            }

            return entries;
        }
    }
}