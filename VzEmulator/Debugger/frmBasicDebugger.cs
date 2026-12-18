using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using VzEmulator.Debug;

namespace VzEmulator
{
    //The BASIC source-level debugger: one window with the program listing (breakpoints in
    //the gutter, the machine's current line tinted) and a live variable watch. All ROM
    //knowledge lives in BasicSysVars and BasicVariableTable; the controller, owned by the
    //presenter, holds the stop decisions. Stock ROM only - BasicSysVars.RomLooksSupported
    //decides, and an unsupported ROM gets the notice with an inert window.
    public partial class frmBasicDebugger : Form
    {
        //Width of the click-to-toggle breakpoint strip, and where line bodies start.
        private const int GutterWidth = 26;
        private const int NumberColumnWidth = 56;
        private const int LineTextX = 92;

        private static readonly Color CurrentLineBack = Color.FromArgb(255, 251, 204);
        private static readonly Color BreakpointDot = Color.FromArgb(208, 32, 32);
        private static readonly StringFormat NumberRight = MakeTypographic(StringAlignment.Near, StringAlignment.Center);

        private readonly MachinePresenter _presenter;
        private readonly BasicDebuggerController _controller;
        private readonly IIndexer _memory;

        private readonly List<BasicLine> _lines = new List<BasicLine>();
        private readonly Dictionary<int, int> _rowByLineNumber = new Dictionary<int, int>();
        private readonly List<string> _pinned = new List<string>();
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer();

        private bool _supported;
        private bool _closing;
        private bool _wasRunning;
        private ushort _programStartWord;
        private int _currentLine; //0 = none, else the line number to tint
        private int _slowTick;

        public frmBasicDebugger(MachinePresenter presenter, BasicDebuggerController controller, IIndexer memory)
        {
            _presenter = presenter;
            _controller = controller;
            _memory = memory;
            InitializeComponent();

            lvVariables.Columns.Add("Name", 70);
            lvVariables.Columns.Add("Type", 55);
            lvVariables.Columns.Add("Value", 470);
            lvVariables.Columns.Add("Addr", 80);

            LoadPins();

            _timer.Interval = 100;
            _timer.Tick += timerRefresh_Tick;
            _controller.Halted += OnHalted;
        }

        private static StringFormat MakeTypographic(StringAlignment horizontal, StringAlignment vertical)
        {
            var format = (StringFormat)StringFormat.GenericTypographic.Clone();
            format.Alignment = horizontal;
            format.LineAlignment = vertical;
            return format;
        }

        private void frmBasicDebugger_Load(object sender, EventArgs e)
        {
            _supported = BasicSysVars.RomLooksSupported(_memory);
            if (!_supported)
            {
                //The plan's hard-code-stock-ROM decision: no per-ROM profiles, so anything
                //else gets the notice and an inert window. The listing still renders - it
                //comes from the detokenizer, which does not depend on the debug addresses.
                lblStatus.Text = "This ROM's BASIC internals are not supported by the debugger - the listing still shows the program, but breakpoints, stepping and the variable watch are inert.";
                txtLineNo.Enabled = false;
                btnAddBreakpoint.Enabled = false;
                btnClearBreakpoints.Enabled = false;
                btnContinue.Enabled = false;
                btnStep.Enabled = false;
                btnRun.Enabled = false;
            }
            else
            {
                _controller.Attach();
                _wasRunning = _controller.IsRunning;
            }

            _programStartWord = _presenter.BasicProgramStartWord;
            RebuildListing();
            RefreshVariables();
            UpdateStatus();
            _timer.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _closing = true;
            _timer.Stop();
            _controller.Halted -= OnHalted;
            base.OnFormClosed(e);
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
                    UpdateTransport();
                    RefreshHighlight();
                    RefreshVariables();
                }
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private void btnContinue_Click(object sender, EventArgs e) { ResumeAndRefresh(_controller.Continue); }
        private void btnStep_Click(object sender, EventArgs e) { ResumeAndRefresh(_controller.StepLine); }
        private void btnRun_Click(object sender, EventArgs e) { ResumeAndRefresh(_controller.Run); }

