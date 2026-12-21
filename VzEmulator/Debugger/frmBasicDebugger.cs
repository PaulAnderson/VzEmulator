using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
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
        private TextBox _valueEditor; //the edit overlay shown over a value cell
        private ListViewItem _editingItem; //the row being edited, null when none
        private readonly HashSet<string> _expandedArrays = new HashSet<string>(); //array names shown with their element rows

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
            lvVariables.DoubleClick += lvVariables_DoubleClick;

            SetupValueEditor();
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

        //A DIM'd array's element rows folded into one collapsible row: the array's name
        //and its elements in slot order.
        private class ArrayGroup
        {
            public string Name;
            public readonly List<BasicVariableInfo> Elements = new List<BasicVariableInfo>();
        }

        private void RefreshVariables()
        {
            //An edit in progress owns the list: rebuilding it would orphan the overlay,
            //so hold off - the commit refreshes. An edit the machine no longer permits
            //(resumed elsewhere) is cancelled.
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

            //Fold each array's consecutive element rows into one group, keeping walk
            //order; scalars stand alone.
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

        //Whether the machine's BASIC is idle enough to write variables into: stopped in
        //the debugger, or spinning at the READY prompt. At the prompt the CPU state is
        //Running (the interpreter busy-waits on the keyboard), but no BASIC line is
        //executing and nothing reads or writes the variable area until a command runs -
        //the same window of safety the ROM itself relies on in immediate mode.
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
            //Overlay over the Value column: the row rect from the list view, shifted right
            //by the columns before it (their widths are the user's, so read them live).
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
                lblStatus.Text = "Could not set " + info.DisplayName + " to that value.";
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

        //RowName, not the cell text: group rows carry a "+ "/"- " glyph that must not
        //end up in the saved watch list.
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