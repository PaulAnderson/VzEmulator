using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using VzEmulator.Peripherals;

namespace VzEmulator.Debugger
{
    //A picture of the drive while it works: the platter is the disk's tracks as concentric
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
        //Parallel to fileLegendColours, one count per list entry: how many of the file's
        //claimed sectors do not verify. Non-zero marks the entry red, with the count.
        private readonly List<int> fileLegendDamaged = new List<int>();
        private readonly Timer animationTimer;
        private double rotationDegrees;
        private string displayedImageName;
        private IMemoryAccessor displayedMedia;
        private int lastActivityTicks;

        //The card that follows the pointer and the card a click pins in place: created the
        //first time either is needed, and kept thereafter so its content cache survives.
        private SectorHoverCard hoverCard;
        private SectorHoverCard pinnedCard;
        private VzBasicDetokenizer detokenizer;
        private bool detokenizerTried;

        //The files the file legend's entries stand for, one per entry and rebuilt with it,
        //so a double-click can map the entry back to the directory record whose chain
        //the program listing window follows. The listing window itself is made on the
        //first double-click and kept thereafter.
        private readonly List<DiskFile> legendFiles = new List<DiskFile>();
        private frmProgramListing programListing;

        //What the drive has been doing to each sector, for the two activity colour modes:
        //fed from the drive's own read and write events below, read by the rings live.
        private readonly SectorActivityTracker activityTracker = new SectorActivityTracker();

        public frmDriveWatcher()
        {
            InitializeComponent();
            ringView.Scanner = scanner;
            ringView.Activity = activityTracker;
            trackStrip.Scanner = scanner;
            fileLegendListBox.DrawMode = DrawMode.OwnerDrawFixed;
            fileLegendListBox.DrawItem += fileLegendListBox_DrawItem;
            fileLegendListBox.SelectedIndexChanged += FileLegendListBox_SelectedIndexChanged;
            fileLegendListBox.DoubleClick += FileLegendListBox_DoubleClick;
            //Setting the combos here fires their change handlers, which is what puts the
            //first colour and alignment modes onto the ring view.
            colourModeComboBox.SelectedIndex = 1;
            alignModeComboBox.SelectedIndex = 0;
            ringView.SectorClicked += RingView_SectorClicked;
            ringView.SectorHoverChanged += RingView_SectorHoverChanged;
            ringView.SectorHoverLeft += RingView_SectorHoverLeft;
            ringView.SectorRightClicked += RingView_SectorRightClicked;
            animationTimer = new Timer { Interval = PollIntervalMs };
            animationTimer.Tick += AnimationTimerTick;
            animationTimer.Start();
            FormClosed += (sender, e) =>
            {
                animationTimer.Dispose();
                if (hoverCard != null)
                    hoverCard.Dispose();
                if (pinnedCard != null)
                    pinnedCard.Dispose();
                if (programListing != null)
                    programListing.Dispose();
            };
        }

        //The keyword table behind the card's BASIC pane, read once from the ROM the machine
        //is running and kept for the window's life; a ROM that yields no table leaves the
        //card showing bytes rather than retrying on every hover.
        private void EnsureDetokenizer()
        {
            if (detokenizerTried)
                return;
            detokenizerTried = true;
            try
            {
                var romImage = Presenter != null && Presenter.Roms != null
                    ? Presenter.Roms.BuildImage(true)
                    : null;
                detokenizer = VzBasicDetokenizer.BuildFromRomImage(romImage);
            }
            catch (Exception)
            {
                //A ROM the slots refuse to assemble is no worse than none: BuildFromRomImage
                //falls back to its embedded table on a null image.
                detokenizer = VzBasicDetokenizer.BuildFromRomImage(null);
            }
        }

        //A card of either kind, made on first need, sharing the scanner, the detokeniser and
        //the slot-to-sector conversion that the rest of the window uses.
        private SectorHoverCard EnsureCard(bool pinned)
        {
            EnsureDetokenizer();
            return pinned
                ? (pinnedCard ?? (pinnedCard = new SectorHoverCard(true, scanner, detokenizer, SectorOfSlot)))
                : (hoverCard ?? (hoverCard = new SectorHoverCard(false, scanner, detokenizer, SectorOfSlot)));
        }

