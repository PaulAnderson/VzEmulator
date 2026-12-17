using System;
using System.Collections.Generic;
using System.Windows.Forms;
using VzEmulator.Peripherals;

namespace VzEmulator
{
    public partial class frmDiskLayout : Form
    {
        //Which sectors a disk holds, and where, against the layout a .dsk expects: 40 tracks
        //of sector numbers 0 to 15. A missing sector has no bytes to highlight, so the byte
        //view cannot carry this - it belongs in a table.

        public frmDiskLayout(DiskConversionReport report, string title = null)
        {
            InitializeComponent();

            if (!string.IsNullOrEmpty(title))
            {
                this.Text = title;
            }

            PopulateListView(report);
        }

        private void PopulateListView(DiskConversionReport report)
        {
            listView1.Clear();
            listView1.Columns.Add("Track", 50);
            listView1.Columns.Add("Sector", 50);
            listView1.Columns.Add("Status", 130);
            listView1.Columns.Add("At offset", 80);

            var summaryItem = new ListViewItem(new string[] { "", "", report.Summary, "" });
            listView1.Items.Add(summaryItem);

            foreach (var placement in report.Placements)
            {
                var offsetText = placement.foundOffset < 0 ? "" : $"0x{placement.foundOffset:X5}";
                var item = new ListViewItem(new string[]
                {
                    $"{placement.trackNo}",
                    $"{placement.sectorNo}",
                    placement.status,
                    offsetText
                });
                listView1.Items.Add(item);
            }

            foreach (var stray in report.Unexpected)
            {
                var item = new ListViewItem(new string[]
                {
                    $"{stray.foundBand}",
                    $"{stray.sectorNo}",
                    stray.status,
                    $"0x{stray.foundOffset:X5}"
                });
                listView1.Items.Add(item);
            }

            foreach (var position in report.HalfStepPositions)
            {
                //A half-step position is data a disk image has nowhere to put, so it is shown
                //as its own row rather than as a byte range.
                var item = new ListViewItem(new string[]
                {
                    $"{position / 2}",
                    "half step",
                    $"position {position}, cannot be held",
                    ""
                });
                listView1.Items.Add(item);
            }
        }
    }
}
