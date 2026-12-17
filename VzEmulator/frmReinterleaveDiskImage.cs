using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using VzEmulator.Peripherals;

namespace VzEmulator
{
    //The standalone re-interleave of an existing disk image: a disk whose sectors sit in
    //logical order - or in any order the user chooses - rearranged so slot k of every
    //track holds the sector the target order names. A flat 81,920-byte image is assumed
    //to hold its sectors in logical order; a stock 99,200-byte .dsk file carries its
    //order in the sector headers and is read from it. The output keeps the input's
    //shape - flat stays flat, .dsk stays .dsk - so a re-interleaved flat image then
    //imports through the flat import dialog under the standard order.
    public class frmReinterleaveDiskImage : Form
    {
        private readonly TextBox inputFileBox;
        private readonly Label formatLabel;
        private readonly ComboBox orderCombo;
        private readonly TextBox customOrderBox;
        private readonly Label customErrorLabel;
        private readonly TextBox outputFileBox;
        private readonly Button reinterleaveButton;
        private readonly Label statusLabel;

        private byte[] imageData;           // the loaded input file, or null when none
        private bool inputIsSlotImage;      // a stock 99,200-byte .dsk, as opposed to flat

        public frmReinterleaveDiskImage()
        {
            Text = "Re-interleave disk image";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterParent;

            var titleLabel = new Label
            {
                Text = "Re-interleave disk image",
                Font = new Font(Font.FontFamily, 12F, FontStyle.Bold),
                Location = new Point(12, 9),
                AutoSize = true
            };
            var howItWorks = new Label
            {
                Text = "Rearranges the sectors of an existing disk image so slot k of every track holds the sector the target order names. The output keeps the input's shape: a flat image stays flat and then imports through the flat import dialog under the standard order.",
                ForeColor = Color.DimGray,
                Location = new Point(14, 38),
                Size = new Size(612, 46)
            };

            var inputLabel = new Label { Text = "Disk image:", Location = new Point(14, 100), AutoSize = true };
            inputFileBox = new TextBox { Location = new Point(110, 97), Size = new Size(410, 24), ReadOnly = true };
            var inputBrowseButton = new Button { Text = "Browse...", Location = new Point(530, 96), Size = new Size(94, 26) };
            inputBrowseButton.Click += (sender, e) => BrowseInput();

            formatLabel = new Label { Text = "", ForeColor = Color.DimGray, Location = new Point(110, 126), AutoSize = true };

            var targetLabel = new Label { Text = "Target sector order:", Location = new Point(14, 160), AutoSize = true };
            orderCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(150, 157),
                Size = new Size(250, 24)
            };
            orderCombo.Items.Add("Standard VZ interleave (0, 11, 6, 1, 12, 7, 2, ...)");
            orderCombo.Items.Add("Consecutive (0, 1, 2, ..., 15)");
            orderCombo.Items.Add("Custom...");
            orderCombo.SelectedIndex = 0;
            orderCombo.SelectedIndexChanged += (sender, e) =>
            {
                customOrderBox.Enabled = orderCombo.SelectedIndex == 2;
                UpdateState();
            };

            customOrderBox = new TextBox
            {
                Location = new Point(410, 157),
                Size = new Size(128, 24),
                Enabled = false
            };
            customOrderBox.TextChanged += (sender, e) => UpdateState();
            customErrorLabel = new Label
            {
                Text = "Enter sixteen numbers, 0 to 15, each used once.",
                ForeColor = Color.Firebrick,
                Location = new Point(150, 186),
                AutoSize = true,
                Visible = false
            };

            var outputLabel = new Label { Text = "Output file:", Location = new Point(14, 215), AutoSize = true };
            outputFileBox = new TextBox { Location = new Point(110, 212), Size = new Size(410, 24) };
            outputFileBox.TextChanged += (sender, e) => UpdateState();
            var outputBrowseButton = new Button { Text = "Save as...", Location = new Point(530, 211), Size = new Size(94, 26) };
            outputBrowseButton.Click += (sender, e) => BrowseOutput();

            reinterleaveButton = new Button { Text = "Re-interleave", Location = new Point(110, 248), Size = new Size(130, 30), Enabled = false };
            reinterleaveButton.Click += (sender, e) => RunReinterleave();
            statusLabel = new Label { Text = "", Location = new Point(254, 248), Size = new Size(370, 44) };

            Controls.Add(titleLabel);
            Controls.Add(howItWorks);
            Controls.Add(inputLabel);
            Controls.Add(inputFileBox);
            Controls.Add(inputBrowseButton);
            Controls.Add(formatLabel);
            Controls.Add(targetLabel);
            Controls.Add(orderCombo);
            Controls.Add(customOrderBox);
            Controls.Add(customErrorLabel);
            Controls.Add(outputLabel);
            Controls.Add(outputFileBox);
            Controls.Add(outputBrowseButton);
            Controls.Add(reinterleaveButton);
            Controls.Add(statusLabel);

            ClientSize = new Size(638, 316);
            UpdateState();
        }

        //The slot order that names sectors consecutively - the assumption made about a
        //flat image, whose slots hold the sectors in logical order.
        private static Byte[] ConsecutiveOrder
        {
            get
            {
                var consecutive = new Byte[DiskImageImport.SectorsPerTrack];
                for (int slot = 0; slot < consecutive.Length; slot++)
                    consecutive[slot] = (byte)slot;
                return consecutive;
            }
        }