        //The pointer resting on a sector: the card shows what it holds beside the pointer.
        //A pinned card has its work to do - the click that pinned it meant it to stay - so
        //hovers are ignored until it is dismissed.
        private void RingView_SectorHoverChanged(object sender, SectorClickEventArgs e)
        {
            if (pinnedCard != null && pinnedCard.Visible)
                return;
            var card = EnsureCard(false);
            card.ShowHover(e.Track, e.Slot, ringView.PointToScreen(Cursor.Position));
        }

        private void RingView_SectorHoverLeft(object sender, EventArgs e)
        {
            if (hoverCard != null)
                hoverCard.Hide();
        }

        //Alt-tabbing away stands the hover card down with it: what the pointer left behind
        //on a sector is not worth a shadow on another window.
        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (hoverCard != null)
                hoverCard.Hide();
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
                    //The card names sectors of the disk that just left; whatever is mounted
                    //next earns a fresh reading.
                    if (hoverCard != null)
                        hoverCard.Hide();
                    scanner.Scan(MediumFor(changeData.DriveNumber));
                    //The counts belong to the disk that just left: stand everything cold
                    //for whatever is mounted next.
                    activityTracker.Resize(scanner.TrackCount, scanner.SectorsPerTrack);
                    AppendLog("MOUNT " + (changeData.ImageFileName ?? "(unnamed image)"));
                    break;
                case DriveStatusChangeType.Control:
                    AppendLog("SEEK T" + changeData.CurrentTrack);
                    break;
                case DriveStatusChangeType.DataRead:
                    AppendLog("READ T" + changeData.CurrentTrack
                        + (changeData.HeadBetweenTracks ? " (head between tracks)" : "")
                        + " S" + changeData.CurrentSector
                        + " @ 0x" + changeData.DataLocation.ToString("X4"));
                    RecordSectorActivity(true, changeData);
                    break;
                case DriveStatusChangeType.DataWrite:
                    AppendLog("WRITE T" + changeData.CurrentTrack
                        + " S" + changeData.CurrentSector
                        + " " + (changeData.bytesWritten == null ? 0 : changeData.bytesWritten.Length)
                        + " bytes @ 0x" + changeData.DataLocation.ToString("X4")
                        + HexPreview(changeData.bytesWritten));
                    RecordSectorActivity(false, changeData);
                    //What was written has changed the picture of that sector, so the
                    //representation refreshes as the emulator writes - unless the option
                    //below the log says to leave it be.
                    if (refreshOnWriteCheckBox.Checked)
                    {
                        scanner.Invalidate();
                        ringView.Invalidate();
                        trackStrip.Invalidate();
                        //A write can land on a sector a file claims, damaged or mended -
                        //the list's marks for that file follow.
                        UpdateFileLegend();
                    }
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
                    //A different medium underneath, whether swapped in or mounted by a
                    //change the event path missed: the activity counts start cold again.
                    activityTracker.Resize(scanner.TrackCount, scanner.SectorsPerTrack);
                    ringView.Invalidate();
                    trackStrip.Invalidate();
                    UpdateFileLegend();
                    UpdateRecordedRpmLabel();
                }

                var track = drive.CurrentHeadTrack;
                var between = drive.IsReadingBetweenTracks;
                var fraction = drive.HeadTrackFraction;
                ringView.CurrentTrack = track;
                trackStrip.CurrentTrack = track;
                ringView.RotationDegrees = rotationDegrees;
                ringView.HeadBytePosition = drive.HeadBytePosition;
                ringView.HeadBetweenTracks = between;
                ringView.HeadTrackFraction = fraction;
                //A head reading between two tracks shows the fractional track it sits
                //at, the way the hub does on the platter.
                headTrackLabel.Text = between
                    ? (track + fraction).ToString("0.##")
                    : track.ToString();
                driveLabel.Text = "D" + (drive.ActiveDriveNumber + 1);
            }

            //The glow is painted from the clock, not from events: while any sector's glow
            //is still fading - and the rings are in the mode that shows it - the platter
            //must keep being redrawn. Idle, the check is a few hundred compares and
            //nothing more.
            if (ringView.ColourMode == RingColourMode.ActivityGlow
                && activityTracker.HasRecentActivity(Environment.TickCount, SectorActivityTracker.GlowMs + 200))
                ringView.Invalidate();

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
                case 4:
                    ringView.ColourMode = RingColourMode.ActivityGlow;
                    break;
                case 5:
                    ringView.ColourMode = RingColourMode.CumulativeHeat;
                    break;
                default:
                    ringView.ColourMode = RingColourMode.DataDensity;
                    break;
            }
            UpdateFileLegend();
        }

        private void alignModeComboBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            switch (alignModeComboBox.SelectedIndex)
            {
                case 1:
                    ringView.AlignmentMode = RingAlignmentMode.PseudoAligned;
                    break;
                case 2:
                    ringView.AlignmentMode = RingAlignmentMode.OriginalPositions;
                    break;
                case 3:
                    ringView.AlignmentMode = RingAlignmentMode.PhysicalSkew;
                    break;
                default:
                    ringView.AlignmentMode = RingAlignmentMode.Aligned;
                    break;
            }
        }

        //Picking a file in the legend outlines the sectors it claims; clearing the pick, or
        //rebuilding the list, lifts the outline.
        private void FileLegendListBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            var index = fileLegendListBox.SelectedIndex;
            ringView.HighlightedFile = index >= 0 & index < scanner.Files.Count
                ? scanner.Files[index].Name : null;
        }

        //Double-clicking a legend entry opens the whole-program Basic listing of that
        //file: its chain followed from its directory record into one image, detokenised
        //whole rather than a sector at a time. The entry's file comes from the snapshot
        //legendFiles was rebuilt with, so the record the listing walks is the record the
        //entry was drawn from - including after the medium has moved on and the list is
        //being rebuilt again.
        private void FileLegendListBox_DoubleClick(object sender, EventArgs e)
        {
            var index = fileLegendListBox.SelectedIndex;
            if (index < 0 || index >= legendFiles.Count)
                return;
            EnsureDetokenizer();
            if (programListing == null)
                programListing = new frmProgramListing(scanner, detokenizer);
            programListing.ShowFile(legendFiles[index]);
            programListing.Show();
        }

        //Clicking a sector pins its card beside the pointer: the same reading the hover gave,
        //now scrollable and copyable, and dismissed by escape or by a click anywhere else.
        //Re-clicking a sector re-pins, so the first pinned card goes before the new one.
        private void RingView_SectorClicked(object sender, SectorClickEventArgs e)
        {
            if (pinnedCard != null)
            {
                //A click on the ring has already taken the activation - and with it the
                //card - away; a card still standing is the exception, and closes in turn.
                if (!pinnedCard.IsDisposed)
                    pinnedCard.Close();
                pinnedCard = null;
            }
            if (hoverCard != null)
                hoverCard.Hide();
            var card = EnsureCard(true);
            card.Pin(e.Track, e.Slot, ringView.PointToScreen(Cursor.Position));
        }

        //Right-clicking a sector opens its own 154 bytes - IDAM, data, checksum - in the
        //memory viewer, the way Debug -> Edit disk opens the whole medium.
        private void RingView_SectorRightClicked(object sender, SectorClickEventArgs e)
        {
            var medium = scanner.Medium;
            if (medium == null)
                return;
            var title = new System.Text.StringBuilder("T" + e.Track + " S" + SectorOfSlot(e.Slot));
            var state = scanner.StateOf(e.Track, e.Slot);
            var file = scanner.FileOf(e.Track, e.Slot);
            if (file != null)
                title.Append(" - ").Append(file);
            else if (state == SectorFillState.Written)
                title.Append(" - no file claims this data");
            new frmMemoryView(new SectorAccessor(medium, e.Track, e.Slot, scanner.TrackLength), title.ToString()).Show();
        }

        //A window onto one sector's slice of a track image, so the memory viewer shows the
        //sector and not the tracks around it. Writes go through to the medium, so an
        //edit here is an edit to the disk.
        private class SectorAccessor : IMemoryAccessor
        {
            private readonly IMemoryAccessor medium;
            private readonly int start;

            public SectorAccessor(IMemoryAccessor medium, int track, int slot, int trackLength)
            {
                this.medium = medium;
                start = track * trackLength + slot * DiskSectorScanner.SectorSlotLength;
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
            //The rebuild drops the list's selection, which would lift the rings' outline of
            //the picked file; put it back where it was so the pick survives a write or a
            //remount. Restoring fires the change handler, which re-sets the outline.
            var selectedIndex = fileLegendListBox.SelectedIndex;
            fileLegendListBox.Items.Clear();
            fileLegendColours.Clear();
            fileLegendDamaged.Clear();
            legendFiles.Clear();
            var index = colourModeComboBox.SelectedIndex;
            if (index != 2 & index != 3)
            {
                fileLegendListBox.Visible = false;
                return;
            }
            fileLegendListBox.Visible = true;

            //The scan is lazy - a new image or a write only marks it stale - so it is
            //forced to finish here, before the list is built from it: left to happen at
            //the first accessor inside the loop, the scan's rebuild of the file list
            //would clear the list mid-enumeration. The snapshot then keeps the walk
            //safe even if some other trigger still rebuilds it during the loop.
            if (scanner.TrackCount > 0)
                scanner.StateOf(0, 0);
            var claimed = scanner.Files.ToArray();

            if (claimed.Length == 0)
            {
                fileLegendListBox.Items.Add("(no CP/M-DOS directory)");
                fileLegendColours.Add(Color.FromArgb(120, 120, 128));
                return;
            }
            var colourByName = new Dictionary<string, Color>();
            foreach (var file in claimed)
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
                fileLegendDamaged.Add(scanner.DamagedSectorsOf(file.Name));
                legendFiles.Add(file);
            }
            if (selectedIndex >= 0 && selectedIndex < fileLegendListBox.Items.Count)
                fileLegendListBox.SelectedIndex = selectedIndex;
        }

        //A file whose claimed sectors do not all verify is drawn in the damage red with its
        //count as a [!n] badge after the entry: the file may well fail to load, and the
        //count says how many of its sectors are unreadable.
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
            var damaged = e.Index < fileLegendDamaged.Count ? fileLegendDamaged[e.Index] : 0;
            using (var red = damaged > 0 ? new SolidBrush(DiskVisuals.DamagedColour) : null)
            using (var format = new StringFormat { LineAlignment = StringAlignment.Center })
            {
                var text = fileLegendListBox.Items[e.Index].ToString();
                var textBrush = red ?? Brushes.Black;
                var textBounds = new RectangleF(swatch.Right + 4, e.Bounds.Top,
                    e.Bounds.Width - swatch.Right - 6, e.Bounds.Height);
                e.Graphics.DrawString(text, e.Font, textBrush, textBounds, format);
                if (damaged > 0)
                {
                    var width = e.Graphics.MeasureString(text, e.Font).Width;
                    e.Graphics.DrawString(string.Format(" [!{0}]", damaged), e.Font, textBrush,
                        new RectangleF(swatch.Right + 8 + width, e.Bounds.Top,
                            e.Bounds.Width - swatch.Right - width - 10, e.Bounds.Height), format);
                }
            }
        }

        //The speed of the drive that recorded this image, estimated from the gap the
        //formatter left behind: a drive spinning at this window's own reference rate lays its
        //sectors around the whole track, so a narrower arc of sectors than the whole
        //circle means the recording drive turned slower by the same proportion. Shown beside
        //the sector modes when the capture has positions to measure it from, and blank
        //otherwise - a converted flat image's sectors sit in their slots, as they should.
        private void UpdateRecordedRpmLabel()
        {
            var estimate = EstimateRecordedRpm();
            recordedRpmLabel.Text = estimate == null
                ? ""
                : string.Format("recorded at ~{0} rpm", (int)Math.Round(estimate.Value));
        }

        private double? EstimateRecordedRpm()
        {
            var flux = scanner.Medium as FluxDisk;
            if (flux == null)
                return null;
            var gapSum = 0.0;
            var measured = 0;
            for (int track = 0; track < scanner.TrackCount; track++)
            {
                var offsets = flux.SectorIdamOffsets(track);
                int bitCount = flux.RevolutionBitCount(track);
                if (offsets == null | bitCount <= 0)
                    continue;
                var angles = new List<double>();
                for (int sector = 0; sector < offsets.Length; sector++)
                    if (offsets[sector] >= 0)
                        angles.Add(offsets[sector] * 360.0 / bitCount);
                if (angles.Count < 2)
                    continue;
                angles.Sort();
                //The widest run of angles with no sector start in it: the white space the
                //formatter's last sector left before the first began again.
                var widest = 0.0;
                for (int i = 0; i < angles.Count; i++)
                {
                    var to = i == angles.Count - 1 ? angles[0] + 360 : angles[i + 1];
                    widest = Math.Max(widest, to - angles[i]);
                }
                gapSum += widest;
                measured++;
            }
            if (measured == 0)
                return null;
            return Rpm * (360 - gapSum / measured) / 360.0;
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

        //The logical sector number a physical slot holds, per the medium's interleave.
        private int SectorOfSlot(int slot)
        {
            var flux = scanner.Medium as FluxDisk;
            if (flux != null)
                return flux.SectorOfSlot(slot);
            var disk = scanner.Medium as Disk;
            if (disk != null)
                return disk.SectorOfSlot(slot);
            var order = Disk.KnownSectorOrder(scanner.SectorsPerTrack);
            return order[slot % order.Length];
        }

        //The physical slot a logical sector sits in, per the medium's interleave, with the
        //slots themselves scanned when the interleave does not know the sector - the scan
        //is what catches the sectors a learned interleave leaves out. -1 when the medium
        //holds no such sector at all.
        private int SlotOfSector(int logicalSector)
        {
            var flux = scanner.Medium as FluxDisk;
            if (flux != null)
            {
                var slot = flux.SlotOfSector(logicalSector);
                if (slot >= 0)
                    return slot;
            }
            var disk = scanner.Medium as Disk;
            if (disk != null)
            {
                var slot = disk.SlotOfSector(logicalSector);
                if (slot >= 0)
                    return slot;
            }
            for (int slot = 0; slot < scanner.SectorsPerTrack; slot++)
            {
                if (SectorOfSlot(slot) == logicalSector)
                    return slot;
            }
            return -1;
        }

        //The drive's read or write of a sector, tallied for the activity colour modes.
        //The read path's data location is the slot's own offset into the track, so the
        //slot falls out of the division; the write path's current sector is logical and
        //the interleave turns it back. Either way an event that names no sector the
        //medium knows is dropped rather than tallied against slot zero.
        private void RecordSectorActivity(bool isRead, DriveStatusChange changeData)
        {
            if (scanner.TrackCount <= 0 | scanner.SectorsPerTrack <= 0)
                return;
            int slot = -1;
            if (isRead && changeData.DataLocation >= 0)
            {
                slot = changeData.DataLocation / DiskSectorScanner.SectorSlotLength;
                if (slot >= scanner.SectorsPerTrack)
                    slot = -1;
            }
            if (slot < 0)
            {
                slot = SlotOfSector(changeData.CurrentSector);
                if (slot < 0)
                    return;
            }
            if (isRead)
                activityTracker.RecordRead(changeData.CurrentTrack, slot, Environment.TickCount);
            else
                activityTracker.RecordWrite(changeData.CurrentTrack, slot, Environment.TickCount);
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

        //Turning the disk's turning off stands the platter still and puts the rotation onto
        //the head's arm instead, so the drive still reads as at work.
        private void spinCheckBox_CheckedChanged(object sender, EventArgs e)
        {
            ringView.Spinning = spinCheckBox.Checked;
        }

        private void clearLogButton_Click(object sender, EventArgs e)
        {
            logLines.Clear();
            logListBox.Items.Clear();
            lastCommandLabel.Text = "(no command yet)";
        }
    }
}