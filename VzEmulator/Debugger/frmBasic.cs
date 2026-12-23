using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;
using VzEmulator.Debug;

namespace VzEmulator
{
    //The one BASIC window. The program is editable text, so editing, breakpoints and the
    //variable watch happen together instead of in two windows that had to be shuttled
    //between. All ROM knowledge lives in BasicSysVars and BasicVariableTable; the
    //controller, owned by the presenter, holds the stop decisions. Stock ROM only -
    //BasicSysVars.RomLooksSupported decides, and an unsupported ROM gets the notice with
    //the debug half inert.
    public partial class frmBasic : Form
    {
        private const string FileFilter =
            "BASIC program (*.txt;*.vz)|*.txt;*.vz|All files (*.*)|*.*";

        //How long a status message survives the 100 ms tick before the transport status
        //takes it back. Long enough to read, short enough not to hide the machine.
        private static readonly TimeSpan MessageLifetime = TimeSpan.FromSeconds(5);

        //How long Pause waits for a line boundary before giving up on it and parking the
        //machine outright. A real program crosses a line boundary in microseconds; this is
        //generous precisely so it is only reached by a program that never will.
        private static readonly TimeSpan PauseGrace = TimeSpan.FromSeconds(1);

        //The width the watch pane wants. Measured from its columns rather than fixed, so
        //widening one widens the pane instead of cutting the value column off. FixedPanel =
        //Panel2 holds the result when the window is resized; SetWatchPaneWidth derives the
        //splitter's distance from it.
        private int WatchPaneWidth
        {
            get
            {
                var width = 0;
                foreach (ColumnHeader column in lvVariables.Columns)
                    width += column.Width;
                return width + 16; // a little slack for the value editor's frame
            }
        }

        private readonly MachinePresenter _presenter;
        private readonly BasicDebuggerController _controller;
        private readonly IIndexer _memory;

        //The text <-> line-number table the gutter and the current-line lookup both read.
        private readonly BasicListingModel _listing = new BasicListingModel();

        private readonly List<string> _pinned = new List<string>();
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer();

        //The last file opened or saved, for the window title. Null means "never saved".
        private string _currentFile;

        //Whether the text has changed since it was last loaded or refreshed.
        private bool _dirty;

        //True while text is being set programmatically, so TextChanged does not mistake our
        //own update for the user's edit.
        private bool _suppressDirty;

        //The program in memory, fingerprinted, so a change is noticed without re-reading and
        //detokenising the whole payload every tick.
        private BasicProgramSnapshot _memorySnapshot = BasicProgramSnapshot.Empty;

        //The text no longer matches memory and refreshing would clobber edits.
        private bool _memoryStale;

        private bool _supported;
        private bool _closing;
        private bool _wasRunning;

        //True while the unsupported-ROM notice is up: it outranks every computed status.
        private bool _noticeShowing;

        //A message that survives the tick for MessageLifetime, so a hint does not flash for
        //a tenth of a second and vanish.
        private string _message;
        private DateTime _messageUntil;

        //A Pause that is waiting for the next line boundary rather than having reached one.
        //Cleared when the machine halts, or when any transport button takes over - at that
        //point the controller's own pending-stop flag is what governs.
        private bool _pauseArmed;
        private DateTime _pauseDeadline;

        private int _currentLine; //0 = none, else the line number to mark
        private int _slowTick;

        //Following: whether the view chases the current line, whether a scroll is ours rather
        //than the user's, and the last row we scrolled to so a tick does not re-scroll the
        //same row a hundred times a second.
        private bool _follow;
        private bool _scrollingForFollow;
        private bool _changingFollowBox;
        private int _lastShownRow = -1;

        //Where the view was last seen, so a ViewChanged can tell whether it actually moved.
        //The offset is part of it: a scroll of a few pixels that has not yet carried a row
        //boundary past the top edge is still the user choosing somewhere else, and following
        //must not survive it.
        private int _lastAnchorRow;
        private int _lastAnchorOffset;

        private TextBox _valueEditor; //the edit overlay shown over a value cell
        private ListViewItem _editingItem; //the row being edited, null when none
        private readonly HashSet<string> _expandedArrays = new HashSet<string>(); //array names shown with their element rows

        public frmBasic(MachinePresenter presenter, BasicDebuggerController controller, IIndexer memory)
        {
            _presenter = presenter;
            _controller = controller;
            _memory = memory;
            InitializeComponent();

            //A multiline TextBox caps at 32767 characters unless told otherwise, which is
            //well inside what a program can be: the payload lives in 16-bit-addressed
            //memory, so a 64 KB program detokenises to text that comfortably passes that.
            //0 means no limit here, and truncating someone's program on open or on typing
            //is not a trade worth making.
            txtSource.MaxLength = 0;

            lvVariables.Columns.Add("Name", 70);
            lvVariables.Columns.Add("Type", 50);
            lvVariables.Columns.Add("Value", 170);
            lvVariables.Columns.Add("Addr", 60);
            lvVariables.DoubleClick += lvVariables_DoubleClick;

            //A SplitContainer rejects a splitter distance outside [Panel1MinSize,
            //Width - Panel2MinSize - SplitterWidth] rather than clamping it, and any distance
            //written into the designer is only valid at the width it was recorded at - a
            //different DPI, or the form's MinimumSize, puts it out of range and throws. So
            //nothing pins the distance in the designer: it is derived from the width that is
            //actually there, in SetWatchPaneWidth.
            splitMain.Panel2MinSize = WatchPaneWidth;
            SetWatchPaneWidth();

            //The gutter is told what to draw rather than working it out itself, so there is
            //one place that knows how it lines up with the text box.
            gutter.Model = _listing;
            gutter.HasBreakpoint = number => _supported && _controller.HasBreakpoint(number);
            gutter.RowClicked += OnRowClicked;

            txtSource.ViewChanged += TxtSource_ViewChanged;
            //The gutter's row height is measured from the text box's font, so a font or DPI
            //change has to reach it or the numbers drift out of step with the rows.
            txtSource.FontChanged += delegate { SyncGutter(); };
            txtSource.DpiChangedAfterParent += delegate { SyncGutter(); };

            //Set it here rather than waiting for the first TextChanged: a program with no
            //saved text raises none, and the gutter would be left drawing at its default
            //one-pixel pitch.
            SyncGutter();

            SetupValueEditor();
            LoadPins();

            _timer.Interval = 100;
            _timer.Tick += timerRefresh_Tick;
            _controller.Halted += OnHalted;
        }

