using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using VzEmulator.Peripherals;

namespace VzEmulator.Debugger
{
    //A picture of the drive while it works: the platter is all forty tracks as concentric
    //rings, the arm is where the head is, the strip on the right repeats the track count at
    //a glance, and the log below is what the drive has been told to do. Everything here is
    //fed by the machine's own drive events and by the live state on IDrive, so the picture
    //tracks the emulation rather than standing in for it.
    public partial class frmDriveWatcher : Form, IDriveWatcher
    {
        //The wheel turns at the drive's real speed while it is busy - 85 rpm, about
        //one and two-fifths of a revolution a second - and stands still with it, which is
        //what a real drive does when nothing is asking it to move.
        const int Rpm = 85;
        const int PollIntervalMs = 40;
        const int SpinningTimeoutMs = 1500;
        const int LogLineLimit = 1000;

        internal MachinePresenter Presenter { get; set; }

        private readonly DiskSectorScanner scanner = new DiskSectorScanner();
        private readonly List<string> logLines = new List<string>();
        private readonly List<Color> fileLegendColours = new List<Color>();
        private readonly Timer animationTimer;
        private double rotationDegrees;
        private string displayedImageName;
        private IMemoryAccessor displayedMedia;
        private int lastActivityTicks;

        public frmDriveWatcher()
        {
            InitializeComponent();
            ringView.Scanner = scanner;
            trackStrip.Scanner = scanner;
            fileLegendListBox.DrawMode = DrawMode.OwnerDrawFixed;
            fileLegendListBox.DrawItem += fileLegendListBox_DrawItem;
            //Setting the combos here fires their change handlers, which is what puts the
            //first colour and alignment modes onto the ring view.
            colourModeComboBox.SelectedIndex = 1;
            alignModeComboBox.SelectedIndex = 0;
            ringView.SectorClicked += RingView_SectorClicked;
            animationTimer = new Timer { Interval = PollIntervalMs };
            animationTimer.Tick += AnimationTimerTick;
            animationTimer.Start();
            FormClosed += (sender, e) => animationTimer.Dispose();
        }

        void IDriveWatcher.NotifyDriveStatusChange(DriveStatusChange changeData)
        {
            //Events arrive on the emulator's thread; the form owns its controls to the UI
            //thread only.
            if (IsDisposed || !IsHandleCreated)
                return;
            try
            {
                BeginInvoke(new Action<DriveStatusChange>(HandleDriveStatusChange), changeData);
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void HandleDriveStatusChange(DriveStatusChange changeData)
        {
            switch (changeData.ChangeType)
            {
                case DriveStatusChangeType.MediaChanged:
                    displayedMedia = null;
                    scanner.Scan(MediumFor(changeData.DriveNumber));
                    AppendLog("MOUNT " + (changeData.ImageFileName ?? "(unnamed image)"));
                    break;
                case DriveStatusChangeType.Control:
                    AppendLog("SEEK T" + changeData.CurrentTrack);
                    break;
                case DriveStatusChangeType.DataRead:
                    AppendLog("READ T" + changeData.CurrentTrack
                        + " S" + changeData.CurrentSector
                        + " @ 0x" + changeData.DataLocation.ToString("X4"));
                    break;
                case DriveStatusChangeType.DataWrite:
                    AppendLog("WRITE T" + changeData.CurrentTrack
                        + " S" + changeData.CurrentSector
                        + " " + (changeData.bytesWritten == null ? 0 : changeData.bytesWritten.Length)
                        + " bytes @ 0x" + changeData.DataLocation.ToString("X4")
                        + HexPreview(changeData.bytesWritten));
                    //What was written has changed the picture of that sector.
                    scanner.Invalidate();
                    ringView.Invalidate();
                    trackStrip.Invalidate();
                    break;
                case DriveStatusChangeType.ActiveDriveChanged:
                    AppendLog("SELECT D" + (changeData.DriveNumber + 1));
                    break;
                case DriveStatusChangeType.WriteProtectRead:
                    AppendLog("WRITE PROTECT D" + (changeData.DriveNumber + 1));
                    break;
            }
        }

        private void AnimationTimerTick(object sender, EventArgs e)
        {
            var drive = Presenter == null ? null : Presenter.Drive;
            var active = Environment.TickCount - lastActivityTicks < SpinningTimeoutMs;

            if (active)
                rotationDegrees = (rotationDegrees + 360.0 * Rpm * PollIntervalMs / 60000.0) % 360.0;

            if (drive != null)
            {
                var name = drive.CurrentImageFileName;
                if (name != displayedImageName)
                {
                    displayedImageName = name;
                    imageNameLabel.Text = name ?? "(none)";
                }

                var media = MediumFor(drive.ActiveDriveNumber);
                if (!ReferenceEquals(media, displayedMedia))
                {
                    displayedMedia = media;
                    scanner.Scan(media);
                    ringView.Invalidate();
                    trackStrip.Invalidate();
                    UpdateFileLegend();
                }

                var track = drive.CurrentHeadTrack;
                ringView.CurrentTrack = track;
                trackStrip.CurrentTrack = track;
                ringView.RotationDegrees = rotationDegrees;
                ringView.HeadBytePosition = drive.HeadBytePosition;
                headTrackLabel.Text = track.ToString();
                driveLabel.Text = "D" + (drive.ActiveDriveNumber + 1);
            }

            spinLabel.Text = active ? "Spinning" : "Idle";
            spinLabel.ForeColor = active ? Color.Green : Color.DimGray;
        }

        private void colourModeComboBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            switch (colourModeComboBox.SelectedIndex)
            {
                case 0:
                    ringView.ColourMode = RingColourMode.FillState;
                    break;
                case 2:
                    ringView.ColourMode = RingColourMode.Files;
                    break;
                case 3:
                    ringView.ColourMode = RingColourMode.FilesAndData;
                    break;
                default:
                    ringView.ColourMode = RingColourMode.DataDensity;
                    break;
            }
            UpdateFileLegend();
        }

        private void alignModeComboBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            ringView.AlignmentMode = alignModeComboBox.SelectedIndex == 1
                ? RingAlignmentMode.OriginalPositions
                : RingAlignmentMode.Aligned;
        }

