using System;
using System.Collections.Generic;
using System.Windows.Forms;
using VzEmulator.Debug;

namespace VzEmulator
{
    //The top of the execution histogram. The runs come first because they are what a slow
    //machine-code routine looks like: the addresses of a loop sit next to each other, and
    //their total is where the time is going. The single addresses follow, so an instruction
    //that is hot on its own - a call, a memory read in a loop - is still listed.
    public partial class frmExecutionProfile : Form
    {
        //Three bytes are shown for the address because that is enough to tell the instruction
        //apart in a listing: an opcode and the start of its operand.
        const int BytesShown = 3;

        internal frmExecutionProfile(ExecutionProfiler profile, MemUtils memory, int limit = 40)
        {
            InitializeComponent();
            PopulateListView(profile, memory, limit);
        }

        private void PopulateListView(ExecutionProfiler profile, MemUtils memory, int limit)
        {
            listView1.Clear();
            listView1.Columns.Add("Times run", 90);
            listView1.Columns.Add("Share", 60);
            listView1.Columns.Add("Addresses", 130);
            listView1.Columns.Add("Bytes at the first address", 110);
            listView1.Columns.Add("Note", 170);

            var total = profile.InstructionsCounted;

            var summaryItem = new ListViewItem(new string[]
            {
                total.ToString(),
                "100%",
                $"{profile.AddressesCounted} addresses ran",
                "",
                $"Hottest single address ran {profile.HighestCount} times ({ShareOf(profile.HighestCount, total)}). " +
                $"Reset the profile to measure one routine on its own."
            });
            listView1.Items.Add(summaryItem);

            if (profile.NothingCounted)
            {
                //The machine has not run enough to have a profile, which is what the window
                //looks like when a program has not been started or the counts were just reset.
                var emptyItem = new ListViewItem(new string[]
                {
                    "Nothing has been counted yet.",
                    "",
                    "",
                    "",
                    "Start or resume the machine, then ask for the profile again."
                });
                listView1.Items.Add(emptyItem);
                return;
            }

            AddSection("Busiest runs of addresses next to each other, a machine-code routine appears here");
            foreach (var run in profile.BusiestRuns(limit))
            {
                var item = new ListViewItem(new string[]
                {
                    run.Count.ToString(),
                    ShareOf(run.Count, total),
                    RunRange(run.Start, run.End),
                    BytesAt(memory, run.Start),
                    $"{run.Addresses} addresses in a row, {run.End - run.Start + 1} bytes wide"
                });
                listView1.Items.Add(item);
            }

            AddSection("Busiest single addresses");
            foreach (var hotspot in profile.Hotspots(limit))
            {
                var runLength = profile.RunLengthThrough(hotspot.Address);
                var note = runLength > 1 ? $"part of a run of {runLength} addresses" : "nothing next to it ran";
                var item = new ListViewItem(new string[]
                {
                    hotspot.Count.ToString(),
                    ShareOf(hotspot.Count, total),
                    $"{hotspot.Address:X4}",
                    BytesAt(memory, hotspot.Address),
                    note
                });
                listView1.Items.Add(item);
            }
        }

        private void AddSection(string heading)
        {
            var item = new ListViewItem(new string[] { heading, "", "", "", "" });
            listView1.Items.Add(item);
        }

        private string ShareOf(long part, long total)
        {
            if (total == 0)
                return "0%";
            var percent = 100.0 * part / total;
            return string.Format("{0:F1}%", percent);
        }

        private string RunRange(ushort start, ushort end)
        {
            if (start == end)
                return $"{start:X4}";
            return $"{start:X4} - {end:X4}";
        }

        private string BytesAt(MemUtils memory, ushort address)
        {
            var bytes = "";
            for (var offset = 0; offset < BytesShown; offset++)
            {
                var at = address + offset;
                if (at > 0xFFFF)
                    break;
                bytes += string.Format("{0:X2} ", memory.GetByteAtAddress((ushort)at));
            }
            return bytes;
        }
    }
}
