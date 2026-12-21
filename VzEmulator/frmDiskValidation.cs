using System;
using System.Linq;
using System.Windows.Forms;
using VzEmulator.Peripherals;

namespace VzEmulator
{
    //What the user decided after seeing the validator's findings: cancel the mount,
    //mount the file as it is, or mount a copy rebuilt in recovery mode from the
    //sectors that still verify. The Recover choice exists only when a rebuild has
    //something to carry, so it is carried beside DialogResult rather than in it.
    public enum DiskMountChoice
    {
        Cancel,
        Mount,
        Recover,
    }

    public partial class frmDiskValidation : Form
    {
        //What the disk image validator found, and what to do about it. The list is
        //sorted worst first; the summary row and the buttons say the rest.

        public DiskMountChoice Choice = DiskMountChoice.Cancel;

        //The mount gate's "mountChoices" false is the on-demand review: the list of
        //findings is the whole point, and the buttons that decide a mount have no
        //place in it, so the dialog closes with the window.
        public frmDiskValidation(DiskValidationReport report, string fileName = null, bool mountChoices = true)
        {
            InitializeComponent();

            if (!string.IsNullOrEmpty(fileName))
                this.Text = "Disk Validation - " + fileName;

            lblSummary.Text = report.Summary;
            PopulateListView(report);

            btnRepair.Visible = mountChoices && report.RepairAvailable;
            btnMountAnyhow.Visible = mountChoices;
            btnCancel.Visible = mountChoices;
            if (!mountChoices)
                this.AcceptButton = null;
        }

        private void PopulateListView(DiskValidationReport report)
        {
            listView1.Clear();
            listView1.Columns.Add("Severity", 80);
            listView1.Columns.Add("Track", 50);
            listView1.Columns.Add("Sector", 50);
            listView1.Columns.Add("Offset", 80);
            listView1.Columns.Add("Finding", 560);

            //Worst first; within a severity, by where in the image the finding sits.
            foreach (var finding in report.Findings
                .OrderByDescending(f => f.Severity)
                .ThenBy(f => f.TrackNo)
                .ThenBy(f => f.SectorNo)
                .ThenBy(f => f.Offset))
            {
                var item = new ListViewItem(new string[]
                {
                    SeverityText(finding.Severity),
                    finding.TrackNo < 0 ? "-" : $"{finding.TrackNo}",
                    finding.SectorNo < 0 ? "-" : $"{finding.SectorNo}",
                    finding.Offset > 0 ? $"0x{finding.Offset:X5}" : "",
                    finding.Detail
                });
                listView1.Items.Add(item);
            }
        }

        static string SeverityText(DiskFindingSeverity severity)
        {
            switch (severity)
            {
                case DiskFindingSeverity.Error: return "Error";
                case DiskFindingSeverity.Warning: return "Warning";
                default: return "Note";
            }
        }

        private void btnMountAnyhow_Click(object sender, EventArgs e)
        {
            Choice = DiskMountChoice.Mount;
            this.Close();
        }

        private void btnRepair_Click(object sender, EventArgs e)
        {
            Choice = DiskMountChoice.Recover;
            this.Close();
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            Choice = DiskMountChoice.Cancel;
            this.Close();
        }
    }
}