        //Clicking a sector opens its own 154 bytes - IDAM, data, checksum - in the memory
        //viewer, the way Debug -> Edit disk opens the whole medium.
        private void RingView_SectorClicked(object sender, SectorClickEventArgs e)
        {
            var medium = scanner.Medium;
            if (medium == null)
                return;
            var title = new System.Text.StringBuilder("T" + e.Track + " S" + Disk.SectorOfSlot(e.Slot));
            var state = scanner.StateOf(e.Track, e.Slot);
            var file = scanner.FileOf(e.Track, e.Slot);
            if (file != null)
                title.Append(" - ").Append(file);
            else if (state == SectorFillState.Written)
                title.Append(" - no file claims this data");
            new frmMemoryView(new SectorAccessor(medium, e.Track, e.Slot), title.ToString()).Show();
        }

        //A window onto one sector's slice of a track image, so the memory viewer shows the
        //sector and not the forty tracks around it. Writes go through to the medium, so an
        //edit here is an edit to the disk.
        private class SectorAccessor : IMemoryAccessor
        {
            private readonly IMemoryAccessor medium;
            private readonly int start;

            public SectorAccessor(IMemoryAccessor medium, int track, int slot)
            {
                this.medium = medium;
                start = track * DiskSectorScanner.TrackLength + slot * DiskSectorScanner.SectorSlotLength;
            }

            public int Size { get { return DiskSectorScanner.SectorSlotLength; } }

            public byte this[int address]
            {
                get { return medium[start + address]; }
                set { medium[start + address] = value; }
            }

            public byte[] GetContents(int startAddress, int length)
            {
                return medium.GetContents(start + startAddress, length);
            }

            public void SetContents(int startAddress, byte[] contents, int startIndex = 0, int? length = null)
            {
                var count = length ?? contents.Length - startIndex;
                var slice = new byte[count];
                Array.Copy(contents, startIndex, slice, 0, count);
                medium.SetContents(start + startAddress, slice, 0);
            }
        }

