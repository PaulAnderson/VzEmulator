using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using VzEmulator.Debugger;

namespace VzEmulator
{
    public partial class frmMain : Form, IMachineView
    {

        public MachinePresenter Presenter;
        private bool _isTrace;
        private const string QuickSaveFilename = "QuickSave1.img";
        private readonly int DefaultWidth = 816;
        private readonly int DefaultHeight = 731;

        //The detachable screen window (F99). frmMain owns its lifecycle: the video
        //surface and the stats overlay are re-parented into it on detach and back
        //here on dock, so the render pipeline never notices the move.
        private frmScreen screenForm;
        private int pictureBoxDockIndex = -1;
        private Point overlayDockLocation;
        private bool _isShuttingDown;

        Control IMachineView.RenderControl { get => pictureBox1; }

        //Whether the video surface currently lives in the detached window.
        public bool IsScreenDetached
        {
            get { return screenForm != null && !screenForm.IsDisposed && pictureBox1.Parent == screenForm; }
        }

        void IMachineView.UpdateMCStart(ushort value)
        {
            if (!txtMCStart.Focused)
            {
                txtMCStart.Text = $"0x{value:X}";
            }
        }

        void IMachineView.UpdateMcEnd(ushort value)
        {
            if (!txtMCEnd.Focused)
            {
                txtMCEnd.Text = string.Format("0x{0:X}", value);
            }
        }

        void IMachineView.UpdateStats(MachineStats stats)
        {
            if (showStatsToolStripMenuItem.Checked)
            {
                overlayPanel1.TextElements.Add(("IPS", stats.InstructionsPerSecond.ToString()));
                //format CLK as decimal with 2 decimal places

                string actualClockSpeedMhz = $"{(stats.ClockCyclesPerSecond / 1_000_000m):0.00}Mhz";
                overlayPanel1.TextElements.Add(("CLK", actualClockSpeedMhz));
                overlayPanel1.TextElements.Add(("FPS", stats.FramesPerSecond.ToString()));
                if (overlayPanel1.TextElements.Count > 3)
                {
                    overlayPanel1.TextElements.RemoveRange(0, 3);
                }
            }
        }
        void IMachineView.RenderComplete()
        {
            //The main display has been rendered/painted so paint the overlay too
            if (showStatsToolStripMenuItem.Checked)
                overlayPanel1.Invalidate();
        }
        public frmMain()
        {
            InitializeComponent();
            EnableFileDrop();
            //Double-clicking the video detaches it; double-clicking the detached
            //window's video docks it again. Wired here rather than in the designer
            //to keep designer churn down.
            pictureBox1.DoubleClick += PictureBox1_DoubleClick;
        }

        private void frmMain_Load(object sender, EventArgs e)
        {
            //todo remember previous
            Width = DefaultWidth;
            Height = DefaultHeight;

            foreach (Control ctrl in pnlTop.Controls)
            {
                ctrl.PreviewKeyDown += Button_PreviewKeyDown;
            }

            toolStripStatusLabel1.Text = "";
            toolStripStatusLabel2.Text = "";

            //The menu reflects the persisted preferences, and the closing prompt is
            //subscribed here rather than in the designer to keep designer churn down.
            autosaveDiskWritesToolStripMenuItem.Checked = EmulatorSettings.AutosaveDisks;
            validateDisksOnMountToolStripMenuItem.Checked = EmulatorSettings.ValidateDisksOnMount;
            logSectorChangesToolStripMenuItem.Checked = EmulatorSettings.LogSectorChanges;

            //The RS-232 checkbox mirrors the persisted setting, and peer connect/
            //disconnect notices arrive on transport threads, so they are marshalled
            //here before they reach the status line.
            virtualRs232ToolStripMenuItem.Checked = EmulatorSettings.Rs232Enabled;
            Presenter.Rs232PeerStatus += message =>
            {
                if (IsDisposed) return;
                if (InvokeRequired) BeginInvoke(new Action<string>(Toast), message);
                else Toast(message);
            };
            if (virtualRs232ToolStripMenuItem.Checked)
                ApplyRs232Toggle();

            vncServerToolStripMenuItem.Checked = EmulatorSettings.VncEnabled;
            Presenter.VncClientConnected += description => OnVncThreadSafe(() =>
            {
                toolStripStatusLabel2.Text = "VNC client: " + description;
                Toast("VNC client connected from " + description);
            });
            Presenter.VncClientDisconnected += () => OnVncThreadSafe(() =>
            {
                toolStripStatusLabel2.Text = "";
                Toast("VNC client disconnected");
            });
            if (vncServerToolStripMenuItem.Checked)
                ApplyVncToggle();

            FormClosing += frmMain_FormClosing;

            var statusUpdater = new StatusUpdater(toolStripStatusLabel1);
            Presenter.AttachDriveWatcher(statusUpdater);

            //The screen menu starts in the docked state; nothing persists between runs.
            UpdateScreenMenuState();

            StartEmulation();
        }

        private void autosaveDiskWritesToolStripMenuItem_Click(object sender, EventArgs e)
        {
            EmulatorSettings.AutosaveDisks = autosaveDiskWritesToolStripMenuItem.Checked;
            //Affects every mounted image that has a file to write back to; one mounted
            //without a file is simply skipped.
            Presenter.SetAutosave(autosaveDiskWritesToolStripMenuItem.Checked);
            Toast(autosaveDiskWritesToolStripMenuItem.Checked ? "Autosave enabled: sector writes go back to each disk's file" : "Autosave disabled: disks are saved by hand");
        }