        //Park the splitter so the watch pane is WatchPaneWidth wide, clamped into the range
        //the SplitContainer will accept. Panel1 is SplitterDistance wide and Panel2 is
        //Width - SplitterDistance - SplitterWidth wide.
        private void SetWatchPaneWidth()
        {
            var min = splitMain.Panel1MinSize;
            var max = splitMain.Width - splitMain.Panel2MinSize - splitMain.SplitterWidth;
            if (max < min)
                return; //narrower than both panes want: keep whatever is already set

            var wanted = splitMain.Width - WatchPaneWidth - splitMain.SplitterWidth;
            splitMain.SplitterDistance = Math.Max(min, Math.Min(wanted, max));
        }

        private void frmBasic_Load(object sender, EventArgs e)
        {
            //The constructor sized the pane against the designer's width; now that the form
            //has been laid out at its real one, size it again against that.
            SetWatchPaneWidth();

            _supported = BasicSysVars.RomLooksSupported(_memory);
            if (!_supported)
            {
                //No per-ROM profiles: anything that is not the stock ROM gets the notice and
                //an inert debug half. Editing and loading still work - they go through the
                //tokenizer, not the debug addresses.
                txtLineNo.Enabled = false;
                btnAddBreakpoint.Enabled = false;
                btnClearBreakpoints.Enabled = false;
                btnContinue.Enabled = false;
                btnStep.Enabled = false;
                btnGo.Enabled = false;
                btnPause.Enabled = false;
                SetNotice("This ROM's BASIC internals are not supported - editing and loading work; " +
                          "breakpoints, pausing, stepping and the variable watch are inert.");
            }
            else
            {
                _controller.Attach();
                _wasRunning = _controller.IsRunning;
            }

            SetText(EmulatorSettings.BasicEditorSource);
            _memorySnapshot = _presenter.ReadBasicProgramSnapshot();
            RefreshVariables();
            UpdateStatus();
            _timer.Start();
        }