        //The list of files the directory claims, each with the colour the rings paint it in
        //and the sectors its chain reached. Shown in the file colour modes, where it is the
        //key to the platter.
        private void UpdateFileLegend()
        {
            fileLegendListBox.Items.Clear();
            fileLegendColours.Clear();
            var index = colourModeComboBox.SelectedIndex;
            if (index != 2 & index != 3)
            {
                fileLegendListBox.Visible = false;
                return;
            }
            fileLegendListBox.Visible = true;

            if (scanner.Files.Count == 0)
            {
                fileLegendListBox.Items.Add("(no CP/M-DOS directory)");
                fileLegendColours.Add(Color.FromArgb(120, 120, 128));
                return;
            }
            var colourByName = new Dictionary<string, Color>();
            foreach (var file in scanner.Files)
            {
                Color colour;
                if (!colourByName.TryGetValue(file.Name, out colour))
                {
                    colour = DiskVisuals.FileHueColour(colourByName.Count);
                    colourByName[file.Name] = colour;
                }
                fileLegendListBox.Items.Add(string.Format("{0,-9} T{1,2} S{2,2} ({3})",
                    file.Name, file.StartTrack, file.StartSector, file.SectorCount));
                fileLegendColours.Add(colour);
            }
        }

        private void fileLegendListBox_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= fileLegendListBox.Items.Count)
                return;
            e.DrawBackground();
            var swatch = new Rectangle(e.Bounds.Left + 2, e.Bounds.Top + (e.Bounds.Height - 10) / 2, 10, 10);
            using (var brush = new SolidBrush(fileLegendColours[e.Index]))
                e.Graphics.FillRectangle(brush, swatch);
            using (var pen = new Pen(Color.FromArgb(90, 90, 95)))
                e.Graphics.DrawRectangle(pen, swatch);
            using (var format = new StringFormat { LineAlignment = StringAlignment.Center })
                e.Graphics.DrawString(fileLegendListBox.Items[e.Index].ToString(), e.Font, Brushes.Black,
                    new RectangleF(swatch.Right + 4, e.Bounds.Top, e.Bounds.Width - swatch.Right - 6, e.Bounds.Height), format);
        }

        //A short hex taste of what was written, so the log shows the bytes and not just their
        //count: the first few of the buffer, then an ellipsis when there is more.
        private static string HexPreview(byte[] data)
        {
            if (data == null || data.Length == 0)
                return "";
            const int shown = 8;
            var text = new System.Text.StringBuilder(" :");
            for (int i = 0; i < data.Length && i < shown; i++)
                text.Append(" ").Append(data[i].ToString("X2"));
            if (data.Length > shown)
                text.Append("...");
            return text.ToString();
        }

        //The medium of a drive number, null when there is no machine or no drive behind it.
        private IMemoryAccessor MediumFor(int driveNumber)
        {
            var drive = Presenter == null ? null : Presenter.Drive;
            if (drive == null)
                return null;
            return driveNumber == 1 ? drive.Disk1 : drive.Disk0;
        }

        private void AppendLog(string line)
        {
            logLines.Add(line);
            while (logLines.Count > LogLineLimit)
                logLines.RemoveAt(0);
            lastActivityTicks = Environment.TickCount;
            lastCommandLabel.Text = line;
            if (!pauseCheckBox.Checked)
                AddLineToDisplay(line);
        }

        private void AddLineToDisplay(string line)
        {
            logListBox.Items.Add(line);
            //Keep the newest line in view unless the log has been scrolled back.
            if (logListBox.TopIndex >= logListBox.Items.Count - 3)
                logListBox.TopIndex = logListBox.Items.Count - 1;
        }

        private void pauseCheckBox_CheckedChanged(object sender, EventArgs e)
        {
            //Unpausing catches the display up to whatever the buffer held.
            if (!pauseCheckBox.Checked)
            {
                logListBox.Items.Clear();
                foreach (var line in logLines)
                    logListBox.Items.Add(line);
                if (logListBox.Items.Count > 0)
                    logListBox.TopIndex = logListBox.Items.Count - 1;
            }
        }

        private void clearLogButton_Click(object sender, EventArgs e)
        {
            logLines.Clear();
            logListBox.Items.Clear();
            lastCommandLabel.Text = "(no command yet)";
        }
    }
}