        private void validateDisksOnMountToolStripMenuItem_Click(object sender, EventArgs e)
        {
            EmulatorSettings.ValidateDisksOnMount = validateDisksOnMountToolStripMenuItem.Checked;
            Toast(validateDisksOnMountToolStripMenuItem.Checked ? "Disks are checked before they mount" : "Disks mount without being checked");
        }

        //Check a disk image file without mounting it 
        private void validateDiskImageToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var openDlg = new OpenFileDialog() { AddExtension = true, DefaultExt = "dsk", Filter = "Disk and flux images (*.dsk, *.scp)|*.dsk;*.scp" };
            if (openDlg.ShowDialog() != DialogResult.OK)
            {
                return;
            }
            try
            {
                toolStripStatusLabel1.Text = Presenter.ValidateDiskImage(openDlg.FileName);
            }
            catch (Exception ex)
            {
                Toast(ex.Message);
            }
        }

        //The RS-232 menu toggle's whole job: persist the checkbox, arm or disarm the
        //link, and say in one line what happened. A link that could not be armed (a
        //port that is already taken) leaves the checkbox off, so changing the port
        //setting and toggling again is a retry.
        private void ApplyRs232Toggle()
        {
            var enabled = virtualRs232ToolStripMenuItem.Checked;
            EmulatorSettings.Rs232Enabled = enabled;
            Toast(Presenter.SetRs232Enabled(enabled));
            virtualRs232ToolStripMenuItem.Checked = Presenter.Rs232Armed;
        }

        private void virtualRs232ToolStripMenuItem_Click(object sender, EventArgs e)
        {
            ApplyRs232Toggle();
        }

        private void ApplyVncToggle()
        {
            var enabled = vncServerToolStripMenuItem.Checked;
            EmulatorSettings.VncEnabled = enabled;
            if (!Presenter.SetVncEnabled(enabled))
            {
                vncServerToolStripMenuItem.Checked = false;
                Toast($"Could not start the VNC server on {EmulatorSettings.VncBind}:{EmulatorSettings.VncPort}");
                return;
            }
            Toast(enabled ? $"VNC server listening on {EmulatorSettings.VncBind}:{EmulatorSettings.VncPort}" : "VNC server stopped");
        }

        private void vncServerToolStripMenuItem_Click(object sender, EventArgs e)
        {
            ApplyVncToggle();
        }

