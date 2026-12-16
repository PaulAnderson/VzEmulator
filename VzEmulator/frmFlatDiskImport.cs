using System;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using VzEmulator.Peripherals;

namespace VzEmulator
{
    //The confirmation the import of an 81,920-byte image asks for. Such an image is sector
    //data alone - no headers - so the import has to assume which sector sits in which slot
    //of each track. The assumption is the stock interleave, but it is only an assumption:
    //this dialog checks it against the disk itself - a directory that parses from T0 S0,
    //a tracker on T0 S15, and data at the start sector of every named file - and lets the
    //user pick a different order and run the same tests again before importing.
    public class frmFlatDiskImport : Form
    {
        private readonly byte[] flatImage;
        private readonly string imageDescription;
        private readonly ComboBox orderCombo;
        private readonly CheckBox reorderCheckBox;
        private readonly TextBox results;
        private readonly Label summaryLabel;

        public frmFlatDiskImport(byte[] flatImage, string fileName)
        {
            this.flatImage = flatImage;
            imageDescription = string.Format("{0} - {1} bytes: 16 sectors of data on each of 40 tracks, no sector headers",
                string.IsNullOrEmpty(fileName) ? "flat image" : fileName, DiskImageImport.FlatImageSize);

            Text = "Import flat disk image";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterParent;

            var titleLabel = new Label
            {
                Text = "Import flat disk image",
                Font = new Font(Font.FontFamily, 12F, FontStyle.Bold),
                Location = new Point(12, 9),
                AutoSize = true
            };
            var infoLabel = new Label { Text = imageDescription, Location = new Point(14, 38), AutoSize = true };
            var howItWorks = new Label
            {
                Text = "The image holds sector data with no headers, so the sector in each slot has to be assumed. The check below runs on the disk itself - change the order and re-run it if the first assumption does not fit.",
                ForeColor = Color.DimGray,
                Location = new Point(14, 56),
                Size = new Size(632, 30)
            };

            var orderLabel = new Label { Text = "Sector order (slot k of a track holds the sector named here):", Location = new Point(14, 90), AutoSize = true };
            orderCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(14, 110),
                Size = new Size(430, 24)
            };
            orderCombo.Items.Add("Standard VZ interleave (0, 11, 6, 1, 12, 7, 2, ...)");
            orderCombo.Items.Add("Consecutive (0, 1, 2, ..., 15)");
            orderCombo.Items.Add("Reverse (15, 14, 13, ..., 0)");
            orderCombo.SelectedIndex = 0;
            orderCombo.SelectedIndexChanged += (sender, e) =>
            {
                //Re-ordering to the standard interleave only means anything when the
                //order showing is not already that one - going back to standard would
                //make the tick a no-op.
                reorderCheckBox.Enabled = orderCombo.SelectedIndex != 0;
                if (!reorderCheckBox.Enabled)
                    reorderCheckBox.Checked = false;
                RunChecks();
            };

            var rerunButton = new Button { Text = "Re-run checks", Location = new Point(454, 109), Size = new Size(110, 26) };
            rerunButton.Click += (sender, e) => RunChecks();

            reorderCheckBox = new CheckBox
            {
                Text = "Re-order sectors to standard interleave",
                Location = new Point(14, 146),
                AutoSize = true,
                Enabled = false
            };

            results = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Location = new Point(14, 170),
                Size = new Size(550, 274),
                Font = new Font("Consolas", 8.5F)
            };

            summaryLabel = new Label { Text = "", Location = new Point(14, 450), Size = new Size(550, 32) };

            var importButton = new Button { Text = "Import", Location = new Point(394, 486), Size = new Size(110, 30) };
            importButton.Click += (sender, e) => { DialogResult = DialogResult.OK; Close(); };
            var cancelButton = new Button { Text = "Cancel", Location = new Point(514, 486), Size = new Size(110, 30) };
            cancelButton.Click += (sender, e) => { DialogResult = DialogResult.Cancel; Close(); };
            AcceptButton = importButton;
            CancelButton = cancelButton;