        //The order to re-interleave to, or null when the custom entry is not valid.
        private Byte[] TargetOrder
        {
            get
            {
                if (orderCombo.SelectedIndex == 1)
                    return ConsecutiveOrder;
                if (orderCombo.SelectedIndex == 2)
                {
                    Byte[] custom;
                    return TryParseCustomOrder(out custom) ? custom : null;
                }
                return Disk.KnownSectorOrder(DiskImageImport.SectorsPerTrack);
            }
        }

        private void BrowseInput()
        {
            using (var dialog = new OpenFileDialog
            {
                AddExtension = true,
                Filter = "Disk images (*.dsk)|*.dsk|All files (*.*)|*.*"
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;
                LoadImage(dialog.FileName);
            }
        }

        private void LoadImage(string fileName)
        {
            imageData = null;
            inputIsSlotImage = false;
            customErrorLabel.Visible = false;
            try
            {
                imageData = File.ReadAllBytes(fileName);
            }
            catch (Exception ex)
            {
                statusLabel.ForeColor = Color.Firebrick;
                statusLabel.Text = string.Format("Could not read {0}: {1}", fileName, ex.Message);
                UpdateState();
                return;
            }

            inputFileBox.Text = fileName;
            inputIsSlotImage = imageData.Length == DiskImageImport.SlotImageSize;
            if (!inputIsSlotImage && imageData.Length != DiskImageImport.FlatImageSize)
            {
                formatLabel.Text = string.Format("Unrecognised image size ({0} bytes) - this tool handles flat {1}-byte and stock {2}-byte disk images.",
                    imageData.Length, DiskImageImport.FlatImageSize, DiskImageImport.SlotImageSize);
                statusLabel.Text = "";
                imageData = null;
                UpdateState();
                return;
            }

            if (inputIsSlotImage)
            {
                formatLabel.Text = "Stock 99,200-byte disk image - the sector order is read from the sector headers.";
                statusLabel.Text = "";
            }
            else
            {
                formatLabel.Text = "Flat 81,920-byte image - sectors assumed to be in logical order (slot k = sector k).";
                //A flat image with no directory under the logical-order assumption is
                //worth saying, but the user may still know better, so this only warns.
                var check = DiskImageImport.ValidateFlatImage(imageData, ConsecutiveOrder);
                statusLabel.ForeColor = Color.DimGray;
                statusLabel.Text = check.DirectorySensible
                    ? ""
                    : "Note: no file directory was found under the logical-order assumption - check this is a disk image.";
            }

            if (string.IsNullOrEmpty(outputFileBox.Text))
                outputFileBox.Text = SuggestedOutputName(fileName);
            UpdateState();
        }

        private void BrowseOutput()
        {
            using (var dialog = new SaveFileDialog
            {
                AddExtension = true,
                FileName = Path.GetFileName(outputFileBox.Text),
                InitialDirectory = Path.GetDirectoryName(inputFileBox.Text),
                Filter = "Disk images (*.dsk)|*.dsk"
            })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    outputFileBox.Text = dialog.FileName;
            }
        }

        private static string SuggestedOutputName(string fileName)
        {
            return string.Format("{0}.reord{1}",
                Path.GetFileNameWithoutExtension(fileName), Path.GetExtension(fileName));
        }

        //Reads the custom-order box as sixteen sector numbers; false when it is not a
        //permutation of 0 to 15.
        private bool TryParseCustomOrder(out Byte[] order)
        {
            order = null;
            var numbers = customOrderBox.Text.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (numbers.Length != DiskImageImport.SectorsPerTrack)
                return false;
            var parsed = new Byte[numbers.Length];
            for (int i = 0; i < numbers.Length; i++)
            {
                int value;
                if (!int.TryParse(numbers[i], out value) || value < 0 || value >= DiskImageImport.SectorsPerTrack)
                    return false;
                parsed[i] = (byte)value;
            }
            if (!DiskImageImport.IsSectorOrderPermutation(parsed))
                return false;
            order = parsed;
            return true;
        }

        private void UpdateState()
        {
            var target = TargetOrder;
            var customInvalid = orderCombo.SelectedIndex == 2 && target == null;
            customErrorLabel.Visible = customInvalid;
            reinterleaveButton.Enabled = imageData != null && target != null && !string.IsNullOrEmpty(outputFileBox.Text);
        }

        private void RunReinterleave()
        {
            var target = TargetOrder;
            if (imageData == null || target == null)
                return;

            var arranged = inputIsSlotImage
                ? DiskImageImport.ReinterleaveSlotImage(imageData, target)
                : DiskImageImport.Reinterleave(imageData, ConsecutiveOrder, target);
            if (arranged == null)
            {
                statusLabel.ForeColor = Color.Firebrick;
                statusLabel.Text = inputIsSlotImage
                    ? "The file is not a disk image this tool can map - every track must hold sixteen records with intact framing and IDAM checksums, holding the full set of sector numbers."
                    : "The sectors could not be rearranged.";
                return;
            }

            try
            {
                File.WriteAllBytes(outputFileBox.Text, arranged);
            }
            catch (Exception ex)
            {
                statusLabel.ForeColor = Color.Firebrick;
                statusLabel.Text = string.Format("Could not write {0}: {1}", outputFileBox.Text, ex.Message);
                return;
            }
            statusLabel.ForeColor = Color.DarkGreen;
            statusLabel.Text = string.Format("Re-interleaved {0} tracks - wrote {1}", DiskImageImport.Tracks, outputFileBox.Text);
        }
    }
}