        private void frmBasic_FormClosing(object sender, FormClosingEventArgs e)
        {
            PersistSettings();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _closing = true;
            _timer.Stop();
            _controller.Halted -= OnHalted;
            base.OnFormClosed(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.Enter))
            {
                TokeniseAndLoad(false);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        //---------------------------------------------------------------------------- text

        //The text goes back to settings so the next window shows the same work in progress.
        //Best-effort: losing it must not keep the form closing. The key keeps its old name -
        //it is user data, and renaming it would be a needless migration.
        private void PersistSettings()
        {
            try
            {
                EmulatorSettings.BasicEditorSource = txtSource.Text;
            }
            catch
            {
            }
        }

        //The window's text, replaced without marking it dirty.
        private void SetText(string text)
        {
            _suppressDirty = true;
            try
            {
                txtSource.Text = text ?? "";
            }
            finally
            {
                _suppressDirty = false;
            }
            _dirty = false;
            //A fresh body of text means the row the view last jumped to means nothing now,
            //so a follow jump is allowed to happen once more.
            _lastShownRow = -1;
        }

        private void txtSource_TextChanged(object sender, EventArgs e)
        {
            if (!_suppressDirty)
            {
                _dirty = true;
                DisengageFollow();
            }

            //One pass over the rows, sub-millisecond for ten thousand lines, and the gutter's
            //mapping has to be right before the next paint.
            _listing.Rebuild(txtSource.Text);
            SyncGutter();
            UpdatePositionLabel();
        }

        //Hand the text box's current view to the gutter. Called before every paint that could
        //have happened without a notification - the tick does it as a safety net for the same
        //reason BasicSourceTextBox's comment gives.
        private void SyncGutter()
        {
            //The pitch has to come across too, and it comes from the text box rather than the
            //gutter's own font: the two are the same size today, but the text box is what lays
            //the rows out, so it is the one that knows. Leaving this unset leaves the gutter at
            //its default one-pixel pitch, which stacks every number on top of the last and
            //reads as a smear rather than a list.
            var pitch = txtSource.LinePitch;

            txtSource.GetViewAnchor(out var row, out var offset);
            gutter.LinePitch = pitch;
            gutter.FirstVisibleLine = row;
            gutter.FirstVisibleLineOffset = offset;
            _lastAnchorRow = row;
            _lastAnchorOffset = offset;
            gutter.Invalidate();
        }

        //---------------------------------------------------------------------------- file

        private void newToolStripMenuItem_Click(object sender, EventArgs e)
        {
            ClearNotice();
            SetText("");
            _currentFile = null;
            _memoryStale = false;
            lblStatus.Text = "";
            UpdateTitle();
        }

        private void openToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var dlg = new OpenFileDialog { AddExtension = true, DefaultExt = "txt", Filter = FileFilter };
            if (dlg.ShowDialog(this) != DialogResult.OK)
                return;

            ClearNotice();
            try
            {
                if (Path.GetExtension(dlg.FileName).Equals(".vz", StringComparison.OrdinalIgnoreCase))
                    LoadVzFile(dlg.FileName);
                else
                {
                    SetText(File.ReadAllText(dlg.FileName).ToUpperInvariant());
                    lblStatus.Text = "Opened " + Path.GetFileName(dlg.FileName);
                }
                _currentFile = dlg.FileName;
                _memoryStale = false;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not open " + dlg.FileName + Environment.NewLine + ex.Message,
                    "BASIC", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            UpdateTitle();
        }

        //A .vz file's payload back into the window as text: the header's type has to be
        //BASIC, and the payload is walked the way the memory refresh walks it.
        private void LoadVzFile(string fileName)
        {
            byte fileType;
            ushort startAddress;
            byte[] payload;
            _presenter.ReadVzFile(fileName, out fileType, out startAddress, out payload);

            if (fileType != VzConstants.FileTypeBasic)
            {
                MessageBox.Show(this,
                    string.Format("{0} is not a BASIC file.", Path.GetFileName(fileName)),
                    "BASIC", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var detokenizer = VzBasicDetokenizer.BuildFromRomImage(_presenter.Roms.BuildImage(true));
            if (detokenizer == null)
                throw new Exception("The ROM's keyword table could not be read.");

            bool lastLineUnterminated;
            var lines = detokenizer.ParseLines(payload, payload.Length, false, out lastLineUnterminated);
            var text = new StringBuilder();
            foreach (var line in lines)
            {
                if (text.Length > 0)
                    text.Append(Environment.NewLine);
                text.Append(line.LineNumber).Append(' ').Append(line.Body);
            }
            SetText(text.ToString());
            lblStatus.Text = string.Format("Opened {0} bytes of BASIC from 0x{1:X4}",
                payload.Length, startAddress);
        }

        private void saveAsToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var dlg = new SaveFileDialog
            {
                AddExtension = true,
                DefaultExt = "txt",
                Filter = FileFilter,
                FileName = _currentFile == null ? "untitled.txt" : Path.GetFileName(_currentFile)
            };
            if (dlg.ShowDialog(this) != DialogResult.OK)
                return;

            ClearNotice();
            try
            {
                if (Path.GetExtension(dlg.FileName).Equals(".vz", StringComparison.OrdinalIgnoreCase))
                {
                    byte[] payload;
                    if (!TryTokenise(out payload))
                        return;
                    if (payload.Length == 0)
                    {
                        SetMessage("Nothing to save - no usable lines");
                        return;
                    }
                    _presenter.SaveBasicProgramToVz(dlg.FileName, payload, _presenter.BasicProgramStart);
                    lblStatus.Text = "Saved " + payload.Length + " bytes of tokenised BASIC to " +
                        Path.GetFileName(dlg.FileName);
                }
                else
                {
                    File.WriteAllText(dlg.FileName, txtSource.Text);
                    lblStatus.Text = "Saved " + Path.GetFileName(dlg.FileName);
                }
                _currentFile = dlg.FileName;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not save " + dlg.FileName + Environment.NewLine + ex.Message,
                    "BASIC", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            UpdateTitle();
        }

        private void UpdateTitle()
        {
            Text = _currentFile == null ? "BASIC" : "BASIC - " + Path.GetFileName(_currentFile);
        }

        //---------------------------------------------------------------------------- load

        private void btnTokeniseLoad_Click(object sender, EventArgs e) { TokeniseAndLoad(false); }
        private void btnTokeniseAndRun_Click(object sender, EventArgs e) { TokeniseAndLoad(true); }

        //Tokenise the window's text and load it into memory, or run straight after.
        private void TokeniseAndLoad(bool andRun)
        {
            ClearNotice();
            byte[] payload;
            if (!TryTokenise(out payload))
                return;
            if (payload.Length == 0)
            {
                SetMessage("Nothing to load - no usable lines");
                return;
            }

            var start = _presenter.BasicProgramStart;
            _presenter.LoadBasicProgram(payload, start);
            _dirty = false;
            _memoryStale = false;
            //Re-read at once, so the next tick does not read our own load as an external
            //change and offer to replace text that was just written from it.
            _memorySnapshot = _presenter.ReadBasicProgramSnapshot();
            lblStatus.Text = string.Format("Loaded {0} bytes of BASIC at 0x{1:X4}", payload.Length, start);

            if (andRun)
                _presenter.RunBasic();
        }

        //The window's text as a payload, or false with the reason in the status line.
        private bool TryTokenise(out byte[] payload)
        {
            payload = new byte[0];

            var tokenizer = VzBasicTokenizer.BuildFromRomImage(_presenter.Roms.BuildImage(true));
            if (tokenizer == null)
            {
                SetMessage("Cannot tokenise - the ROM's keyword table could not be read");
                return false;
            }

            List<string> errors;
            //The payload's line pointers are absolute, so they chain from the address
            //Tokenise & Load will place the payload at. Whitespace pasted or typed before a
            //line's number - a tab, a run of spaces - is trimmed here so the number is found;
            //nothing inside a line is touched.
            var textLines = new List<string>(txtSource.Lines.Length);
            foreach (var rawLine in txtSource.Lines)
                textLines.Add(rawLine.TrimStart());
            payload = tokenizer.TokenizeLines(textLines, _presenter.BasicProgramStart, out errors);
            if (errors.Count > 0)
            {
                SetMessage(errors[0] + (errors.Count > 1
                    ? string.Format(" (and {0} more line{1})", errors.Count - 1, errors.Count > 2 ? "s" : "")
                    : ""));
                return false;
            }
            return true;
        }

        private void btnRefresh_Click(object sender, EventArgs e)
        {
            ClearNotice();
            if (_dirty && MessageBox.Show(this,
                "The window has changes that are not loaded into memory.\r\n\r\n" +
                "Replace them with the program currently in memory?",
                "BASIC", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            var text = _presenter.ReadBasicProgramText();
            if (text == null)
            {
                SetMessage("No BASIC program in memory");
                return;
            }
            SetText(text);
            _memoryStale = false;
            _memorySnapshot = _presenter.ReadBasicProgramSnapshot();
            lblStatus.Text = "Refreshed from memory";
        }

        //---------------------------------------------------------------------------- transport

        private void btnContinue_Click(object sender, EventArgs e) { ResumeAndRefresh(_controller.Continue); }
        private void btnStep_Click(object sender, EventArgs e) { ResumeAndRefresh(_controller.StepLine); }
        private void btnGo_Click(object sender, EventArgs e) { ResumeAndRefresh(_controller.Run); }

        //The pause button: an instant breakpoint. It stops the machine at the start of the
        //next line the interpreter enters, which is a breakpoint by any other name - once it
        //lands, Continue, Step and Go behave exactly as they do after one.
        //
        //Whether that is achievable depends on where the machine is:
        //
        //  - inside a BASIC line: arm the stop and leave the machine running, so it reaches
        //    the boundary on its own. Parking now would stop it mid-line, which is safe to
        //    read but is not what was asked for and is a hair less coherent.
        //  - at the READY prompt: no line is executing and none is coming, so there is no
        //    boundary to wait for. Stop where it stands, and do not arm anything - a stop
        //    waiting for some later command the user never asked for is a surprise, not a
        //    pause.
        private void btnPause_Click(object sender, EventArgs e)
        {
            ClearMessage();
            if (!_supported)
                return;

            if (_controller.IsRunning && _controller.CurrentLine != BasicSysVars.CommandLevel)
            {
                _controller.PauseAtNextLine();
                _pauseArmed = true;
                _pauseDeadline = DateTime.UtcNow.Add(PauseGrace);
                UpdateTransport();
                return;
            }

            if (!QuietToStopped())
            {
                SetMessage("The machine did not stop.");
                return;
            }
            UpdateTransport();
        }

        private void ResumeAndRefresh(Action action)
        {
            ClearMessage();
            if (!_supported || !QuietToStopped())
                return;
            //The controller's own pending-stop flag now governs: Continue and Run clear it,
            //Step leaves it set, and none of them want the pause backstop chasing a line
            //boundary that the user has since taken matters into their own hands.
            _pauseArmed = false;
            action();
            UpdateTransport();
        }

        //At the BASIC READY prompt the interpreter busy-waits on the keyboard with the CPU
        //State == Running, and Machine.StartCpuTask has no double-start guard - so park the
        //machine the way the presenter does elsewhere before handing control back.
        private bool QuietToStopped()
        {
            if (_controller.CpuState != CpuState.Running)
                return true;

            _presenter.Pause();
            for (var spin = 0; spin < 2000 && _controller.CpuState == CpuState.Running; spin++)
                System.Threading.Thread.Sleep(1);
            return _controller.CpuState != CpuState.Running;
        }

        //The controller raised this on the CPU thread. Everything here is UI, so marshal -
        //and tolerate the window having closed in the gap between check and marshal.
        private void OnHalted()
        {
            try
            {
                if (_closing || !IsHandleCreated)
                    return;
                if (InvokeRequired)
                    BeginInvoke((Action)OnHalted);
                else
                {
                    _pauseArmed = false; //it reached the boundary it was waiting for
                    UpdateTransport();
                    RefreshHighlight();
                    RefreshVariables();
                }
            }
            catch (ObjectDisposedException)
            {
            }
        }

        //---------------------------------------------------------------------------- status

        private void UpdateTransport()
        {
            var stopped = _supported && !_controller.IsRunning;
            btnContinue.Enabled = stopped;
            btnStep.Enabled = stopped;
            btnGo.Enabled = stopped;
            //Pause is the inverse: there is nothing to stop once the machine has stopped.
            //It stays lit while a pause is pending, so a second click - which just re-arms
            //and restarts the wait - is available rather than mysteriously dead.
            btnPause.Enabled = _supported && _controller.IsRunning;
            UpdateStatus();
        }

        private void UpdateStatus()
        {
            if (_noticeShowing)
                return; //the unsupported-ROM notice outranks every computed status

            if (_message != null)
            {
                if (DateTime.UtcNow < _messageUntil)
                {
                    //The tick would otherwise wipe a hint out from under the reader in a
                    //tenth of a second.
                    lblStatus.Text = _message;
                    UpdatePositionLabel();
                    return;
                }
                _message = null; //it has aged out; the transport status takes over again
            }

            var where = _controller.CurrentLine == BasicSysVars.CommandLevel
                ? "command level"
                : "line " + _controller.CurrentLine;
            //A pause waiting for its boundary reads differently from a plain run: the
            //machine is going nowhere the user did not ask it to.
            var verb = _pauseArmed ? "Pausing at "
                     : _controller.IsRunning ? "Running at "
                     : "Stopped at ";
            var text = verb + where + " - " + _controller.BreakpointCount + " breakpoints";

            //A number renumbered away from still holds its breakpoint. Better said than left
            //sitting in the set unseen; "Clear All" is the escape.
            var orphans = 0;
            foreach (var number in _controller.Numbers)
                if (!_listing.ContainsLine(number))
                    orphans++;
            if (orphans != 0)
                text += ", " + orphans + " on lines not in the text";

            if (_memoryStale)
                text += " - the program in memory changed; Refresh from memory replaces your edits";

            lblStatus.Text = text;
            UpdatePositionLabel();
        }

        //Where the machine's line is, relative to the text on screen.
        private void UpdatePositionLabel()
        {
            if (_noticeShowing)
                return;

            if (_currentLine == 0)
            {
                lblPosition.Text = "";
                return;
            }

            var row = _listing.RowIndexOfLine(_currentLine);
            lblPosition.Text = row < 0
                ? "line " + _currentLine + " not in text"
                : "row " + (row + 1) + " / " + _listing.LineCount;
        }

        //The notice for a ROM we cannot debug: shown instead of any computed status, and
        //left there rather than overwritten by the tick.
        private void SetNotice(string text)
        {
            _noticeShowing = true;
            _message = null;
            lblStatus.Text = text;
            lblPosition.Text = "";
        }

        //Clear the notice on the next user action that writes status, so a stale notice does
        //not outlive its reason.
        private void ClearNotice()
        {
            if (!_noticeShowing)
                return;
            _noticeShowing = false;
            UpdateStatus();
        }

        //A status line that survives the tick for a few seconds instead of flashing past.
        private void SetMessage(string text)
        {
            _message = text;
            _messageUntil = DateTime.UtcNow.Add(MessageLifetime);
            lblStatus.Text = text;
        }

        private void ClearMessage()
        {
            if (_message == null)
                return;
            _message = null;
            UpdateStatus();
        }

        //---------------------------------------------------------------------------- tick

        private void timerRefresh_Tick(object sender, EventArgs e)
        {
            //Has the program in memory changed? The fingerprint answers that where the old
            //start-word-only check could not: Tokenise & Load always writes at the same
            //address, so retokenising the same program in place left the word untouched and
            //the listing silently stale.
            var snapshot = _presenter.ReadBasicProgramSnapshot();
            if (!snapshot.Equals(_memorySnapshot))
            {
                _memorySnapshot = snapshot;
                if (_dirty)
                {
                    //Never write to the text box while the user has edits in it.
                    _memoryStale = true;
                }
                else
                {
                    _memoryStale = false;
                    RefreshTextFromMemory(); //silent; the window stays clean
                }
            }

            if (!_supported)
                return;

            RefreshHighlight();
            UpdateTransport();

            //A pause waiting on a line boundary that never comes: a program that loops
            //inside one line never changes the line number, so the edge the controller
            //waits on never fires and the button would do nothing forever. Park it.
            if (_pauseArmed && _controller.IsRunning && DateTime.UtcNow >= _pauseDeadline)
            {
                _pauseArmed = false;
                QuietToStopped();
                UpdateTransport();
            }

            //Safety net for a ViewChanged the text box's message filter missed: the gutter
            //corrects itself within a tick rather than leaving numbers stranded.
            SyncGutter();

            //While running, refresh the variables at a tenth of the rate: the walk is cheap
            //but it reads memory the CPU is writing several times a second for nothing.
            var running = _controller.IsRunning;
            if (!running)
            {
                _slowTick = 0;
                if (_wasRunning)
                {
                    _wasRunning = false;
                    RefreshVariables(); //stopped some other way (main-menu pause), so refresh once
                }
                return;
            }
            _wasRunning = true;
            if (++_slowTick >= 10)
            {
                _slowTick = 0;
                RefreshVariables();
            }
        }

        private void RefreshTextFromMemory()
        {
            var text = _presenter.ReadBasicProgramText();
            if (text == null)
                return; //nothing loaded: leave the text alone, the user may be mid-typing
            SetText(text);
        }

        //---------------------------------------------------------------------------- current line

        private void RefreshHighlight()
        {
            var line = _supported ? _controller.CurrentLine : (ushort)0;
            _currentLine = line == BasicSysVars.CommandLevel ? 0 : line;

            gutter.CurrentLine = _currentLine;
            SyncGutter();
            UpdatePositionLabel();

            if (_follow)
                ShowCurrentLine();
        }

        //Scroll the current line into view when following is on. The gutter marker and the
        //position label are the persistent indication; this is the "show me".
        private void ShowCurrentLine()
        {
            if (_currentLine == 0)
                return;

            var row = _listing.RowIndexOfLine(_currentLine);
            if (row < 0)
                return; //not in the text: the position label says so

            if (!_follow || row == _lastShownRow)
                return; //already jumped here, or following is off - touch nothing

            if (IsRowVisible(row))
            {
                _lastShownRow = row;
                return; //already on screen
            }

            var start = txtSource.GetFirstCharIndexFromLine(row);
            if (start < 0)
                return;

            _lastShownRow = row;

            //A selection and the current line cannot both be on screen, so a follow jump
            //releases the selection rather than scrolling straight back to it. With follow
            //off none of this runs, and the selection survives untouched.
            _scrollingForFollow = true;
            try
            {
                txtSource.Select(start, 0);
                txtSource.ScrollToCaret();
            }
            finally
            {
                _scrollingForFollow = false;
            }
        }

        //Whether a row is on screen, with a couple of rows either side so the marker does not
        //jitter as the current line sits near an edge.
        private bool IsRowVisible(int row)
        {
            var pitch = txtSource.LinePitch;
            if (pitch <= 0)
                return false;

            txtSource.GetViewAnchor(out var first, out _);
            var last = first + txtSource.ClientSize.Height / pitch + 2;
            return row >= first && row <= last;
        }

        //The view moved. If the machine was being followed, the user just chose somewhere
        //else - stop following rather than fight them for the scroll position.
        private void TxtSource_ViewChanged(object sender, EventArgs e)
        {
            //Snapshot before syncing: SyncGutter is what moves the stored anchor to wherever
            //the view now is, and the question is whether it moved at all.
            var beforeRow = _lastAnchorRow;
            var beforeOffset = _lastAnchorOffset;

            SyncGutter();

            var moved = gutter.FirstVisibleLine != beforeRow ||
                        gutter.FirstVisibleLineOffset != beforeOffset;

            //A resize can raise this without the view having moved, and moving the view is
            //what "the user chose elsewhere" means.
            if (_follow && moved && !_scrollingForFollow)
                DisengageFollow();
        }

        private void DisengageFollow()
        {
            if (!_follow)
                return;
            _follow = false;
            _changingFollowBox = true;
            try
            {
                chkFollow.Checked = false;
            }
            finally
            {
                _changingFollowBox = false;
            }
        }

        private void chkFollow_CheckedChanged(object sender, EventArgs e)
        {
            //Un-ticking it here would be us, not the user.
            if (_changingFollowBox)
                return;

            _follow = chkFollow.Checked;
            _lastShownRow = -1; //a fresh turn-on is allowed to jump once
            if (_follow)
                ShowCurrentLine(); //straight away, rather than making them wait out the interval
        }

        //---------------------------------------------------------------------------- breakpoints

        private void OnRowClicked(int row)
        {
            if (!_supported)
                return;

            var info = _listing.RowAt(row);
            if (info == null)
                return;
            if (info.LineNumber == 0)
            {
                SetMessage("Row " + (row + 1) + " has no BASIC line number.");
                return;
            }

            //Toggle the number, not the row: a number typed twice shows a dot on both, which
            //is what the number-keyed breakpoint set actually does.
            var number = info.LineNumber;
            _controller.SetBreakpoint(number, !_controller.HasBreakpoint(number));
            gutter.Invalidate();
            UpdateStatus();
        }

        private void btnAddBreakpoint_Click(object sender, EventArgs e) { AddBreakpointFromBox(); }

        private void txtLineNo_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
                AddBreakpointFromBox();
        }

        //The box sets a number directly with no row needed, which is also the only way to
        //arm a breakpoint on a line the text does not contain.
        private void AddBreakpointFromBox()
        {
            ClearNotice();
            int lineNumber;
            if (!int.TryParse(txtLineNo.Text.Trim(), out lineNumber) || lineNumber < 0)
            {
                SetMessage("Enter a line number for the breakpoint.");
                return;
            }
            if (_supported)
                _controller.SetBreakpoint(lineNumber, true);
            gutter.Invalidate();
            UpdateStatus();
        }

        private void btnClearBreakpoints_Click(object sender, EventArgs e)
        {
            if (!_supported)
                return;
            ClearNotice();
            //Clear the controller's set, not just the visible rows: a breakpoint typed on a
            //line the text does not show would otherwise survive.
            _controller.ClearBreakpoints();
            gutter.Invalidate();
            UpdateStatus();
        }

        //---------------------------------------------------------------------------- variables

        //A DIM'd array's element rows folded into one collapsible row: the array's name and
        //its elements in slot order.
        private class ArrayGroup
        {
            public string Name;
            public readonly List<BasicVariableInfo> Elements = new List<BasicVariableInfo>();
        }

        private void RefreshVariables()
        {
            //An edit in progress owns the list: rebuilding it would orphan the overlay, so
            //hold off - the commit refreshes. An edit the machine no longer permits (resumed
            //elsewhere) is cancelled.
            if (_editingItem != null)
            {
                if (CanEditVariable())
                    return;
                _editingItem = null;
                _valueEditor.Visible = false;
            }

            var found = new List<BasicVariableInfo>();
            if (_supported)
                found = BasicVariableTable.Collect(_memory);

            //Fold each array's consecutive element rows into one group, keeping walk order;
            //scalars stand alone.
            var ordered = new List<object>();
            var rowsByName = new Dictionary<string, object>();
            for (var i = 0; i < found.Count; )
            {
                var info = found[i];
                if (info.Subscript.Length == 0)
                {
                    ordered.Add(info);
                    if (!rowsByName.ContainsKey(info.DisplayName))
                        rowsByName.Add(info.DisplayName, info);
                    i++;
                    continue;
                }

                var group = new ArrayGroup { Name = info.Name };
                while (i < found.Count && found[i].Name == info.Name && found[i].Subscript.Length != 0)
                    group.Elements.Add(found[i++]);
                ordered.Add(group);
                if (!rowsByName.ContainsKey(group.Name))
                    rowsByName.Add(group.Name, null); //a pinned array resolves to its group
            }

            var keep = RowName(lvVariables.SelectedItems.Count > 0 ? lvVariables.SelectedItems[0] : null);

            lvVariables.BeginUpdate();
            try
            {
                lvVariables.Items.Clear();
                foreach (var pin in _pinned)
                    AddVariableRowFor(pin, rowsByName.TryGetValue(pin, out object row) ? row : null);
                foreach (var obj in ordered)
                    AddVariableRowFor(obj is BasicVariableInfo ? ((BasicVariableInfo)obj).DisplayName : ((ArrayGroup)obj).Name, obj);

                //Re-populating clears the selection; put it back on the same variable.
                if (keep != null)
                {
                    foreach (ListViewItem item in lvVariables.Items)
                        if (RowName(item) == keep)
                        {
                            item.Selected = true;
                            break;
                        }
                }
            }
            finally
            {
                lvVariables.EndUpdate();
            }
        }

        //The name a row identifies a variable by, whatever its cell text: group rows and
        //scalar rows answer from their tag, undefined pinned rows from their cell.
        private static string RowName(ListViewItem item)
        {
            if (item == null)
                return null;
            var group = item.Tag as ArrayGroup;
            if (group != null)
                return group.Name;
            var info = item.Tag as BasicVariableInfo;
            return info != null ? info.DisplayName : item.SubItems[0].Text;
        }

        //A row is a collapsed-or-expanded array group, or a plain variable row.
        private void AddVariableRowFor(string name, object row)
        {
            var group = row as ArrayGroup;
            if (group != null)
            {
                var expanded = _expandedArrays.Contains(group.Name);
                var item = new ListViewItem((expanded ? "- " : "+ ") + group.Name);
                item.SubItems.Add(TypeName(group.Elements[0].Type));
                item.SubItems.Add(SummarizeArray(group.Elements));
                item.SubItems.Add("0x" + group.Elements[0].EntryAddress.ToString("X4"));
                item.Tag = group; //double-click toggles the group
                lvVariables.Items.Add(item);

                if (expanded)
                    foreach (var element in group.Elements)
                        AddVariableRow("   " + element.DisplayName, element);
                return;
            }

            AddVariableRow(name, row as BasicVariableInfo);
        }

        //The group row's value cell: the element count and, while it fits, the values.
        private static string SummarizeArray(List<BasicVariableInfo> elements)
        {
            var parts = new List<string>();
            for (var i = 0; i < elements.Count && parts.Count < 8; i++)
                parts.Add(elements[i].Value);

            var text = elements.Count + (elements.Count == 1 ? " element" : " elements");
            if (parts.Count != 0)
                text += ": " + string.Join(", ", parts.ToArray()) + (elements.Count > 8 ? ", ..." : "");
            return text;
        }

        //info == null is a pinned variable that is not currently defined: greyed "n/a".
        private void AddVariableRow(string name, BasicVariableInfo info)
        {
            var type = info == null ? "-" : TypeName(info.Type);
            var value = info == null ? "n/a" : info.Value;
            var address = info == null ? "" : "0x" + info.Address.ToString("X4");

            var item = new ListViewItem(name);
            item.SubItems.Add(type);
            item.SubItems.Add(value);
            item.SubItems.Add(address);
            item.Tag = info; //the edit cell reads the info back from here
            if (info == null)
                item.ForeColor = SystemColors.GrayText;
            lvVariables.Items.Add(item);
        }

        //The value editor is an overlay TextBox parented to the list view: shown over the
        //Value cell of a double-clicked row while editing, hidden otherwise. Enter commits,
        //Escape cancels, losing focus commits.
        private void SetupValueEditor()
        {
            _valueEditor = new TextBox
            {
                Visible = false,
                BorderStyle = BorderStyle.FixedSingle,
                HideSelection = false,
                TabStop = false
            };
            _valueEditor.Font = lvVariables.Font;
            _valueEditor.KeyDown += ValueEditor_KeyDown;
            _valueEditor.Leave += ValueEditor_Leave;
            lvVariables.Controls.Add(_valueEditor);
        }

        private void lvVariables_DoubleClick(object sender, EventArgs e)
        {
            var hit = lvVariables.HitTest(lvVariables.PointToClient(Cursor.Position));
            if (hit.Item == null || hit.SubItem == null)
                return;

            var group = hit.Item.Tag as ArrayGroup;
            if (group != null)
            {
                //Collapse or expand the array's element rows.
                if (!_expandedArrays.Remove(group.Name))
                    _expandedArrays.Add(group.Name);
                RefreshVariables();
                return;
            }

            BeginValueEdit(hit.Item, hit.Item.SubItems.IndexOf(hit.SubItem));
        }

        //Whether the machine's BASIC is idle enough to write variables into: stopped in the
        //debugger, or spinning at the READY prompt. At the prompt the CPU state is Running
        //(the interpreter busy-waits on the keyboard), but no BASIC line is executing and
        //nothing reads or writes the variable area until a command runs - the same window of
        //safety the ROM itself relies on in immediate mode.
        private bool CanEditVariable()
        {
            if (!_supported)
                return false;
            return !_controller.IsRunning || _controller.CurrentLine == BasicSysVars.CommandLevel;
        }

        //Open the overlay on the row's value cell.
        private void BeginValueEdit(ListViewItem item, int subItemIndex)
        {
            if (subItemIndex != 2)
                return; //value column only
            var info = item.Tag as BasicVariableInfo;
            if (info == null || !CanEditVariable())
                return;

            _editingItem = item;
            _valueEditor.Text = info.Value;
            //Overlay over the Value column: the row rect from the list view, shifted right by
            //the columns before it (their widths are the user's, so read them live).
            var row = lvVariables.GetItemRect(item.Index);
            var left = row.Left;
            for (var column = 0; column < 2; column++)
                left += lvVariables.Columns[column].Width;
            var cell = new Rectangle(left, row.Top, lvVariables.Columns[2].Width, row.Height);
            _valueEditor.SetBounds(cell.Left, cell.Top, cell.Width, cell.Height);
            _valueEditor.Visible = true;
            _valueEditor.Focus();
            _valueEditor.SelectAll();
        }

        private void ValueEditor_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                e.SuppressKeyPress = true; //don't let the Enter reach the list view
                CommitValueEdit();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                _editingItem = null; //cancels: the Leave handler then has nothing to commit
                _valueEditor.Visible = false;
            }
        }

        private void ValueEditor_Leave(object sender, EventArgs e)
        {
            if (_editingItem != null)
                CommitValueEdit();
        }

        private void CommitValueEdit()
        {
            var item = _editingItem;
            var text = _valueEditor.Text;
            _editingItem = null;
            _valueEditor.Visible = false;

            var info = item == null ? null : item.Tag as BasicVariableInfo;
            if (info == null || !lvVariables.Items.Contains(item) || !CanEditVariable())
                return; //the list was rebuilt or the machine is busy: discard

            //ValueAddress, not Address: Address is the entry header (type, 00, name) for
            //scalars; writing there would corrupt the entry.
            bool applied;
            switch (info.Type)
            {
                case 'I':
                    int asInteger;
                    applied = int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out asInteger)
                        && asInteger >= short.MinValue && asInteger <= short.MaxValue
                        && BasicVariableTable.TrySetInteger(_memory, info.ValueAddress, (short)asInteger);
                    break;
                case 'R':
                    double asReal;
                    applied = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out asReal)
                        && BasicVariableTable.TrySetReal(_memory, info.ValueAddress, asReal);
                    break;
                case 'S':
                    //The string's data may live in the tokenised program text (literal
                    //assignment shares it), so the write refuses that range.
                    var programStart = MemUtils.WordAt(_memory, VzConstants.StartBasicProgramPtr);
                    var programEnd = MemUtils.WordAt(_memory, BasicSysVars.VariableAreaStart);
                    applied = BasicVariableTable.TrySetString(_memory, info.ValueAddress, programStart, programEnd, text);
                    break;
                default:
                    applied = false;
                    break;
            }

            if (!applied)
                SetMessage("Could not set " + info.DisplayName + " to that value.");
            RefreshVariables();
        }