            Controls.Add(titleLabel);
            Controls.Add(infoLabel);
            Controls.Add(howItWorks);
            Controls.Add(orderLabel);
            Controls.Add(orderCombo);
            Controls.Add(rerunButton);
            Controls.Add(reorderCheckBox);
            Controls.Add(results);
            Controls.Add(summaryLabel);
            Controls.Add(importButton);
            Controls.Add(cancelButton);

            ClientSize = new Size(638, 528);
            RunChecks();
        }

        //The slot image the Import button will hand back, built with the order showing.
        //When the re-order box is ticked the sectors are first rearranged so slot k holds
        //the sector the standard interleave names, and the image is built with that order.
        public byte[] BuildSlotImage()
        {
            var source = SelectedOrder;
            if (!reorderCheckBox.Checked)
                return DiskImageImport.FlatToSlotImage(flatImage, source);
            var standard = Disk.KnownSectorOrder(DiskImageImport.SectorsPerTrack);
            var arranged = DiskImageImport.Reinterleave(flatImage, source, standard) ?? flatImage;
            return DiskImageImport.FlatToSlotImage(arranged, standard);
        }

        private Byte[] SelectedOrder
        {
            get
            {
                if (orderCombo.SelectedIndex == 1)
                {
                    var consecutive = new Byte[DiskImageImport.SectorsPerTrack];
                    for (int slot = 0; slot < consecutive.Length; slot++)
                        consecutive[slot] = (byte)slot;
                    return consecutive;
                }
                if (orderCombo.SelectedIndex == 2)
                {
                    var reverse = new Byte[DiskImageImport.SectorsPerTrack];
                    for (int slot = 0; slot < reverse.Length; slot++)
                        reverse[slot] = (byte)(reverse.Length - 1 - slot);
                    return reverse;
                }
                return Disk.KnownSectorOrder(DiskImageImport.SectorsPerTrack);
            }
        }

        //Runs the per-disk tests under the order showing and writes what they found.
        private void RunChecks()
        {
            var check = DiskImageImport.ValidateFlatImage(flatImage, SelectedOrder);
            var report = new StringBuilder();

            report.AppendLine(string.Format("Sector order: {0}", orderCombo.Items[orderCombo.SelectedIndex]));
            if (orderCombo.SelectedIndex != 0)
                report.AppendLine("This order is not the standard VZ interleave - tick 'Re-order sectors to standard interleave' to write the disk out in standard order.");
            report.AppendLine();
            if (check.DirectorySensible)
            {
                report.AppendLine(string.Format("Directory (track 0, sectors 0-14): {0} file record(s) found", check.Files.Count));
                report.AppendLine(string.Format("  Directory sectors (logical): {0}{1}",
                    string.Join(", ", check.DirectorySectors),
                    check.DirectoryContiguous ? "" : " - blank sectors in between"));
                foreach (var file in check.Files)
                {
                    report.AppendLine(string.Format("  {0} {1,-8} starts T{2} S{3}, loads {4:X4}-{5:X4}",
                        file.RecordType, file.Name, file.StartTrack, file.StartSector,
                        file.LoadAddress, file.EndAddress));
                    if (file.Problem != null)
                        report.AppendLine(string.Format("      {0}", file.Problem));
                    else
                        report.AppendLine(string.Format("      start sector holds data ({0} bytes)", file.StartSectorNonZeroBytes));
                }
            }
            else
            {
                report.AppendLine("Directory (track 0, sectors 0-14): no file records found");
            }
            report.AppendLine();
            if (!check.TrackerPresent)
                report.AppendLine("Tracker (track 0, sector 15): MISSING - the sector is empty");
            else if (!check.TrackerPlausible)
                report.AppendLine(string.Format("Tracker (track 0, sector 15): present ({0} bytes of data) but not bitmap-like - a tracker is at least half 0x00 or 0xFF bytes", check.TrackerNonZeroBytes));
            else
                report.AppendLine(string.Format("Tracker (track 0, sector 15): present ({0} bytes of data)", check.TrackerNonZeroBytes));

            results.Text = report.ToString();
            summaryLabel.Text = check.Summary;
            summaryLabel.ForeColor = check.OrderLooksRight ? Color.DarkGreen : Color.Firebrick;
        }
    }
}