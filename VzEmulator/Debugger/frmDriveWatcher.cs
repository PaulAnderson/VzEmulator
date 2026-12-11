using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using VzEmulator.Peripherals;

namespace VzEmulator.Debugger
{
    //A picture of the drive while it works: the wheel is one track of the disk, the arm is
    //where the head is, the strip on the right is all forty tracks, and the log below is
    //what the drive has been told to do. Everything here is fed by the machine's own drive
    //events and by the live state on IDrive, so the picture tracks the emulation rather than
    //standing in for it.
    public partial class frmDriveWatcher : Form, IDriveWatcher
    {
        //The wheel turns at the display rate while the drive is busy, and stands still with
        //it, which is what a real drive does when nothing is asking it to move.
        const int Rpm = 300;
        const int PollIntervalMs = 40;
        const int SpinningTimeoutMs = 1500;
        const int LogLineLimit = 1000;

        internal MachinePresenter Presenter { get; set; }

        private readonly DiskSectorScanner scanner = new DiskSectorScanner();
        private readonly List<string> logLines = new List<string>();
        private readonly Timer animationTimer;
        private double rotationDegrees;
        private string displayedImageName;
        private IMemoryAccessor displayedMedia;
        private int lastActivityTicks;

        public frmDriveWatcher()
        {
            InitializeComponent();
            wheelPanel.Scanner = scanner;
            trackStrip.Scanner = scanner;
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
                    wheelPanel.Invalidate();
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
                    wheelPanel.Invalidate();
                    trackStrip.Invalidate();
                }

                var track = drive.CurrentHeadTrack;
                wheelPanel.CurrentTrack = track;
                trackStrip.CurrentTrack = track;
                wheelPanel.RotationDegrees = rotationDegrees;
                wheelPanel.HeadBytePosition = drive.HeadBytePosition;
                headTrackLabel.Text = track.ToString();
                driveLabel.Text = "D" + (drive.ActiveDriveNumber + 1);
            }

            spinLabel.Text = active ? "Spinning" : "Idle";
            spinLabel.ForeColor = active ? Color.Green : Color.DimGray;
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