        private void OnVncThreadSafe(Action action)
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (InvokeRequired) BeginInvoke(action);
            else action();
        }

        private void logSectorChangesToolStripMenuItem_Click(object sender, EventArgs e)
        {
            EmulatorSettings.LogSectorChanges = logSectorChangesToolStripMenuItem.Checked;
            Toast(logSectorChangesToolStripMenuItem.Checked ? "Sector change logging on" : "Sector change logging off");
        }

        private void chooseSectorLogFileToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var dlg = new SaveFileDialog() { AddExtension = true, DefaultExt = "log", Filter = "Log files (*.log)|*.log|All files (*.*)|*.*" };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            EmulatorSettings.SectorLogPath = dlg.FileName;
            Toast($"Sector changes will be logged to {dlg.FileName}");
        }

        //An unsaved disk is lost without a word unless the user says otherwise: before the
        //window closes, every dirty drive gets its question. A drive with a file of its own
        //is offered a save back to it; a drive without one gets a Save as. A save the user
        //declines or that fails cancels the close rather than quietly losing the disk.
        private void frmMain_FormClosing(object sender, FormClosingEventArgs e)
        {
            for (var driveNo = 1; driveNo <= 2; driveNo++)
            {
                if (!Presenter.HasUnsavedChanges(driveNo)) continue;

                var fileName = Presenter.ImageFileName(driveNo);
                var question = $"Drive {driveNo} has changes that are not on disk yet.";
                if (fileName != null)
                    question += $"\n\nSave them to {Path.GetFileName(fileName)}?";
                var answer = MessageBox.Show(
                    this,
                    question,
                    "Unsaved disk changes",
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Warning);
                if (answer == DialogResult.Cancel)
                {
                    e.Cancel = true;
                    return;
                }
                if (answer != DialogResult.Yes) continue; //discard: the other drive still gets its say

                try
                {
                    if (fileName == null)
                    {
                        var saveDlg = new SaveFileDialog()
                        {
                            AddExtension = true,
                            DefaultExt = "dsk",
                            Filter = "Disk images (*.dsk)|*.dsk",
                            FileName = $"Disk {driveNo} image.dsk"
                        };
                        if (saveDlg.ShowDialog(this) != DialogResult.OK)
                        {
                            e.Cancel = true;
                            return;
                        }
                        fileName = saveDlg.FileName;
                    }
                    Presenter.SaveDiskImage(fileName, driveNo);
                }
                catch (Exception ex)
                {
                    Toast($"Could not save disk in drive {driveNo}: {ex.Message}");
                    e.Cancel = true;
                    return;
                }
            }

            //The close was not cancelled: the detached screen window, if any, must die
            //while this form's handle still exists, and must not try to re-dock into a
            //form that is on its way out - hence the flag.
            _isShuttingDown = true;
            if (screenForm != null && !screenForm.IsDisposed)
                screenForm.Close();

            //The close was not cancelled: take the RS-232 link and the VNC server
            //down before the form goes, so no transport thread outlives the form it
            //reports to.
            Presenter.ShutdownRs232();
            Presenter.ShutdownVnc();
        }

        private void Form1_KeyDown(object sender, KeyEventArgs e)
        {
            //Alt+Enter works from this window too while the detached screen is
            //full-screened, so the shortcut does not depend on which window happens
            //to hold the focus (the screen's own handler covers the other case).
            if (e.Alt && e.KeyCode == Keys.Enter
                && screenForm != null && !screenForm.IsDisposed && screenForm.IsFullscreen)
            {
                e.Handled = true;
                screenForm.ToggleFullscreen();
                return;
            }

            e.Handled = true;
            Presenter.KeyDown(e.KeyValue, e.KeyData);
        }
        private void frmMain_KeyUp(object sender, KeyEventArgs e)
        {
            Presenter.KeyUp(e.KeyCode ^ e.KeyData);
            e.Handled = true;
        }

        //--- Detachable screen window (F99) ---------------------------------------
        //
        //Detaching re-parents pictureBox1 (and the stats overlay) into a new
        //frmScreen. The render pipeline is bound to the control instance, not to this
        //form - FormsGraphicsPainter subscribes pictureBox1.Paint once and the
        //renderer scales off whatever client size the current parent gives - so none
        //of it needs to know the surface moved. WinForms keeps the control's event
        //handlers (including the drag-drop ones) across a re-parent.

        private void DetachScreen()
        {
            if (IsScreenDetached) return;

            //Remember where everything sits so docking can put it back exactly.
            pictureBoxDockIndex = Controls.GetChildIndex(pictureBox1);
            overlayDockLocation = overlayPanel1.Location;

            screenForm = new frmScreen(this, Presenter);

            //Removal order matters: the picture box leaves before the overlay so that
            //docking can re-add them in the opposite order and restore the collection's
            //exact original relative order. Dock layout claims space in reverse z-order,
            //so restoring only the picture box's index is not enough - if the tool strip
            //ends up behind the fill box, the Fill control eats its band and the video
            //ends up painted over the top chrome.
            Controls.Remove(pictureBox1);
            screenForm.Controls.Add(pictureBox1);
            pictureBox1.Dock = DockStyle.Fill;
            //A child control does not inherit the form's ContextMenuStrip, so the
            //right-click menu is hung on the picture box for the duration of the ride.
            pictureBox1.ContextMenuStrip = screenForm.ContextMenuStrip;

            //The overlay rides along, frontmost over the video, tucked top-right so it
            //follows resizes of either window.
            Controls.Remove(overlayPanel1);
            screenForm.Controls.Add(overlayPanel1);
            screenForm.Controls.SetChildIndex(overlayPanel1, 0);
            overlayPanel1.Location = new Point(screenForm.ClientSize.Width - overlayPanel1.Width - 8, 8);
            overlayPanel1.Anchor = AnchorStyles.Top | AnchorStyles.Right;

            screenForm.Show();
            UpdateScreenMenuState();
        }

        //Put the video surface back home, then close the detached window. Called by
        //the menu, the context menu and the window's own closing sequence.
        public void DockDetachedScreen()
        {
            if (!IsScreenDetached) return;
            OnScreenFormClosing();
            //DockDetachedScreen's own re-dock has now happened, so the closing
            //handler's guard makes this a no-op - no recursion.
            if (screenForm != null && !screenForm.IsDisposed)
                screenForm.Close();
        }

        //Move the surface and overlay from the detached window back to exact
        //positions in this one. Runs when the detached window is closing, from
        //whatever end: its X button, a dock request, or the exit sequence (where the
        //shutdown flag makes this a no-op and the surface simply goes with us).
        internal void OnScreenFormClosing()
        {
            if (_isShuttingDown) return;
            if (screenForm == null || pictureBox1.Parent != screenForm) return;

            //The overlay goes home first, the picture box second: added in this order
            //and then indexed, the collection comes back exactly as it was before the
            //detach, top chrome included (see DetachScreen for why the order matters).
            screenForm.Controls.Remove(overlayPanel1);
            Controls.Add(overlayPanel1);
            Controls.SetChildIndex(overlayPanel1, 0);
            overlayPanel1.Location = overlayDockLocation;

            screenForm.Controls.Remove(pictureBox1);
            pictureBox1.ContextMenuStrip = null;
            Controls.Add(pictureBox1);
            Controls.SetChildIndex(pictureBox1, pictureBoxDockIndex);
            pictureBox1.Dock = DockStyle.Fill;

            screenForm = null;
            UpdateScreenMenuState();
        }

        private void UpdateScreenMenuState()
        {
            var detached = IsScreenDetached;
            detachScreenToolStripMenuItem.Text = detached ? "Dock screen" : "Detach screen";
            detachScreenToolStripMenuItem.Checked = detached;
            fullscreenScreenToolStripMenuItem.Enabled = detached;
        }

        private void detachScreenToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (IsScreenDetached) DockDetachedScreen();
            else DetachScreen();
        }

        private void PictureBox1_DoubleClick(object sender, EventArgs e)
        {
            if (IsScreenDetached) DockDetachedScreen();
            else DetachScreen();
        }

        private void fullscreenScreenToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (!IsScreenDetached) DetachScreen();
            if (screenForm == null) return;
            screenForm.ToggleFullscreen();
            //This menu click comes from this window, so it starts with this window
            //holding the focus - hand the keyboard to the screen, or its Alt+Enter
            //would go nowhere.
            if (screenForm.IsFullscreen)
                screenForm.Activate();
        }

        private void Button_PreviewKeyDown(object sender, PreviewKeyDownEventArgs e)
        {
            e.IsInputKey = true;
        }

        private void txtMCStart_Validating(object sender, System.ComponentModel.CancelEventArgs e)
        {
            e.Cancel = ValidateDebugTextbox(sender as Control);
        }

        private void txtMCEnd_Validating(object sender, System.ComponentModel.CancelEventArgs e)
        {
            e.Cancel = ValidateDebugTextbox(sender as Control);
        }

        private bool ValidateDebugTextbox(Control ctrl)
        {
            if (ctrl != null)
            {
                try
                {
                    MemUtils.StringToUShort(ctrl.Text);
                }
                catch (Exception)
                {
                    return true;
                }
            }
            return false;
        }

        private void txtMCStart_Leave(object sender, EventArgs e)
        {
            var value = MemUtils.StringToUShort(txtMCStart.Text);
            Presenter.StartMcProgram = value;
        }

        private void txtMCEnd_Leave(object sender, EventArgs e)
        {
            Presenter.EndMCProgram = MemUtils.StringToUShort(txtMCEnd.Text);
        }
        
        private void btnQuickSave_Click(object sender, EventArgs e)
        {
            Presenter.SaveImage(QuickSaveFilename);
        }

        private void btnQuickLoad_Click(object sender, EventArgs e)
        {
            try
            {
                Presenter.LoadImage(QuickSaveFilename);
            } catch (Exception ex)
            {
                Toast(ex.Message);
            }
         }

        private void Toast(string message)
        {
            toolStripStatusLabel1.Text = message;
        }

        private void startToolStripMenuItem_Click(object sender, EventArgs e)
        {
            StartEmulation();
        }

        private void StartEmulation()
        {
            Presenter.SoundEnabled = soundEnabledToolStripMenuItem.Checked;

            Presenter.Start();

            if (startToolStripMenuItem.Text == "Reset")
            {
                toolStripStatusLabel1.Text = "Emulation Reset";
            } else
            {
                toolStripStatusLabel1.Text = "Emulation started";
            }

            startToolStripMenuItem.Text = "Reset";
            pauseToolStripMenuItem.Enabled = true;
            unPauseToolStripMenuItem.Enabled = true;
        }

        private void pauseToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.Pause();
            toolStripStatusLabel1.Text = "Emulation paused";
        }

        private void unPauseToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.UnPause();
            toolStripStatusLabel1.Text = "Emulation resumed";
        }

        private void execMachinecodeProgramToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.JumpToUsrExec();
        }

        private void openDiskImageToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenDiskImage(1);
        }

        private void openDiskImageInDrive2ToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenDiskImage(2);
        }

        //The mount itself reports what happened in a line - whether the image will
        //autosave to its own file now or must be saved by hand - so the status bar just
        //carries whatever it said.
        private void OpenDiskImage(int driveNo)
        {
            var openFileDialog = new OpenFileDialog();
            if (openFileDialog.ShowDialog() != DialogResult.OK) return;

            MountDiskImage(openFileDialog.FileName, driveNo);
        }

        private void MountDiskImage(string path, int driveNo)
        {
            var status = Presenter.LoadDiskImage(path, driveNo);
            if (status != null)
            {
                toolStripStatusLabel1.Text = status;
                //A null status means the user called off an import, so there is
                //nothing to remember; remember which drive it went into.
                EmulatorSettings.AddRecentFile(path, EmulatorSettings.RecentFileKind.Disk, driveNo);
            }
        }

        private void saveDiskImageToolStripMenuItem_Click(object sender, EventArgs e)
        {
            SaveDiskImage(1);
        }

        private void saveDiskImageInDrive2ToolStripMenuItem_Click(object sender, EventArgs e)
        {
            SaveDiskImage(2);
        }

        private void SaveDiskImage(int driveNo)
        {
            var saveFileDialog = new SaveFileDialog();
            if (saveFileDialog.ShowDialog() == DialogResult.OK)
            {
                Presenter.SaveDiskImage(saveFileDialog.FileName, driveNo);
                var fileName = Path.GetFileName(saveFileDialog.FileName);
                var status = $"Saved Disk image {fileName} in drive {driveNo}";
                //The save hands the medium its autosave target, so say so - the same
                //promise the message on opening a file makes.
                if (Presenter.Drive.IsAutosaveArmed(driveNo - 1))
                    status += ". Autosave is on - completed sector writes go straight back to the file.";
                toolStripStatusLabel1.Text = status;
            }
        }

        private void mountFolderAsDiskInDrive1ToolStripMenuItem_Click(object sender, EventArgs e)
        {
            MountFolderAsDisk(1);
        }

        private void mountFolderAsDiskInDrive2ToolStripMenuItem_Click(object sender, EventArgs e)
        {
            MountFolderAsDisk(2);
        }

        private void MountFolderAsDisk(int driveNo)
        {
            var fbd = new FolderBrowserDialog();
            if (fbd.ShowDialog(this) != DialogResult.OK) return;

            var mount = Presenter.MountFolderAsDisk(fbd.SelectedPath, driveNo);
            toolStripStatusLabel1.Text = $"Mounted {mount.Mounted.Count} file(s) from {fbd.SelectedPath} as a disk image in drive {driveNo}";
            var summary = $"{mount.Mounted.Count} file(s) mounted.";
            if (mount.Skipped.Count > 0)
                summary += "\n\nNot mounted:\n" + string.Join("\n", mount.Skipped);
            MessageBox.Show(this, summary, "Mount Folder as Disk");
        }

        private void reformatDiskSectorsToolStripMenuItem_Click(object sender, EventArgs e)
        {
            ReformatAndSave(1);
        }

        private void reformatDiskSectorsInDrive2ToolStripMenuItem_Click(object sender, EventArgs e)
        {
            ReformatAndSave(2);
        }

        private void ReformatAndSave(int driveNo)
        {
            //convert disk to standard track length, write sector data with regenerated headers
            var saveFileDialog = new SaveFileDialog();
            if (saveFileDialog.ShowDialog() == DialogResult.OK)
            {
                Presenter.SaveDiskImage(saveFileDialog.FileName, driveNo, reFormat: true);
                var fileName = Path.GetFileName(saveFileDialog.FileName);
                var status = $"Saved {fileName} in stardard sector format";
                //A reformat-save arms autosave just like a plain save does.
                if (Presenter.Drive.IsAutosaveArmed(driveNo - 1))
                    status += ". Autosave is on - completed sector writes go straight back to the file.";
                toolStripStatusLabel1.Text = status;
            }
        }

        private void convertDiskImageToolStripMenuItem_Click(object sender, EventArgs e)
        {
            ConvertDiskImage(writePartial: false);
        }

        private void convertDiskImagePartialToolStripMenuItem_Click(object sender, EventArgs e)
        {
            //The same conversion, for a capture that is not a complete disk: the sectors that
            //were found are written and what was dropped is listed.
            ConvertDiskImage(writePartial: true);
        }

        private void ConvertDiskImage(bool writePartial)
        {
            //A flux capture and a disk image describe the same disk, so either can be written
            //from the other; the direction is read from the file chosen.
            var openDlg = new OpenFileDialog() { AddExtension = true, DefaultExt = "dsk", Filter = "Disk and flux images (*.dsk, *.scp)|*.dsk;*.scp" };
            if (openDlg.ShowDialog() != DialogResult.OK)
            {
                return;
            }
            var saveDlg = new SaveFileDialog() { AddExtension = true, DefaultExt = "dsk", Filter = "Disk and flux images (*.dsk, *.scp)|*.dsk;*.scp" };
            if (saveDlg.ShowDialog() != DialogResult.OK)
            {
                return;
            }

            var side = 0;
            if (Presenter.DiskSidesPresent(openDlg.FileName) > 1)
            {
                //A capture taken with both heads holds two surfaces, and a disk image has one.
                //A two-sided capture holds two surfaces; a disk image holds one.
                side = MessageBox.Show(
                    text: "This capture holds both sides of the disk. Keep side 0? Choose No to keep side 1 instead.",
                    caption: "Two-sided capture",
                    buttons: MessageBoxButtons.YesNo,
                    icon: MessageBoxIcon.Question) == DialogResult.Yes ? 0 : 1;
            }

            try
            {
                toolStripStatusLabel1.Text = Presenter.ConvertDiskImage(openDlg.FileName, saveDlg.FileName, writePartial, side);
            }
            catch (Exception ex)
            {
                Toast(ex.Message);
            }
        }

        private void extractVzProgramsToolStripMenuItem_Click(object sender, EventArgs e)
        {
            //The same programs a disk holds, read back the way disktools/vzdsk2vz.py does:
            //every directory entry becomes a .vz file with a standard header.
            var openDlg = new OpenFileDialog() { AddExtension = true, DefaultExt = "dsk", Filter = "Disk and flux images (*.dsk, *.scp)|*.dsk;*.scp" };
            if (openDlg.ShowDialog() != DialogResult.OK)
            {
                return;
            }
            var folderDlg = new FolderBrowserDialog();
            if (folderDlg.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            var side = 0;
            if (Presenter.DiskSidesPresent(openDlg.FileName) > 1)
            {
                side = MessageBox.Show(
                    text: "This capture holds both sides of the disk. Keep side 0? Choose No to keep side 1 instead.",
                    caption: "Two-sided capture",
                    buttons: MessageBoxButtons.YesNo,
                    icon: MessageBoxIcon.Question) == DialogResult.Yes ? 0 : 1;
            }

            try
            {
                toolStripStatusLabel1.Text = Presenter.ExtractVzPrograms(openDlg.FileName, folderDlg.SelectedPath, side);
            }
            catch (Exception ex)
            {
                Toast(ex.Message);
            }
        }

        private void reinterleaveDiskImageToolStripMenuItem_Click(object sender, EventArgs e)
        {
            //The standalone re-interleave: an existing image, flat or stock, rearranged so
            //each track's slot k holds the sector the chosen order names. The form picks
            //the file, the order and the output itself.
            using (var form = new frmReinterleaveDiskImage())
            {
                form.ShowDialog(this);
            }
        }

        private void browseDiskImageToolStripMenuItem_Click(object sender, EventArgs e)
        {
            //Browse and edit a disk image file: preview files, extract them, add and remove
            //programs. The browser opens in file mode, where SaveAs writes the image back out.
            var openDlg = new OpenFileDialog() { AddExtension = true, DefaultExt = "dsk", Filter = "Disk and flux images (*.dsk, *.scp)|*.dsk;*.scp" };
            if (openDlg.ShowDialog() != DialogResult.OK)
            {
                return;
            }

            var side = 0;
            if (Presenter.DiskSidesPresent(openDlg.FileName) > 1)
            {
                side = MessageBox.Show(
                    text: "This capture holds both sides of the disk. Keep side 0? Choose No to keep side 1 instead.",
                    caption: "Two-sided capture",
                    buttons: MessageBoxButtons.YesNo,
                    icon: MessageBoxIcon.Question) == DialogResult.Yes ? 0 : 1;
            }

            try
            {
                Presenter.OpenDiskBrowser(openDlg.FileName, side);
            }
            catch (Exception ex)
            {
                Toast(ex.Message);
            }
        }

        private void browseDrive1ToolStripMenuItem_Click(object sender, EventArgs e)
        {
            //Browse the disk mounted in drive 1. Changes commit immediately to the medium.
            try
            {
                Presenter.ShowDiskBrowser(1);
            }
            catch (Exception ex)
            {
                Toast(ex.Message);
            }
        }

        private void browseDrive2ToolStripMenuItem_Click(object sender, EventArgs e)
        {
            //Browse the disk mounted in drive 2. Changes commit immediately to the medium.
            try
            {
                Presenter.ShowDiskBrowser(2);
            }
            catch (Exception ex)
            {
                Toast(ex.Message);
            }
        }

        private void openMemoryImageToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var dlg = new OpenFileDialog();
            if (dlg.ShowDialog() == DialogResult.OK)
            {
                Presenter.LoadImage(dlg.FileName);
                var fileName = Path.GetFileName(dlg.FileName);
                toolStripStatusLabel1.Text = $"Opened memory image {fileName} ";
                EmulatorSettings.AddRecentFile(dlg.FileName, EmulatorSettings.RecentFileKind.Image, 0);
            }
        }

        private void saveMemoryImageToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var dlg = new SaveFileDialog();
            if (dlg.ShowDialog() == DialogResult.OK)
            {
                Presenter.SaveImage(dlg.FileName);
                var fileName = Path.GetFileName(dlg.FileName);
                toolStripStatusLabel1.Text = $"Saved memory image {fileName} ";
            }
        }

        private void openvzFileToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var dlg = new OpenFileDialog();
            if (dlg.ShowDialog() == DialogResult.OK)
            {
                OpenVzProgram(dlg.FileName);
            }
        }

        private void OpenVzProgram(string path)
        {
            var addressRange = Presenter.LoadFile(path);
            txtMCStart.Text = $"{addressRange.Start:X4}";
            txtMCEnd.Text = $"{addressRange.End:X4}";
            pictureBox1.Focus();

            //((IMachineView)this).UpdateMCStart(addressRange.Start);
            //((IMachineView)this).UpdateMcEnd(addressRange.End);

            var fileName = Path.GetFileName(path);
            toolStripStatusLabel1.Text = $"Opened program {fileName} ";
            EmulatorSettings.AddRecentFile(path, EmulatorSettings.RecentFileKind.Vz, 0);
        }

        //The File -> Recent Files submenu is rebuilt every time it opens, so a file
        //deleted since the last open has vanished by the time it is seen.
        private void recentFilesToolStripMenuItem_DropDownOpening(object sender, EventArgs e)
        {
            recentFilesToolStripMenuItem.DropDownItems.Clear();
            var files = EmulatorSettings.GetRecentFiles();
            foreach (var file in files)
            {
                var item = new ToolStripMenuItem(Path.GetFileName(file.Path))
                {
                    ToolTipText = file.Path,
                    Tag = file
                };
                item.Click += recentFileItem_Click;
                recentFilesToolStripMenuItem.DropDownItems.Add(item);
            }

            var clear = new ToolStripMenuItem("Clear Recent") { Enabled = files.Count > 0 };
            clear.Click += delegate { EmulatorSettings.ClearRecentFiles(); };
            recentFilesToolStripMenuItem.DropDownItems.Add(clear);
        }

        private void recentFileItem_Click(object sender, EventArgs e)
        {
            var entry = (EmulatorSettings.RecentFileEntry)((ToolStripMenuItem)sender).Tag;
            OpenRecentFile(entry);
        }

        //Replay a remembered open: the same action the file was opened with - the
        //drive it mounted in, the program loaded, the ROM slot preset.
        private void OpenRecentFile(EmulatorSettings.RecentFileEntry entry)
        {
            try
            {
                switch (entry.Kind)
                {
                    case EmulatorSettings.RecentFileKind.Disk:
                        MountDiskImage(entry.Path, entry.Context);
                        break;
                    case EmulatorSettings.RecentFileKind.Vz:
                        OpenVzProgram(entry.Path);
                        break;
                    case EmulatorSettings.RecentFileKind.Image:
                        Presenter.LoadImage(entry.Path);
                        toolStripStatusLabel1.Text = $"Opened memory image {Path.GetFileName(entry.Path)} ";
                        EmulatorSettings.AddRecentFile(entry.Path, EmulatorSettings.RecentFileKind.Image, 0);
                        break;
                    case EmulatorSettings.RecentFileKind.Rom:
                        ShowRomSlots(entry.Context, entry.Path);
                        break;
                }
            }
            catch (Exception ex)
            {
                //The file may have moved or gone away since it was remembered.
                Toast(ex.Message);
            }
        }

        //Drag a file onto the window to open it. WinForms drag events do not bubble: the
        //control the cursor is over receives them, so every control in the tree - the
        //screen, the toolbar, the status strip - has to accept drops itself and route
        //them to the shared handlers below.
        private void EnableFileDrop()
        {
            foreach (var control in AllControls(this))
            {
                control.AllowDrop = true;
                control.DragEnter += FileDragEnter;
                control.DragDrop += FileDragDrop;
            }
        }

        private static IEnumerable<Control> AllControls(Control parent)
        {
            yield return parent;
            foreach (Control child in parent.Controls)
                foreach (var descendant in AllControls(child))
                    yield return descendant;
        }

        private static bool IsSupportedDropPath(string path)
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
            return extension == ".vz" || extension == ".dsk" || extension == ".scp";
        }

        private static bool IsSingleSupportedDrop(IDataObject data)
        {
            if (data == null || !data.GetDataPresent(DataFormats.FileDrop)) return false;

            var files = data.GetData(DataFormats.FileDrop) as string[];
            return files != null && files.Length == 1 && IsSupportedDropPath(files[0]);
        }

        private void FileDragEnter(object sender, DragEventArgs e)
        {
            e.Effect = IsSingleSupportedDrop(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
        }

        private void FileDragDrop(object sender, DragEventArgs e)
        {
            if (!IsSingleSupportedDrop(e.Data)) return;

            var path = ((string[])e.Data.GetData(DataFormats.FileDrop))[0];
            var extension = Path.GetExtension(path).ToLowerInvariant();
            try
            {
                if (extension == ".vz")
                {
                    //A bad .vz - wrong header, unreadable file - throws here, where the
                    //menu path would have let the exception reach the message loop.
                    OpenVzProgram(path);
                }
                else
                {
                    //LoadDiskImage sniffs .scp captures itself and asks its own questions
                    //about non-standard images; drive 1 matches the plain menu item.
                    MountDiskImage(path, 1);
                }
            }
            catch (Exception ex)
            {
                Toast(ex.Message);
            }
        }
        private void showBasicEditorToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.ShowBasicEditor();
        }
        private void showBasicDebuggerToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.ShowBasicDebugger();
        }
        private void saveBasicProgramToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var dlg = new SaveFileDialog();
            if (dlg.ShowDialog() == DialogResult.OK)
            {
                Presenter.SaveBasicFile(dlg.FileName);

                var fileName = Path.GetFileName(dlg.FileName);
                toolStripStatusLabel1.Text = $"Saved basic program {fileName} ";
            }
        }

        private void saveMachinecodeProgramToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var dlg = new SaveFileDialog();
            if (dlg.ShowDialog() == DialogResult.OK)
            {
                Presenter.SaveMcFile(dlg.FileName);

                var fileName = Path.GetFileName(dlg.FileName);
                toolStripStatusLabel1.Text = $"Saved MC program {fileName} ";
            }
        }

        private void traceToolStripMenuItem_Click(object sender, EventArgs e)
        {
            _isTrace = !_isTrace;
            Presenter.EnableTrace(_isTrace);
        }

        private void showExecutionProfileToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.ShowExecutionProfile();
        }

        private void resetExecutionProfileToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.ResetExecutionProfile();
        }

        private void showMachineCodeToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.ShowMachineCode();
        }

        private void showHottestMachineCodeToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.ShowHottestMachineCode();
        }

        private void showRegistersToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.DebugRegisters();
        }
        private void showMemoryToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.DebugMemory();
        }
        private void showAssemblerToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.ShowAssembler();
        }
        private void editDiskToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.EditDisk(1);
        }

        private void diskLayoutToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.ShowDiskLayout(1);
        }

        private void diskLayoutInDrive1ToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.ShowDiskLayout(1);
        }

        private void diskLayoutInDrive2ToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.ShowDiskLayout(2);
        }
        private void inDrive1ToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.EditDisk(1);
        }
        private void inDrive2ToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.EditDisk(2);
        }
        private void integerScalingToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.ToggleUseFixedScaling();
        }

        private void smoothingToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.ToggleDisplaySmothing();
        }

        private void toggleGraphicsModeToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.ToggleGraphicsMode();
        }

        private void colourToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.ToggleColour();
        }

        private void showFontToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.DevelopmentShowFont();
        }

        private void soundEnabledToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.SoundEnabled = soundEnabledToolStripMenuItem.Checked;
        }
        private void cassetteSoundToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.CassetteSoundStreamEnabled = cassetteSoundToolStripMenuItem.Checked;

        }
        private void soundTestToneToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.SoundTestTone = soundTestToneToolStripMenuItem.Checked;
        }
        private void frmMain_Resize(object sender, EventArgs e)
        {
            Toast($"Width: {Width}, Height: {Height}");
        }

        private void exitToolStripMenuItem_Click(object sender, EventArgs e)
        {
            //Defensive: the FormClosing path sets this too, but the detached window
            //must never try to re-dock while the app is exiting.
            _isShuttingDown = true;
            Application.Exit();
        }

        private void showStatsToolStripMenuItem_Click(object sender, EventArgs e)
        {
            overlayPanel1.Visible = showStatsToolStripMenuItem.Checked;
        }

        private void diskStatusToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var frm = new frmDriveWatcher();
            frm.Presenter = Presenter;
            Presenter.AttachDriveWatcher(frm);
            frm.Show();
        }

        private void printerToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var frm = new frmPrinterView();
            frm.PrinterOutput = Presenter.GetPrinterOutput();
            frm.Show();
        }

        private void developmentToolStripMenuItem_Click(object sender, EventArgs e)
        {

        }

        private void recordCassetteToWavFileToolStripMenuItem_Click(object sender, EventArgs e)
        {
            //Prompt user for save file name and location
            var dlg = new SaveFileDialog() { AddExtension = true, DefaultExt = "wav", Filter = "Wav files (*.wav)|*.wav" };
            if (dlg.ShowDialog() == DialogResult.OK)
            {
                Presenter.StartRecordingCassette(dlg.FileName);
                //Show file recording widget
                //cassetteRecorder1.Visible = true;

            }
        }

        private void playWavFileInToCassetteToolStripMenuItem_Click(object sender, EventArgs e)
        {
            //prompt user for open file name and location 
            var dlg = new OpenFileDialog() { AddExtension = true, DefaultExt = "wav", Filter = "Wav files (*.wav)|*.wav" };
            if (dlg.ShowDialog() == DialogResult.OK)
            {
                 Presenter.StartPlayingCassette(dlg.FileName);
                //Show file recording widget
                //cassetteRecorder1.Visible = true;

            }
        }

        private void audioToolStripMenuItem_Click(object sender, EventArgs e)
        {

        }

        private void dosRomToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.SetDosRomPresent(dosRomToolStripMenuItem.Checked);
            //todo general function to enable/disable peripherals
        }

        private void romsToolStripMenuItem_Click(object sender, EventArgs e)
        {
            ShowRomSlots();
        }

        //Open the ROM Sockets window. Optionally preset one slot to a file - that is
        //what a recent ROM replays: the window opens with the slot filled in, ready
        //for the user to Apply & Reset in their own time, exactly like browsing.
        private void ShowRomSlots(int? presetSlot = null, string presetPath = null)
        {
            var frm = new frmRomSlots();
            frm.Presenter = Presenter;
            frm.DosRomMenuItem = dosRomToolStripMenuItem;
            frm.StatusCallback = Toast;
            frm.Show();
            if (presetSlot.HasValue && presetPath != null)
                frm.PresetRomSlot(presetSlot.Value, presetPath);
        }

        private void pOKE307770ToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.SetMemory(30777, new Byte[] { 0 });
        }

        private void toggleClockSyncToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.SetClockSync(toggleClockSyncToolStripMenuItem.Checked);
        }

        private void mhzToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.SetClockSpeed(0.1m);
        }

        private void Clock2ToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.SetClockSpeed(1.0m);

        }

        private void Clock3ToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.SetClockSpeed(VzConstants.ClockFrequencyMhz);

        }

        private void Clock4ToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.SetClockSpeed(8.0m);

        }

        private void Clock5ToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.SetClockSpeed(16.0m);

        }

        private void Clock6ToolStripMenuItem_Click(object sender, EventArgs e)
        {

        }

        MachineRunner previewRunner;
        private void testPreviewFileToolStripMenuItem_Click(object sender, EventArgs e)
        {
            //todo new dialog to select file
            //User can browse to a folder, and preview all support files in that folder
            //Option to create thumbnails?
            //.vz files, .wav files?, disk images, rom files, memory images
            //done - F10: folder of .vz mounts as a disk via "Mount Folder as Disk..." (File menu) or the Mount as disk button in frmFolderView

            //Im thinking 2 panes - folder browse, and selected folder view, with a thumbnail and info for each file in a repeating tile
            //Filename, size, date, type (MC/Basic/Other), thumbnail, preview button, open button

            //Also - ability to save data files?  
            //Separate to this task - try bringing in the graphics chip from the ? (other emulator) and load the rom, see if it works
            //for disks, show the file list and perhaps the preview of each file on disk, or the first one
            //extract text and allow keyword search of all files seen

            var fbd = new FolderBrowserDialog() { SelectedPath = "C:\\git\\vz200\\" };
            var result = fbd.ShowDialog(this);
            if (result==DialogResult.OK)
            {
                var frmFolderView = new frmFolderView(this,Presenter, fbd.SelectedPath);
                frmFolderView.Show();
                //todo add a callback to load file
            }
            return;

            string dosRomFileName = "Roms/VZDOS.ROM";
            string romFilename = "Roms/VZ300_PaulDos.ROM";

            var openFileDialog = new OpenFileDialog();
            if (openFileDialog.ShowDialog() != DialogResult.OK)
                return;

            //todo load program, run for a set number of cycles, get image

            if (previewRunner == null)
            {
                  previewRunner = new MachineRunner(new Machine());

                //create runner for this and future previews
                previewRunner.Start(null);
                while (previewRunner.LatestImage == null)
                {
                    System.Threading.Thread.Sleep(0);
                }
            }
            var frm = new Form();
            previewRunner.LatestImage = null;
            previewRunner.LoadAndRunFile(openFileDialog.FileName);
            while (previewRunner.LatestImage == null)
            {
                System.Threading.Thread.Sleep(0);
            }
            frm.BackgroundImageLayout = ImageLayout.Stretch;
            frm.Size = new Size(256, 192);
            frm.BackgroundImage = previewRunner.LatestImage;
            frm.Show();
        }
     

        private void Run_Click(object sender, EventArgs e)
        {
            Presenter.TestExecRun();
        }

        private void pasteTextToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Presenter.PasteTextAsKeys(Clipboard.GetText());
        }

        private void copyTextToolStripMenuItem_Click(object sender, EventArgs e)
        {
            //Get text from screen
            var screenText = Presenter.GetScreenText();

            //Copy to clipboard
            Clipboard.SetText(screenText);
        }

        //The same text the clipboard gets, to a file instead, so a listing can be kept or diffed.
        //The machine keeps running: the screen is read where it is, rather than by pausing it.
        private void saveTextFileToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var dlg = new SaveFileDialog() { AddExtension = true, DefaultExt = "txt", Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*" };
            if (dlg.ShowDialog() != DialogResult.OK)
            {
                return;
            }

            var screenText = Presenter.GetScreenText();
            File.WriteAllText(dlg.FileName, screenText);

            var fileName = Path.GetFileName(dlg.FileName);
            toolStripStatusLabel1.Text = $"Saved screen text {fileName}";
        }

        private void copyImageToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var screen = Presenter.GetScreenImage();
            Clipboard.SetImage(screen);
        }

        private void captureScreenOutputToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var frm = new frmScreenLogView();
            frm.ScreenOutput = Presenter.GetscreenOutputMonitor();
            frm.Show();
        }

        private void toolStripTextBox1_Click(object sender, EventArgs e)
        {

        }

        private void toolStripLabel1_Click(object sender, EventArgs e)
        {

        }

        private void btnExecMachineCode_Click(object sender, EventArgs e)
        {
            Presenter.JumpToUsrExec();
        }

        private void toolStripButton3_Click(object sender, EventArgs e)
        {
            Presenter.RunBasic();
        }
 
    }
}
 