        private static string TypeName(char type)
        {
            switch (type)
            {
                case 'R': return "Real";
                case 'I': return "Integer";
                case 'S': return "String";
                default: return type.ToString();
            }
        }

        //---------------------------------------------------------------------------- pins

        private void LoadPins()
        {
            _pinned.Clear();
            var saved = EmulatorSettings.BasicVariableWatchList ?? "";
            foreach (var part in saved.Split(','))
            {
                var name = part.Trim();
                if (name.Length != 0 && !_pinned.Contains(name))
                    _pinned.Add(name);
            }
        }

        private void SavePins()
        {
            EmulatorSettings.BasicVariableWatchList = string.Join(",", _pinned.ToArray());
        }

        private void btnPin_Click(object sender, EventArgs e) { PinSelected(); }
        private void miPin_Click(object sender, EventArgs e) { PinSelected(); }

        //RowName, not the cell text: group rows carry a "+ "/"- " glyph that must not end up
        //in the saved watch list.
        private void PinSelected()
        {
            if (lvVariables.SelectedItems.Count == 0)
                return;
            var name = RowName(lvVariables.SelectedItems[0]);
            if (_pinned.Contains(name))
                return;
            _pinned.Add(name);
            SavePins();
            RefreshVariables();
        }

        private void btnUnpin_Click(object sender, EventArgs e) { UnpinSelected(); }
        private void miUnpin_Click(object sender, EventArgs e) { UnpinSelected(); }

        private void UnpinSelected()
        {
            if (lvVariables.SelectedItems.Count == 0)
                return;
            var name = RowName(lvVariables.SelectedItems[0]);
            if (!_pinned.Remove(name))
                return;
            SavePins();
            RefreshVariables();
        }

        private void lvVariables_SelectedIndexChanged(object sender, EventArgs e)
        {
            var hasSelection = lvVariables.SelectedItems.Count > 0;
            var name = hasSelection ? RowName(lvVariables.SelectedItems[0]) : null;
            miPin.Enabled = hasSelection && !_pinned.Contains(name);
            miUnpin.Enabled = hasSelection && _pinned.Contains(name);
        }
    }
}