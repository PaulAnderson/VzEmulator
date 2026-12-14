using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace VzEmulator
{
    //What is plugged into each ROM socket, and where the sockets sit in the 64K map. Each
    //row picks a file for one socket - the main ROM at 0x0000, the optional DOS ROM at
    //0x4000, the optional extra ROM at 0x6000 - and Apply & Reset hands the combination to
    //the machine and restarts it. The map is redrawn from the sockets after every change,
    //so it shows the image the machine is about to run with, including the overwrite a DOS
    //ROM makes into a combined 24K main ROM.
    public class frmRomSlots : Form
    {
        private MachinePresenter presenter;

        private readonly CheckBox loadDosCheckBox;
        private readonly Label[] slotFileLabels;
        private readonly Label warningLabel;
        private readonly Label errorLabel;
        private readonly MemoryMapPanel memoryMap;
        private readonly Button browseMainButton;
        private readonly Button browseDosButton;
        private readonly Button browseExtraButton;
        private readonly Button clearMainButton;
        private readonly Button clearDosButton;
        private readonly Button clearExtraButton;

        public MachinePresenter Presenter
        {
            get { return presenter; }
            set { presenter = value; RefreshSlots(); }
        }

        //The Development menu's Dos Rom checkbox is the same switch as the Load DOS ROM
        //checkbox here; keeping both in step means they never disagree.
        public ToolStripMenuItem DosRomMenuItem { get; set; }

        public Action<string> StatusCallback { get; set; }

        public frmRomSlots()
        {
            Text = "ROM Sockets";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterParent;

            var titleLabel = new Label { Text = "ROM Sockets", Font = new Font(Font.FontFamily, 12F, FontStyle.Bold), Location = new Point(12, 9), AutoSize = true };

            var mainTitle = new Label { Text = "Main ROM - 0000-3FFF (16K socket, also takes a combined 24K ROM)", Location = new Point(14, 36), AutoSize = true };
            slotFileLabels = new Label[3];
            slotFileLabels[0] = new Label { Text = "(nothing loaded)", Location = new Point(14, 55), AutoSize = true };
            browseMainButton = MakeButton("Browse...", 430, 52, 90);
            clearMainButton = MakeButton("Clear", 530, 52, 75);
            browseMainButton.Click += BrowseButton_Click;
            clearMainButton.Click += ClearButton_Click;

            var dosTitle = new Label { Text = "DOS ROM (optional) - 4000-5FFF", Location = new Point(14, 98), AutoSize = true };
            slotFileLabels[1] = new Label { Text = "(nothing loaded)", Location = new Point(14, 117), AutoSize = true };
            browseDosButton = MakeButton("Browse...", 430, 114, 90);
            clearDosButton = MakeButton("Clear", 530, 114, 75);
            browseDosButton.Click += BrowseButton_Click;
            clearDosButton.Click += ClearButton_Click;

            loadDosCheckBox = new CheckBox { Text = "Load the DOS ROM (unchecking clears 0x4000-0x5FFF)", Location = new Point(14, 143), AutoSize = true };
            loadDosCheckBox.CheckedChanged += LoadDosCheckBox_CheckedChanged;

            var extraTitle = new Label { Text = "Extra ROM (optional) - 6000-67FF", Location = new Point(14, 168), AutoSize = true };
            slotFileLabels[2] = new Label { Text = "(nothing loaded)", Location = new Point(14, 187), AutoSize = true };
            browseExtraButton = MakeButton("Browse...", 430, 184, 90);
            clearExtraButton = MakeButton("Clear", 530, 184, 75);
            browseExtraButton.Click += BrowseButton_Click;
            clearExtraButton.Click += ClearButton_Click;

            warningLabel = new Label { Text = "", ForeColor = Color.Firebrick, Location = new Point(14, 216), Size = new Size(592, 34) };

            var mapTitle = new Label { Text = "Where the ROMs plug into the memory map", Location = new Point(14, 252), AutoSize = true };
            memoryMap = new MemoryMapPanel { Location = new Point(14, 270), Size = new Size(592, 268), BorderStyle = BorderStyle.FixedSingle };

            errorLabel = new Label { Text = "", ForeColor = Color.Firebrick, Location = new Point(14, 544), Size = new Size(592, 18), AutoSize = false };

            var applyButton = new Button { Text = "Apply & Reset", Location = new Point(350, 568), Size = new Size(120, 30) };
            applyButton.Click += ApplyButton_Click;
            var closeButton = new Button { Text = "Close", Location = new Point(486, 568), Size = new Size(100, 30) };
            closeButton.Click += (sender, e) => Close();
            CancelButton = closeButton;

            Controls.Add(titleLabel);
            Controls.Add(mainTitle);
            Controls.Add(slotFileLabels[0]);
            Controls.Add(browseMainButton);
            Controls.Add(clearMainButton);
            Controls.Add(dosTitle);
            Controls.Add(slotFileLabels[1]);
            Controls.Add(browseDosButton);
            Controls.Add(clearDosButton);
            Controls.Add(loadDosCheckBox);
            Controls.Add(extraTitle);
            Controls.Add(slotFileLabels[2]);
            Controls.Add(browseExtraButton);
            Controls.Add(clearExtraButton);
            Controls.Add(warningLabel);
            Controls.Add(mapTitle);
            Controls.Add(memoryMap);
            Controls.Add(errorLabel);
            Controls.Add(applyButton);
            Controls.Add(closeButton);

            ClientSize = new Size(612, 610);
        }

        private static Button MakeButton(string text, int x, int y, int width)
        {
            return new Button { Text = text, Location = new Point(x, y), Size = new Size(width, 26) };
        }

        private void BrowseButton_Click(object sender, EventArgs e)
        {
            var button = (Button)sender;
            var slot = button == browseMainButton ? 0 : button == browseDosButton ? 1 : 2;
            using (var dialog = new OpenFileDialog())
            {
                dialog.Title = slot == 0 ? "Choose the main ROM" : slot == 1 ? "Choose the DOS ROM" : "Choose the extra ROM";
                dialog.Filter = "ROM files (*.rom;*.bin;*.u12;*.ic2;*.ic3;*.v21)|*.rom;*.bin;*.u12;*.ic2;*.ic3;*.v21|All files (*.*)|*.*";
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;
                SetSlot(slot, dialog.FileName);
            }
        }

        private void ClearButton_Click(object sender, EventArgs e)
        {
            var button = (Button)sender;
            SetSlot(button == clearMainButton ? 0 : button == clearDosButton ? 1 : 2, null);
        }

        private void SetSlot(int slot, string fileName)
        {
            try
            {
                if (slot == 0)
                    presenter.Roms.SetMain(fileName);
                else if (slot == 1)
                    presenter.Roms.SetDos(fileName);
                else
                    presenter.Roms.SetExtra(fileName);
                errorLabel.Text = "";
            }
            catch (Exception ex)
            {
                errorLabel.Text = ex.Message;
            }
            RefreshSlots();
        }

        private void LoadDosCheckBox_CheckedChanged(object sender, EventArgs e)
        {
            if (presenter == null)
                return;
            presenter.DosRomPresent = loadDosCheckBox.Checked;
            if (DosRomMenuItem != null)
                DosRomMenuItem.Checked = loadDosCheckBox.Checked;
            memoryMap.SetState(presenter.Roms, presenter.DosRomPresent);
            UpdateWarning();
        }

        private void ApplyButton_Click(object sender, EventArgs e)
        {
            try
            {
                presenter.ApplyRomSlots();
                errorLabel.Text = "";
                if (StatusCallback != null)
                    StatusCallback("ROMs applied - the machine has been reset");
            }
            catch (Exception ex)
            {
                errorLabel.Text = ex.Message;
            }
        }

        private void RefreshSlots()
        {
            if (presenter == null || IsDisposed)
                return;
            var roms = presenter.Roms;
            loadDosCheckBox.CheckedChanged -= LoadDosCheckBox_CheckedChanged;
            loadDosCheckBox.Checked = presenter.DosRomPresent;
            loadDosCheckBox.CheckedChanged += LoadDosCheckBox_CheckedChanged;
            SetFileLabel(0, roms.MainFileName, roms.MainLength, roms.MainLoaded);
            SetFileLabel(1, roms.DosFileName, roms.DosLength, roms.DosLoaded);
            SetFileLabel(2, roms.ExtraFileName, roms.ExtraLength, roms.ExtraLoaded);
            memoryMap.SetState(roms, presenter.DosRomPresent);
            UpdateWarning();
        }

        private void SetFileLabel(int slot, string fileName, int length, bool loaded)
        {
            slotFileLabels[slot].Text = loaded
                ? string.Format("{0} ({1} bytes)", Path.GetFileName(fileName), length)
                : "(nothing loaded)";
        }

        private void UpdateWarning()
        {
            if (presenter == null)
                return;
            var roms = presenter.Roms;
            warningLabel.Text = presenter.DosRomPresent && roms.DosOverwritesMainRom
                ? "The main ROM is a combined 24K ROM and already contains 0x4000-0x5FFF; the DOS ROM will overwrite that part of it."
                : "";
        }

        //A 64K memory map: sixteen 4K rows of four 1K cells, addresses increasing
        //downwards. A coloured cell is ROM the machine will actually see; a pale cell is
        //socket area holding nothing, or holding less than the socket's full span.
        private class MemoryMapPanel : Panel
        {
            private const int CellWidth = 30;
            private const int CellHeight = 15;
            private const int GridLeft = 48;
            private const int GridTop = 8;
            private const int Rows = 16;
            private const int Columns = 4;

            private static readonly Color RamGrey = Color.FromArgb(235, 235, 238);
            private static readonly Color LatchGrey = Color.FromArgb(178, 178, 184);
            private static readonly Color MainColour = Color.FromArgb(126, 187, 126);
            private static readonly Color PaleMain = Color.FromArgb(214, 231, 214);
            private static readonly Color DosColour = Color.FromArgb(126, 156, 214);
            private static readonly Color PaleDos = Color.FromArgb(214, 222, 235);
            private static readonly Color ExtraColour = Color.FromArgb(235, 178, 106);
            private static readonly Color PaleExtra = Color.FromArgb(235, 226, 214);

            private RomSlots roms;
            private bool dosEnabled;
            private bool hasState;

            public void SetState(RomSlots slots, bool dosRomEnabled)
            {
                roms = slots;
                dosEnabled = dosRomEnabled;
                hasState = slots != null;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(SystemColors.Control);
                using (var gridPen = new Pen(Color.FromArgb(110, 110, 118)))
                using (var labelFont = new Font("Segoe UI", 7F))
                using (var labelBrush = new SolidBrush(Color.DimGray))
                {
                    for (int row = 0; row < Rows; row++)
                    {
                        var rowAddress = row * 0x1000;
                        var rowText = rowAddress.ToString("X4");
                        g.DrawString(rowText, labelFont, labelBrush,
                            GridLeft - 4 - g.MeasureString(rowText, labelFont).Width,
                            GridTop + row * CellHeight + 2);
                        for (int col = 0; col < Columns; col++)
                        {
                            var address = (ushort)(rowAddress + col * 0x400);
                            var cell = new Rectangle(GridLeft + col * CellWidth, GridTop + row * CellHeight, CellWidth - 1, CellHeight - 1);
                            using (var brush = new SolidBrush(CellColour(address)))
                                g.FillRectangle(brush, cell);
                            g.DrawRectangle(gridPen, cell);
                        }
                    }
                    g.DrawRectangle(gridPen, GridLeft - 1, GridTop - 1, Columns * CellWidth + 1, Rows * CellHeight + 1);
                    DrawBandLabels(g, labelFont, labelBrush);
                    DrawLegend(g, labelFont, labelBrush);
                }
            }

            private Color CellColour(ushort address)
            {
                if (!hasState)
                    return RamGrey;
                var inImage = AddressHasRom(address);
                if (address < RomSlots.DosStart)
                    return inImage ? MainColour : PaleMain;
                if (address < RomSlots.ExtraStart)
                {
                    if (!dosEnabled)
                        return RamGrey; //the DOS area is cleared when the DOS ROM is disabled
                    return inImage ? DosColour : PaleDos;
                }
                if (address <= VzConstants.RomExtraEnd)
                    return inImage ? ExtraColour : PaleExtra;
                if (address <= VzConstants.OutputLatchAndKbEnd)
                    return LatchGrey;
                return RamGrey;
            }

            //Whether an address holds ROM bytes in the image BuildImage would produce -
            //the same order the image is assembled in: main first, DOS over it, extra last.
            private bool AddressHasRom(ushort address)
            {
                if (address >= RomSlots.ExtraStart)
                    return roms.ExtraLoaded && address < RomSlots.ExtraStart + roms.ExtraLength;
                if (address >= RomSlots.DosStart)
                {
                    if (!dosEnabled)
                        return false;
                    if (roms.DosLoaded && address < RomSlots.DosStart + roms.DosLength)
                        return true;
                    return roms.MainLoaded && address < roms.MainLength;
                }
                return roms.MainLoaded && address < roms.MainLength;
            }

            //The socket names beside the rows they occupy, with the file in each socket.
            private void DrawBandLabels(Graphics g, Font font, Brush brush)
            {
                if (!hasState)
                    return;
                var x = GridLeft + Columns * CellWidth + 12;
                DrawBand(g, font, brush, x, 0x0000, 0x3FFF, "Main ROM", SlotText(roms.MainFileName, roms.MainLength, roms.MainLoaded, 0x4000));
                DrawBand(g, font, brush, x, 0x4000, 0x5FFF, dosEnabled ? "DOS ROM" : "DOS ROM (disabled)",
                    dosEnabled ? SlotText(roms.DosFileName, roms.DosLength, roms.DosLoaded, 0x2000) : "cleared");
                DrawBand(g, font, brush, x, 0x6000, 0x67FF, "Extra ROM", SlotText(roms.ExtraFileName, roms.ExtraLength, roms.ExtraLoaded, 0x800));
            }

            private static string SlotText(string fileName, int length, bool loaded, int socketSize)
            {
                if (!loaded)
                    return "(empty socket)";
                var text = string.Format("{0} - {1} bytes", Path.GetFileName(fileName), length);
                if (length < socketSize)
                    text += " (rest of socket zero)";
                return text;
            }

            private static void DrawBand(Graphics g, Font font, Brush brush, int x, int start, int end, string name, string detail)
            {
                var top = GridTop + (start / 0x1000) * CellHeight;
                var bottom = GridTop + (end / 0x1000 + 1) * CellHeight;
                var middle = (top + bottom) / 2;
                using (var nameFont = new Font(font, FontStyle.Bold))
                using (var nameBrush = new SolidBrush(Color.FromArgb(50, 50, 55)))
                {
                    g.DrawString(name, nameFont, nameBrush, x, middle - font.Height - 1);
                    g.DrawString(detail, font, brush, x, middle + 1);
                }
            }

            //The fixed hardware areas the sockets do not cover, under the grid.
            private static void DrawLegend(Graphics g, Font font, Brush brush)
            {
                var y = GridTop + Rows * CellHeight + 8;
                var x = GridLeft;
                DrawLegendItem(g, font, brush, ref x, y, LatchGrey, "Output latches & keyboard (0x6800-0x6FFF)");
                DrawLegendItem(g, font, brush, ref x, y, RamGrey, "RAM & video (0x7000+)");
            }

            private static void DrawLegendItem(Graphics g, Font font, Brush brush, ref int x, int y, Color colour, string text)
            {
                using (var fill = new SolidBrush(colour))
                using (var pen = new Pen(Color.FromArgb(110, 110, 118)))
                {
                    g.FillRectangle(fill, x, y + 3, 10, 10);
                    g.DrawRectangle(pen, x, y + 3, 10, 10);
                }
                var width = (int)g.MeasureString(text, font).Width;
                g.DrawString(text, font, brush, x + 14, y + 1);
                x += width + 30;
            }
        }
    }
}