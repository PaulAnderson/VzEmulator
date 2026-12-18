using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace VzEmulator
{
    //What is plugged into each ROM socket, and where the sockets sit in the 64K map. Each
    //row picks a file for one socket - the main ROM at 0x0000 (it may overflow past 0x4000
    //and even 0x6000), the optional DOS ROM at 0x4000 (up to 0x2800, spilling into the
    //extra socket), the optional extra ROM at 0x6000 - and Apply & Reset hands the
    //combination to the machine and restarts it. The map is redrawn from the sockets after
    //every change, colouring each cell with the ROM that actually provides those bytes, so
    //it shows the image the machine is about to run with, overflow and overwrites included.
    //Each socket can also be marked writable for development: the machine then lets the cpu
    //write its edits straight into the ROM area, and Export ROM saves what memory holds.
    public class frmRomSlots : Form
    {
        private MachinePresenter presenter;

        private readonly CheckBox loadDosCheckBox;
        private readonly Label[] slotFileLabels;
        private readonly CheckBox[] writableCheckBoxes;
        private readonly Label warningLabel;
        private readonly Label errorLabel;
        private readonly MemoryMapPanel memoryMap;
        private readonly Button browseMainButton;
        private readonly Button browseDosButton;
        private readonly Button browseExtraButton;
        private readonly Button clearMainButton;
        private readonly Button clearDosButton;
        private readonly Button clearExtraButton;
        private readonly CheckBox includeMainCheckBox;
        private readonly CheckBox includeDosCheckBox;
        private readonly CheckBox includeExtraCheckBox;

        public MachinePresenter Presenter
        {
            get { return presenter; }
            set { presenter = value; SyncWritableCheckBoxes(); RefreshSlots(); }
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
            var writableHeader = new Label { Text = "Writable:", ForeColor = Color.DimGray, Location = new Point(645, 18), AutoSize = true };

            var mainTitle = new Label { Text = "Main ROM - from 0000, up to 0x6800 (overflow fills the sockets below)", Location = new Point(14, 36), AutoSize = true };
            slotFileLabels = new Label[3];
            slotFileLabels[0] = new Label { Text = "(nothing loaded)", Location = new Point(14, 55), AutoSize = true };
            browseMainButton = MakeButton("Browse...", 460, 52, 90);
            clearMainButton = MakeButton("Clear", 560, 52, 75);
            browseMainButton.Click += BrowseButton_Click;
            clearMainButton.Click += ClearButton_Click;

            var dosTitle = new Label { Text = "DOS ROM (optional) - from 4000, up to 0x2800 (overflow fills the extra socket)", Location = new Point(14, 98), AutoSize = true };
            slotFileLabels[1] = new Label { Text = "(nothing loaded)", Location = new Point(14, 117), AutoSize = true };
            browseDosButton = MakeButton("Browse...", 460, 114, 90);
            clearDosButton = MakeButton("Clear", 560, 114, 75);
            browseDosButton.Click += BrowseButton_Click;
            clearDosButton.Click += ClearButton_Click;

            loadDosCheckBox = new CheckBox { Text = "Load the DOS ROM (unchecking clears 0x4000-0x5FFF)", Location = new Point(14, 143), AutoSize = true };
            loadDosCheckBox.CheckedChanged += LoadDosCheckBox_CheckedChanged;

            var extraTitle = new Label { Text = "Extra ROM (optional) - 6000-67FF", Location = new Point(14, 168), AutoSize = true };
            slotFileLabels[2] = new Label { Text = "(nothing loaded)", Location = new Point(14, 187), AutoSize = true };
            browseExtraButton = MakeButton("Browse...", 460, 184, 90);
            clearExtraButton = MakeButton("Clear", 560, 184, 75);
            browseExtraButton.Click += BrowseButton_Click;
            clearExtraButton.Click += ClearButton_Click;

            writableCheckBoxes = new CheckBox[3];
            for (var i = 0; i < writableCheckBoxes.Length; i++)
            {
                writableCheckBoxes[i] = new CheckBox { Text = "writable", Location = new Point(645, 55 + i * 62), AutoSize = true };
                writableCheckBoxes[i].CheckedChanged += WritableCheckBox_CheckedChanged;
            }

            warningLabel = new Label { Text = "", ForeColor = Color.Firebrick, Location = new Point(14, 214), Size = new Size(716, 34) };

            var mapTitle = new Label { Text = "Where the ROMs plug into the memory map", Location = new Point(14, 252), AutoSize = true };
            memoryMap = new MemoryMapPanel { Location = new Point(14, 270), Size = new Size(716, 290), BorderStyle = BorderStyle.FixedSingle };

            var exportHint = new Label
            {
                Text = "Export saves the ROM areas as memory currently holds them - edits to writable regions included; unchecked regions are zeroed.",
                ForeColor = Color.DimGray,
                Location = new Point(14, 564),
                AutoSize = true
            };
            errorLabel = new Label { Text = "", ForeColor = Color.Firebrick, Location = new Point(14, 582), Size = new Size(716, 16), AutoSize = false };

            var exportButton = new Button { Text = "Export ROM...", Location = new Point(14, 602), Size = new Size(130, 30) };
            exportButton.Click += ExportButton_Click;
            var includeLabel = new Label { Text = "Include:", Location = new Point(156, 608), AutoSize = true };
            includeMainCheckBox = new CheckBox { Text = "Main", Location = new Point(206, 606), AutoSize = true, Checked = true };
            includeDosCheckBox = new CheckBox { Text = "DOS", Location = new Point(262, 606), AutoSize = true, Checked = true };
            includeExtraCheckBox = new CheckBox { Text = "Extra", Location = new Point(316, 606), AutoSize = true, Checked = true };

            var applyButton = new Button { Text = "Apply & Reset", Location = new Point(470, 602), Size = new Size(120, 30) };
            applyButton.Click += ApplyButton_Click;
            var closeButton = new Button { Text = "Close", Location = new Point(606, 602), Size = new Size(110, 30) };
            closeButton.Click += (sender, e) => Close();
            CancelButton = closeButton;

            Controls.Add(titleLabel);
            Controls.Add(writableHeader);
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
            foreach (var checkbox in writableCheckBoxes)
                Controls.Add(checkbox);
            Controls.Add(warningLabel);
            Controls.Add(mapTitle);
            Controls.Add(memoryMap);
            Controls.Add(exportHint);
            Controls.Add(errorLabel);
            Controls.Add(exportButton);
            Controls.Add(includeLabel);
            Controls.Add(includeMainCheckBox);
            Controls.Add(includeDosCheckBox);
            Controls.Add(includeExtraCheckBox);
            Controls.Add(applyButton);
            Controls.Add(closeButton);

            ClientSize = new Size(740, 648);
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
                if (SetSlot(slot, dialog.FileName))
                    EmulatorSettings.AddRecentFile(dialog.FileName, EmulatorSettings.RecentFileKind.Rom, slot);
            }
        }

        private void ClearButton_Click(object sender, EventArgs e)
        {
            var button = (Button)sender;
            SetSlot(button == clearMainButton ? 0 : button == clearDosButton ? 1 : 2, null);
        }

        //Point a socket at a file (null to clear it). True when the assignment took,
        //false when the file could not be read - the caller uses that to decide
        //whether to remember the file.
        private bool SetSlot(int slot, string fileName)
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
                return false;
            }
            RefreshSlots();
            return true;
        }

        //Fill a socket from outside - this is how a recent ROM replays: the window
        //opens with the slot already pointing at the remembered file. The Presenter
        //must be set before this is called, as with the other properties.
        public void PresetRomSlot(int slot, string fileName)
        {
            if (SetSlot(slot, fileName))
                EmulatorSettings.AddRecentFile(fileName, EmulatorSettings.RecentFileKind.Rom, slot);
        }

        private void LoadDosCheckBox_CheckedChanged(object sender, EventArgs e)
        {
            if (presenter == null)
                return;
            presenter.DosRomPresent = loadDosCheckBox.Checked;
            if (DosRomMenuItem != null)
                DosRomMenuItem.Checked = loadDosCheckBox.Checked;
            RefreshDisplay();
        }

        private void WritableCheckBox_CheckedChanged(object sender, EventArgs e)
        {
            if (presenter == null)
                return;
            var box = (CheckBox)sender;
            var region = writableCheckBoxes[0] == box ? 0 : writableCheckBoxes[1] == box ? 1 : 2;
            presenter.SetRomRegionWritable(region, box.Checked);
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

        private void ExportButton_Click(object sender, EventArgs e)
        {
            try
            {
                using (var dialog = new SaveFileDialog())
                {
                    dialog.Title = "Save the edited ROM";
                    dialog.Filter = "ROM files (*.rom;*.bin)|*.rom;*.bin|All files (*.*)|*.*";
                    dialog.FileName = "EditedRom.rom";
                    if (dialog.ShowDialog(this) != DialogResult.OK)
                        return;
                    presenter.ExportEditedRom(dialog.FileName,
                        includeMainCheckBox.Checked, includeDosCheckBox.Checked, includeExtraCheckBox.Checked);
                    errorLabel.Text = "";
                    if (StatusCallback != null)
                        StatusCallback(string.Format("Edited ROM saved to {0}", Path.GetFileName(dialog.FileName)));
                }
            }
            catch (Exception ex)
            {
                errorLabel.Text = ex.Message;
            }
        }

        private void SyncWritableCheckBoxes()
        {
            if (presenter == null)
                return;
            for (var i = 0; i < writableCheckBoxes.Length; i++)
            {
                writableCheckBoxes[i].CheckedChanged -= WritableCheckBox_CheckedChanged;
                writableCheckBoxes[i].Checked = presenter.RomRegionWritable(i);
                writableCheckBoxes[i].CheckedChanged += WritableCheckBox_CheckedChanged;
            }
        }

        private void RefreshSlots()
        {
            if (presenter == null || IsDisposed)
                return;
            loadDosCheckBox.CheckedChanged -= LoadDosCheckBox_CheckedChanged;
            loadDosCheckBox.Checked = presenter.DosRomPresent;
            loadDosCheckBox.CheckedChanged += LoadDosCheckBox_CheckedChanged;
            RefreshDisplay();
        }

        private void RefreshDisplay()
        {
            UpdateSlotLabels();
            memoryMap.SetState(presenter.Roms, presenter.DosRomPresent);
            UpdateWarning();
        }

        //What each row says about its socket. A socket holding no file of its own still says
        //how much of it another socket's overflow fills, and a socket holding a file too big
        //for it says how much spills onward.
        private void UpdateSlotLabels()
        {
            var roms = presenter.Roms;
            var dosEnabled = presenter.DosRomPresent;

            if (roms.MainLoaded)
            {
                var text = string.Format("{0} ({1} bytes)", Path.GetFileName(roms.MainFileName), roms.MainLength);
                slotFileLabels[0].Text = text;
            }
            else
                slotFileLabels[0].Text = "(nothing loaded)";

            if (roms.DosLoaded)
            {
                var text = string.Format("{0} ({1} bytes)", Path.GetFileName(roms.DosFileName), roms.DosLength);
                var intoExtra = roms.DosBytesIntoExtraArea(dosEnabled);
                slotFileLabels[1].Text = intoExtra > 0
                    ? string.Format("{0}, {1} bytes overflow into the extra socket", text, intoExtra)
                    : text;
            }
            else
            {
                var mainIntoDos = roms.MainBytesIntoDosArea(dosEnabled);
                slotFileLabels[1].Text = mainIntoDos > 0
                    ? string.Format("{0} bytes overflow from Main ROM", mainIntoDos)
                    : "(nothing loaded)";
            }

            if (roms.ExtraLoaded)
                slotFileLabels[2].Text = string.Format("{0} ({1} bytes)", Path.GetFileName(roms.ExtraFileName), roms.ExtraLength);
            else
            {
                var mainIntoExtra = roms.MainBytesIntoExtraArea;
                var dosIntoExtra = roms.DosBytesIntoExtraArea(dosEnabled);
                slotFileLabels[2].Text = mainIntoExtra > 0
                    ? string.Format("{0} bytes overflow from Main ROM", mainIntoExtra)
                    : dosIntoExtra > 0
                        ? string.Format("{0} bytes overflow from DOS ROM", dosIntoExtra)
                        : "(nothing loaded)";
            }
        }

        private void UpdateWarning()
        {
            if (presenter == null)
                return;
            var roms = presenter.Roms;
            var warnings = "";
            if (presenter.DosRomPresent && roms.DosOverwritesMainRom)
                warnings += "The main ROM already contains 0x4000-0x5FFF and the DOS ROM will overwrite that part of it. ";
            var intoExtra = roms.MainBytesIntoExtraArea;
            if (intoExtra > 0)
                warnings += string.Format("The main ROM overflows {0} bytes past 0x6000 into the extra socket{1}.",
                    intoExtra, roms.ExtraLoaded ? ", where the extra ROM overwrites it" : "");
            warningLabel.Text = warnings;
        }

        //A 64K memory map: sixteen 4K rows of four 1K cells, addresses increasing
        //downwards. A coloured cell is ROM the machine will actually see - coloured by which
        //socket provides those bytes, so main ROM overflowing into the DOS or extra area
        //stays green - and a pale cell is socket area holding nothing.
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
                if (address < RomSlots.DosStart)
                    return ProviderOf(address) == 0 ? MainColour : PaleMain;
                if (address < RomSlots.ExtraStart)
                {
                    if (!dosEnabled)
                        return RamGrey; //the DOS area is cleared when the DOS ROM is disabled
                    var provider = ProviderOf(address);
                    if (provider == 1)
                        return DosColour;
                    return provider == 0 ? MainColour : PaleDos;
                }
                if (address <= VzConstants.RomExtraEnd)
                {
                    var provider = ProviderOf(address);
                    if (provider == 2)
                        return ExtraColour;
                    if (provider == 1)
                        return DosColour; //DOS ROM overflow filling the extra socket
                    return provider == 0 ? MainColour : PaleExtra;
                }
                if (address <= VzConstants.OutputLatchAndKbEnd)
                    return LatchGrey;
                return RamGrey;
            }

            //Which socket provides the bytes at an address in the image BuildImage would
            //produce - 0 main, 1 DOS, 2 extra, -1 none - in the order the image is
            //assembled: main first, DOS over it, extra last.
            private int ProviderOf(ushort address)
            {
                if (address >= RomSlots.ExtraStart)
                {
                    if (roms.ExtraLoaded && address < RomSlots.ExtraStart + roms.ExtraLength)
                        return 2;
                    //a DOS ROM bigger than its socket spills here, over the main ROM's overflow
                    if (dosEnabled && roms.DosLoaded && address < RomSlots.DosStart + roms.DosLength)
                        return 1;
                    return roms.MainLoaded && address < roms.MainLength ? 0 : -1;
                }
                if (address >= RomSlots.DosStart)
                {
                    if (!dosEnabled)
                        return -1;
                    if (roms.DosLoaded && address < RomSlots.DosStart + roms.DosLength)
                        return 1;
                    return roms.MainLoaded && address < roms.MainLength ? 0 : -1;
                }
                return roms.MainLoaded && address < roms.MainLength ? 0 : -1;
            }

            //The socket names beside the rows they occupy, with the file in each socket or
            //how much of it another socket's overflow fills. The lines stack from the top of
            //each band so a one-row band's name cannot land on the band above its detail.
            private void DrawBandLabels(Graphics g, Font font, Brush brush)
            {
                if (!hasState)
                    return;
                var x = GridLeft + Columns * CellWidth + 12;
                DrawBand(g, font, brush, x, 0x0000, "Main ROM", MainBandDetail());
                DrawBand(g, font, brush, x, 0x4000, dosEnabled ? "DOS ROM" : "DOS ROM (disabled)", DosBandDetail());
                DrawBand(g, font, brush, x, 0x6000, "Extra ROM", ExtraBandDetail());
            }

            private string MainBandDetail()
            {
                if (!roms.MainLoaded)
                    return "(empty socket)";
                var text = string.Format("{0} - {1} bytes", Path.GetFileName(roms.MainFileName), roms.MainLength);
                var intoDos = roms.MainBytesIntoDosArea(dosEnabled);
                var intoExtra = roms.MainBytesIntoExtraArea;
                if (intoDos > 0 && intoExtra > 0)
                    text += ", fills the DOS and extra sockets";
                else if (intoDos > 0)
                    text += ", fills the DOS socket";
                else if (intoExtra > 0)
                    text += ", fills the extra socket";
                else if (roms.MainLength < 0x4000)
                    text += " (rest of the socket zero)";
                return text;
            }

            private string DosBandDetail()
            {
                if (!dosEnabled)
                    return "cleared";
                if (roms.DosLoaded)
                {
                    var text = string.Format("{0} - {1} bytes", Path.GetFileName(roms.DosFileName), roms.DosLength);
                    if (roms.DosLength > RomSlots.DosSize)
                        text += string.Format(", {0} bytes overflow into extra", roms.DosBytesIntoExtraArea(dosEnabled));
                    else if (roms.DosLength < RomSlots.DosSize)
                        text += " (rest of socket zero)";
                    return text;
                }
                var mainIntoDos = roms.MainBytesIntoDosArea(dosEnabled);
                return mainIntoDos > 0
                    ? string.Format("{0} bytes overflow from Main ROM", mainIntoDos)
                    : "(empty socket)";
            }

            private string ExtraBandDetail()
            {
                if (roms.ExtraLoaded)
                    return string.Format("{0} - {1} bytes", Path.GetFileName(roms.ExtraFileName), roms.ExtraLength);
                var mainIntoExtra = roms.MainBytesIntoExtraArea;
                if (mainIntoExtra > 0)
                    return string.Format("{0} bytes overflow from Main ROM", mainIntoExtra);
                var dosIntoExtra = roms.DosBytesIntoExtraArea(dosEnabled);
                return dosIntoExtra > 0
                    ? string.Format("{0} bytes overflow from DOS ROM", dosIntoExtra)
                    : "(empty socket)";
            }

            private static void DrawBand(Graphics g, Font font, Brush brush, int x, int start, string name, string detail)
            {
                var top = GridTop + (start / 0x1000) * CellHeight;
                using (var nameFont = new Font(font, FontStyle.Bold))
                using (var nameBrush = new SolidBrush(Color.FromArgb(50, 50, 55)))
                {
                    g.DrawString(name, nameFont, nameBrush, x, top + 2);
                    g.DrawString(detail, font, brush, x, top + 2 + nameFont.Height + 2);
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