        private void ResumeAndRefresh(Action action)
        {
            if (!_supported || !QuietToStopped())
                return;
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

        private void UpdateTransport()
        {
            var stopped = _supported && !_controller.IsRunning;
            btnContinue.Enabled = stopped;
            btnStep.Enabled = stopped;
            btnRun.Enabled = stopped;
            UpdateStatus();
        }

        private void UpdateStatus()
        {
            if (!_supported)
                return; //Load put the notice there

            var where = _controller.CurrentLine == BasicSysVars.CommandLevel
                ? "command level"
                : "line " + _controller.CurrentLine;
            lblStatus.Text = _controller.IsRunning
                ? "Running at " + where + " - " + _controller.BreakpointCount + " breakpoints"
                : "Stopped at " + where + " - " + _controller.BreakpointCount + " breakpoints";
        }

        private void timerRefresh_Tick(object sender, EventArgs e)
        {
            //A new program (editor load, ROM loader, GOTO re-entry after CLEAR) moves the
            //start word; that is the cheap stand-in for "the listing changed".
            var startWord = MemUtils.WordAt(_memory, VzConstants.StartBasicProgramPtr);
            if (startWord != _programStartWord)
            {
                _programStartWord = startWord;
                RebuildListing();
            }

            if (!_supported)
                return;

            RefreshHighlight();
            UpdateTransport();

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

        private void RebuildListing()
        {
            _lines.Clear();
            _rowByLineNumber.Clear();

            var parsed = _presenter.ReadBasicProgramLines();
            if (parsed != null)
            {
                foreach (var line in parsed)
                {
                    //A duplicate line number would make the highlight ambiguous; keep the
                    //first, the way the ROM's own listing would show it.
                    if (_rowByLineNumber.ContainsKey(line.LineNumber))
                        continue;
                    _rowByLineNumber.Add(line.LineNumber, _lines.Count);
                    _lines.Add(line);
                }
            }

            lstProgram.Items.Clear();
            foreach (var line in _lines)
                lstProgram.Items.Add(line.LineNumber.ToString());
            lstProgram.Invalidate();
        }

        private void lstProgram_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _lines.Count)
                return;
            var line = _lines[e.Index];
            var font = lstProgram.Font;

            //Row colours: the row the machine is on gets the debugger tint; the row the
            //user has clicked gets the selection, which wins so a click is always answered.
            var back = SystemColors.Window;
            var fore = SystemColors.WindowText;
            if (_currentLine != 0 && line.LineNumber == _currentLine)
                back = CurrentLineBack;
            if ((e.State & DrawItemState.Selected) != 0)
            {
                back = SystemColors.Highlight;
                fore = SystemColors.HighlightText;
            }

            using (var backBrush = new SolidBrush(back))
                e.Graphics.FillRectangle(backBrush, e.Bounds);

            if (_supported && _controller.HasBreakpoint(line.LineNumber))
            {
                using (var dotBrush = new SolidBrush(BreakpointDot))
                    e.Graphics.FillEllipse(dotBrush, e.Bounds.Left + 8, e.Bounds.Top + (e.Bounds.Height - 9) / 2, 9, 9);
            }

            var numberRect = new Rectangle(e.Bounds.Left + GutterWidth, e.Bounds.Top, NumberColumnWidth, e.Bounds.Height);
            using (var foreBrush = new SolidBrush(fore))
            {
                e.Graphics.DrawString(line.LineNumber.ToString(), font, foreBrush, numberRect, NumberRight);
                e.Graphics.DrawString(line.Body, font, foreBrush,
                    new Rectangle(e.Bounds.Left + LineTextX, e.Bounds.Top, e.Bounds.Width - LineTextX, e.Bounds.Height),
                    StringFormat.GenericTypographic);
            }
        }

        private void lstProgram_Paint(object sender, PaintEventArgs e)
        {
            if (_lines.Count != 0)
                return;
            using (var brush = new SolidBrush(SystemColors.GrayText))
                e.Graphics.DrawString("No BASIC program loaded - load one in the BASIC editor, or type one in from the ROM prompt.",
                    lstProgram.Font, brush, 12, 12);
        }

        private void lstProgram_MouseDown(object sender, MouseEventArgs e)
        {
            if (!_supported)
                return;
            var index = lstProgram.IndexFromPoint(e.Location);
            if (index < 0 || index >= _lines.Count || e.X > GutterWidth)
                return; //gutter only - clicking the row itself is for selecting

            var lineNumber = _lines[index].LineNumber;
            _controller.SetBreakpoint(lineNumber, !_controller.HasBreakpoint(lineNumber));
            lstProgram.Invalidate();
            UpdateStatus();
        }

        private void btnAddBreakpoint_Click(object sender, EventArgs e) { AddBreakpointFromBox(); }

        private void txtLineNo_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
                AddBreakpointFromBox();
        }

        private void AddBreakpointFromBox()
        {
            int lineNumber;
            if (!int.TryParse(txtLineNo.Text.Trim(), out lineNumber) || lineNumber < 0)
            {
                lblStatus.Text = "Enter a line number for the breakpoint.";
                return;
            }
            if (_supported)
                _controller.SetBreakpoint(lineNumber, true);
            lstProgram.Invalidate();
            UpdateStatus();
        }

        private void btnClearBreakpoints_Click(object sender, EventArgs e)
        {
            if (!_supported)
                return;
            //Clear the controller's set, not just the listed lines: a breakpoint typed on a
            //line the listing does not show would otherwise survive.
            _controller.ClearBreakpoints();
            lstProgram.Invalidate();
            UpdateStatus();
        }

        private void RefreshHighlight()
        {
            var line = _supported ? _controller.CurrentLine : (ushort)0;
            _currentLine = line == BasicSysVars.CommandLevel ? 0 : line;

            int index;
            if (_currentLine != 0 && _rowByLineNumber.TryGetValue(_currentLine, out index) && index < lstProgram.Items.Count)
                lstProgram.SelectedIndex = index; //selecting scrolls the row into view
            else
                lstProgram.SelectedIndex = -1;
        }

        private void RefreshVariables()
        {
            var found = new List<BasicVariableInfo>();
            if (_supported)
                found = BasicVariableTable.Walk(_memory, BasicSysVars.VariableAreaStart,
                    MemUtils.WordAt(_memory, BasicSysVars.CreationWatermark));

            var byName = new Dictionary<string, BasicVariableInfo>();
            foreach (var info in found)
                if (!byName.ContainsKey(info.DisplayName))
                    byName.Add(info.DisplayName, info);

            var keep = lvVariables.SelectedItems.Count > 0 ? lvVariables.SelectedItems[0].SubItems[0].Text : null;

            lvVariables.BeginUpdate();
            try
            {
                lvVariables.Items.Clear();
                foreach (var pin in _pinned)
                {
                    BasicVariableInfo info;
                    AddVariableRow(pin, byName.TryGetValue(pin, out info) ? info : null);
                }
                foreach (var info in found)
                    if (!_pinned.Contains(info.DisplayName))
                        AddVariableRow(info.DisplayName, info);

                //Re-populating clears the selection; put it back on the same variable.
                if (keep != null)
                {
                    foreach (ListViewItem item in lvVariables.Items)
                        if (item.SubItems[0].Text == keep)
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
            if (info == null)
                item.ForeColor = SystemColors.GrayText;
            lvVariables.Items.Add(item);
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

        private void PinSelected()
        {
            if (lvVariables.SelectedItems.Count == 0)
                return;
            var name = lvVariables.SelectedItems[0].SubItems[0].Text;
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
            var name = lvVariables.SelectedItems[0].SubItems[0].Text;
            if (!_pinned.Remove(name))
                return;
            SavePins();
            RefreshVariables();
        }

        private void lvVariables_SelectedIndexChanged(object sender, EventArgs e)
        {
            var hasSelection = lvVariables.SelectedItems.Count > 0;
            var name = hasSelection ? lvVariables.SelectedItems[0].SubItems[0].Text : null;
            miPin.Enabled = hasSelection && !_pinned.Contains(name);
            miUnpin.Enabled = hasSelection && _pinned.Contains(name);
        }
    }
}