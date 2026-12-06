using Konamiman.Z80dotNet;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using VzEmulator.Debug;
using VzEmulator.Screen;

namespace VzEmulator
{
    public partial class frmMemoryView : Form
    {
        const int RowLength = 8;
        const int Lines = 16;

        //Where the hex bytes of a row start and where the glyph column does. The byte mode's
        //layout, kept exactly as it was; the code mode does not use either.
        const int HexColumn = 6;
        const int CharColumn = 32;

        //The code mode's layout: address, the bytes that made it, then the instruction. Four bytes
        //is the longest instruction there is and "DD CB 06 03" is eleven characters, so sixteen is
        //where the text has to start for no row to run into the next.
        const int BytesColumn = 5;
        const int TextColumn = 17;

        CharacterScreen _screen;
        HashSet<int> SearchResults = new HashSet<int>();

        IMemoryAccessor EditingMemory;

        Timer RefreshTimer;
        Timer CursorTimer;

        int startAddr;
        bool useLightColour = true;

        int cursorLocation = 0;
        int cursorNibbleLocation = 0;
        byte cursorNibbleValue = 0;
        bool cursorBlink;

        bool wrapAround = true;
        int maxAddress = 0x10000;

        //Code mode shows instructions instead of bytes, from the start address to this one
        //inclusive. It has no cursor: the rows are instructions and not addresses, so an arrow key
        //has nothing to move along.
        bool _codeMode;
        ushort _codeEnd;
        Z80Disassembler _disassembler;
        AddressLabels _labels;

        //What is on screen right now, so a click can be answered. The listing is redrawn every
        //ten milliseconds and a click has to be resolved against the rows that were drawn, not
        //against a scan of memory: the row under the cursor is the one the user is pointing at.
        FormsGraphicsPainter _painter;
        ushort[] _rowAddresses;
        int[] _labelColumns;
        int _rowCount;

        private TextboxValidation validation = new TextboxValidation();
        private bool IsFormClosing;

        //Where the listing was before each jump into a reference, so Back can undo them one at a
        //time. A call tree is walked down and back up, and the way up has to be a stack and not a
        //single remembered address.
        Stack<int> _jumpHistory = new Stack<int>();
        frmReferences _references;

        public frmMemoryView(IMemoryAccessor memory, string Title = null)
            : this(memory, 0, 0, Title, false)
        {
        }

        //A listing of instructions rather than a dump of bytes, from Start to End inclusive.
        //
        //The range comes from the caller rather than from the form, because the caller is the one
        //that knows what was asked for: the MC start and end fields, or the hottest run in a
        //profile. The start textbox still works and retargets the listing, so typing an address
        //reads that address without reopening the window.
        public frmMemoryView(IMemoryAccessor memory, ushort start, ushort end, string Title)
            : this(memory, start, end, Title, true)
        {
        }

        private frmMemoryView(IMemoryAccessor memory, ushort start, ushort end, string Title, bool codeMode)
        {
            InitializeComponent();

            if (!string.IsNullOrEmpty(Title))
            {
                this.Text = Title;
            }

            _codeMode = codeMode;
            _codeEnd = end;

            //The code view asks for more columns than the machine has, because a whole disassembly
            //line does not fit in thirty-two. Nothing else changes: the painter is given the
            //geometry the screen was built with and renders it.
            var columns = codeMode ? ScreenConstants.CodeViewColumns : ScreenConstants.MemoryViewColumns;
            var rows = codeMode ? ScreenConstants.CodeViewRows : ScreenConstants.MemoryViewRows;
            _screen = new CharacterScreen(columns, rows);

            pictureBox1.MouseWheel += new MouseEventHandler(pictureBox1_MouseWheel);

            _painter = new FormsGraphicsPainter(pictureBox1, _screen.Cells, 5, _screen.Columns, _screen.Rows);
            _painter.UseFixedScale = true;
            //The screen's own marks are what the annotator highlights, so there is one set of
            //offsets rather than a second one the refresh has to keep in step with.
            _painter.Annotator = new SearchResultsAnnotator() { SearchResults = _screen.Marks };

            pictureBox1.MouseDown += new MouseEventHandler(pictureBox1_MouseDown);

            this.EditingMemory = memory;
            if (memory.Size > maxAddress)
            {
                //disk edit
                maxAddress = memory.Size;
                wrapAround = false;
                txtStartAddress.Text = "0x0000";
            }

            if (codeMode)
            {
                _disassembler = new Z80Disassembler(memory);
                _labels = new AddressLabels();
                _disassembler.UseLabels(_labels);
                _rowAddresses = new ushort[_screen.Rows];
                _labelColumns = new int[_screen.Rows];
                startAddr = start;
                txtStartAddress.Text = String.Format("0X{0:X4}", startAddr);

                txtLabelAddress.Visible = true;
                txtLabelName.Visible = true;
                btnRename.Visible = true;
                label2.Visible = true;
            }

            ReadAddrFromTextBox();

            RefreshTimer = new Timer();
            RefreshTimer.Interval = 10; //ms
            RefreshTimer.Tick += (v, a) => RefreshScreen();
            RefreshTimer.Start();
            CursorTimer = new Timer();
            CursorTimer.Interval = 500; //ms
            CursorTimer.Tick += (v, a) => cursorBlink = !cursorBlink;
            CursorTimer.Start();


            ClearScreen();
        }

        //Addresses the caller already knows are worth looking at, marked in the same way a
        //search is marked. RefreshScreen maps only the visible window, so a large set is safe.
        public void MarkAddresses(IEnumerable<int> addresses)
        {
            foreach (var address in addresses)
                SearchResults.Add(address);
        }

        private void pictureBox1_MouseWheel(object sender,  MouseEventArgs e)
        {
            Scroll(e.Delta);
        }
        private new void Scroll(int mouseWheelDelta)
        {
            if (mouseWheelDelta != 0)
            {
                var delta = mouseWheelDelta / RowLength;
                delta = Math.Abs(delta);
                delta >>= 3;
                if (delta == 0) delta = 1;
                delta <<= 3;
                if (mouseWheelDelta < 0) delta = 0 - delta;
                startAddr = (ushort)(startAddr - delta);
            }

            //A listing has an end, and scrolling past it would show nothing at all.
            if (_codeMode && startAddr > _codeEnd)
                startAddr = _codeEnd;

            txtStartAddress.Text = string.Format("0X{0:X4}", startAddr);
        }
        private void ClearScreen()
        {
            _screen.Clear(useLightColour);
        }
        private void RefreshScreen()
        {
            if (_codeMode)
                RefreshCodeScreen();
            else
                RefreshByteScreen();
        }

        private void RefreshByteScreen()
        {
            var blockAddr = startAddr;

            _screen.ClearMarks();

            for (var line = 0; line < Lines; line++ )
            {
                var blockAddrChars = 4;
                if (blockAddr > 0xFFFF) blockAddrChars = 5;
                var blockAddrStr = string.Format($"{{0:X{blockAddrChars}}}", blockAddr);

                _screen.WriteString(line, 0, "     ", true);
                _screen.WriteString(line, 0, blockAddrStr,true);

                for (var i = 0; i < RowLength; i++ )
                {
                    var isCursorLocation = cursorLocation == i + line * RowLength;
                    var value = EditingMemory[blockAddr + i];
                    var valueStr = string.Format("{0:X2}", value);
                    var colour = !(isCursorLocation & cursorBlink & (this.ActiveControl==null));

                    _screen.WriteString(line, HexColumn + i * 3, valueStr, colour); //Write hex value
                    _screen.WriteCell(line, CharColumn + i, CharacterScreen.Encode(value, colour)); //Write char value

                    //Use the annotator to highlight search results. This converts the memory address
                    //to a screen location: both hex digits of the byte, and the glyph it draws.
                    if (SearchResults.Contains(blockAddr + i))
                    {
                        _screen.Mark(line, HexColumn + i * 3, 2);
                        _screen.MarkCell(line, CharColumn + i);
                    }

                    if (isCursorLocation && cursorNibbleLocation > 0)
                    {
                        //Show edit to high nibble
                        _screen.WriteString(line, HexColumn + i * 3, string.Format("{0:X1}", cursorNibbleValue>>4), true);
                    }

                    _screen.WriteCell(line, HexColumn + i * 3 + 2, 0x60);
                    if (value == 20) _screen.WriteCell(line, HexColumn + i * 3 + 2, ((byte)'*') + 0x40);
                }
                blockAddr += (ushort)RowLength;
            }
        }

        //Instructions rather than bytes. One row is one instruction, so the rows advance by the
        //length of each instruction and never overlap, and a listing that ran out of room says so
        //rather than looking as though the program ended.
        private void RefreshCodeScreen()
        {
            _screen.Clear(useLightColour);
            _screen.ClearMarks();

            _rowCount = 0;
            for (var i = 0; i < _screen.Rows; i++)
                _labelColumns[i] = -1;

            if (_codeEnd < startAddr)
            {
                _screen.WriteString(0, 0, "End is below the start address", false);
                _screen.WriteString(1, 0, "Set MC Start and MC End first", false);
                return;
            }

            var rows = _disassembler.Disassemble((ushort)startAddr, _codeEnd, _screen.Rows);

            //A row that did not fit gives its place to the notice, so the listing never claims to
            //be complete when it is not.
            var noticeRow = -1;
            if (_disassembler.StoppedEarly && rows.Count >= _screen.Rows)
            {
                rows.RemoveAt(rows.Count - 1);
                noticeRow = _screen.Rows - 1;
            }

            for (var row = 0; row < rows.Count; row++)
            {
                var line = rows[row];
                _rowAddresses[row] = line.Address;

                //Names are handed out as the listing is drawn, so the first row to reach a target
                //names it and every later row that reaches the same target reads the same way.
                _disassembler.NameTarget(line);

                //Data is dim, so a byte the table has no answer for does not read as an instruction.
                var colour = !line.IsData;

                _screen.WriteString(row, 0, String.Format("{0:X4} ", line.Address), true);
                _screen.WriteString(row, BytesColumn, line.Bytes, colour);
                _screen.WriteString(row, TextColumn, _disassembler.Text(line), colour);

                var marked = SearchResults.Contains(line.Address) || line.IsData;
                if (marked)
                    _screen.Mark(row, 0, TextColumn + _disassembler.Text(line).Length);

                //The row a name is attached to, named at the right-hand end so the column lines up
                //down the listing. Where the name starts is remembered, because clicking it is how
                //a reference is asked for.
                var name = _labels.NameAt(line.Address);
                if (name != null && name != "")
                {
                    var at = _screen.Columns - name.Length;
                    if (at > TextColumn)
                    {
                        _screen.WriteString(row, at, name, false);
                        _screen.Mark(row, at, name.Length);
                        _labelColumns[row] = at;
                    }
                }
            }

            _rowCount = rows.Count;

            if (noticeRow >= 0)
            {
                _screen.WriteString(noticeRow, 0,
                    "more from " + String.Format("0X{0:X4}", _disassembler.TruncatedAt), false);
            }
        }

        //A listing moves by screens of bytes rather than by a cursor, because there is no cursor to
        //move: the rows are instructions and not addresses.
        private void ScrollCode(Keys keyData)
        {
            switch (keyData)
            {
                case Keys.Home:
                    startAddr = 0;
                    break;
                case Keys.PageUp:
                    startAddr -= RowLength * Lines;
                    break;
                case Keys.PageDown:
                    startAddr += RowLength * Lines;
                    break;
                case Keys.End:
                    startAddr = _codeEnd;
                    break;
                default:
                    return;
            }

            if (startAddr < 0) startAddr = 0;
            if (startAddr > _codeEnd) startAddr = _codeEnd;
            txtStartAddress.Text = string.Format("0X{0:X4}", startAddr);
        }

        private void btnRename_Click(object sender, EventArgs e)
        {
            if (!_codeMode)
                return;

            ushort address;
            try
            {
                address = MemUtils.StringToUShort(txtLabelAddress.Text);
            }
            catch (Exception)
            {
                return;
            }

            //Everything is resolved when the text is formed rather than baked into the decode, so
            //this is the whole of the work: the next render names the target everywhere.
            _labels.SetName(address, txtLabelName.Text);
        }

        private void btnSearch_Click(object sender, EventArgs e)
        {
            bool addSearch = (SearchResults.Count == 0);
            var searchTerm = MemUtils.StringToByte(txtSearch.Text);
            if (addSearch)
                for (var i=0;i< EditingMemory.Size;i++)
                {
                    if (EditingMemory[i] == searchTerm)
                        SearchResults.Add(i);
                }
            else
                for (var i = 0; i < EditingMemory.Size; i++)
                {
                    if (EditingMemory[i] != searchTerm && SearchResults.Contains(i))
                        SearchResults.Remove(i);
                }
        }
        private void btnClear_Click(object sender, EventArgs e)
        {
            SearchResults.Clear();
        }

        private void txtStartAddress_Validating(object sender, CancelEventArgs e)
        {
            if (IsFormClosing) return;

            validation.ValueTextBox_Validate(sender, e);
        }

        private void txtStartAddress_Leave(object sender, EventArgs e)
        {
            ReadAddrFromTextBox();
        }
        private void ReadAddrFromTextBox()
        {
            try
            {
                startAddr = MemUtils.StringToUShort(txtStartAddress.Text);
            }
            catch (Exception )
            {
                //do nothing
            }
        }

        private void frmMemoryView_KeyDown(object sender, KeyEventArgs e)
        {
            if (this.ActiveControl != null)
            {
                //Search controls
                if (e.KeyData == Keys.Tab)
                    this.ActiveControl = null; //set focus to main editor

                return;
            }

            if (_codeMode)
            {
                ScrollCode(e.KeyData);
                return;
            }

            //Main editor

            bool cursorMoved = false;
            switch (e.KeyData)
            {
                case Keys.Home:
                    startAddr = 0;
                    cursorMoved = true;
                    break;
                case Keys.PageUp:
                    startAddr -= RowLength*Lines;
                    cursorMoved = true;
                    break;
                case Keys.PageDown:
                    startAddr += RowLength * Lines;
                    cursorMoved = true;
                    break;
                case Keys.Up:
                    cursorLocation -= RowLength;
                    cursorMoved = true;
                    break;
                case Keys.Down:
                    cursorLocation += RowLength;
                     cursorMoved = true;
                    break;
                case Keys.Left:
                    cursorMoved = true;
                    if (cursorNibbleLocation==0)
                        cursorLocation--;
                    break;
                case Keys.Right:
                    cursorLocation++;
                    cursorMoved = true;
                    break;
                case Keys.End:
                    startAddr = (EditingMemory.Size - (RowLength * Lines));
                    cursorMoved = true;
                    break;
                default:
                    try
                    {
                        var key = ((char)e.KeyCode).ToString();
                        var value = Byte.Parse(key, System.Globalization.NumberStyles.HexNumber);
                        if (cursorNibbleLocation == 0)
                        {
                            cursorNibbleValue = (byte)((value & 0x0F) << 4);
                            cursorNibbleLocation = 1;
                        } else
                        {
                            var addr = startAddr + cursorLocation;
                            if (wrapAround && addr >= maxAddress) addr -= maxAddress;
                            Console.WriteLine($"Writing {value:X2} to {(addr):X4}");
                            EditingMemory[addr] = (byte)(cursorNibbleValue | (byte)(value & 0x0F));
                            cursorLocation++;
                            cursorMoved = true;

                        }
                    }
                    catch (Exception)
                    {
                        //do nothing
                    }
                    break;
            }
            if (cursorMoved)
            {
                //Clear nibble editing
                cursorNibbleLocation = 0;
                cursorNibbleValue = 0;

                //Validate cursor position, scroll if off edge
                if (cursorLocation >= RowLength * Lines)
                {
                    cursorLocation -= RowLength;
                    startAddr += RowLength;
                }
                if (cursorLocation < 0)
                {
                    cursorLocation += RowLength;
                    startAddr -= RowLength;
                }

            }

            //validate memory postion. Wrap around if out of range
            if (wrapAround)
            {
                if (startAddr < 0)
                {
                    //use startAddr to store the offset from the end of memory, to position the cursor in the expected place
                    var cursorOffset = startAddr;
                    if (cursorOffset > 0) cursorOffset = 0;

                    startAddr = maxAddress - RowLength * Lines;

                    //set cursor position based on earlier calculated offset from end of memory
                    cursorLocation = RowLength*Lines + cursorOffset;
                }
                if (startAddr > maxAddress - RowLength * Lines)
                {
                    startAddr = 0;
                    cursorLocation = 0;
                }
            } else
            {
                //start memory view at 0, set cursor to location 0
                if (startAddr < 0) startAddr = 0;
                if (startAddr > maxAddress - RowLength * Lines) startAddr = maxAddress - RowLength * Lines;
            }

        }

        private void frmMemoryView_Load(object sender, EventArgs e)
        {
            foreach (Control ctrl in pnlTop.Controls)
            {
                ctrl.PreviewKeyDown += Button_PreviewKeyDown;
            }

            this.ActiveControl = null;
        }

        private void Button_PreviewKeyDown(object sender, PreviewKeyDownEventArgs e)
        {
            e.IsInputKey = true;
        }

        private void frmMemoryView_ResizeEnd(object sender, EventArgs e)
        {
            //Text = $"Memory View - {EditingMemory.ToString()} - {EditingMemory.Size} bytes. Size: {this.Size.Width}x{this.Size.Height}";
        }

        private void frmMemoryView_FormClosing(object sender, FormClosingEventArgs e)
        {
            IsFormClosing = true;

            //The list is a window on this listing, so it cannot outlive it: a click in it would be
            //a click on a form that has gone.
            if (_references != null)
                _references.Close();
        }

        private void pictureBox1_Click(object sender, EventArgs e)
        {
            this.ActiveControl = null;
        }

        //Clicking the name a label was given is how the references to it are asked for. The name
        //rather than the row, because the name is the thing that stands for an address: the row
        //under a click is wherever the listing happened to be scrolled to.
        private void pictureBox1_MouseDown(object sender, MouseEventArgs e)
        {
            if (!_codeMode)
                return;

            int row, column;
            if (!CellAt(e.Location, out row, out column))
                return;
            if (row >= _rowCount || _labelColumns[row] < 0 || column < _labelColumns[row])
                return;

            ShowReferencesTo(_rowAddresses[row]);
        }

        //Which cell of the listing a click landed on. The painter works out the rectangle the
        //screen is drawn into for itself, so the cell size is asked of it rather than assumed:
        //the same arithmetic written twice is how a click starts landing on the wrong row.
        private bool CellAt(Point location, out int row, out int column)
        {
            row = 0;
            column = 0;

            //The text renderer is the one that drew the screen, so it is the one asked where the
            //screen was drawn. This form is never in graphics mode, so there is only one to ask.
            var rect = _painter.TextModeRenderer.RenderedArea(pictureBox1.ClientSize.Width,
                pictureBox1.ClientSize.Height);
            if (rect.Width < 1 || rect.Height < 1)
                return false;

            var cellWidth = rect.Width / _screen.Columns;
            var cellHeight = rect.Height / _screen.Rows;
            if (cellWidth < 1 || cellHeight < 1)
                return false;

            var x = location.X - rect.Left;
            var y = location.Y - rect.Top;
            if (x < 0 || y < 0)
                return false;

            row = y / cellHeight;
            column = x / cellWidth;
            if (row >= _screen.Rows || column >= _screen.Columns)
                return false;

            return true;
        }

        //The instructions that branch or call an address, in a list you can go into. The
        //references are marked in the listing at the same time, so the answer survives this window
        //being closed: scrolling to one of them shows the reference where it was found.
        private void ShowReferencesTo(ushort address)
        {
            foreach (var reference in _disassembler.FindReferences(address))
                SearchResults.Add(reference.Address);

            var name = _labels.NameAt(address);
            if (name == null || name == "")
                name = String.Format("0X{0:X4}", address);

            //One window rather than one per click, so a second label does not bury the first under
            //it. It is shown rather than displayed, because the listing behind it has to stay
            //readable and clickable while the list is being walked.
            if (_references == null)
            {
                _references = new frmReferences(this);
                _references.FormClosed += _references_FormClosed;
                _references.Show(this);
            }

            _references.ShowReferences(_disassembler, address, name);
            _references.BringToFront();
        }

        private void _references_FormClosed(object sender, FormClosedEventArgs e)
        {
            _references = null;
            _jumpHistory.Clear();
        }

        //Whether there is anywhere to go back to. The list asks so it can grey the button out
        //rather than let a click do nothing and leave the user wondering why.
        public bool CanGoBack
        {
            get { return _jumpHistory.Count > 0; }
        }

        //Move the listing so the given instruction is the first row on screen, remembering where it
        //was so the walk can be undone.
        //
        //The listing's end is widened rather than the jump refused. A reference is found by a scan
        //of all of memory, so a call from the ROM into the middle of a program is normal, and
        //refusing it would mean the commonest click in the window did nothing. Walking out of the
        //listed range is what following a call into a library looks like, so the range grows to
        //cover it rather than fighting it.
        internal void GotoAddress(int address)
        {
            _jumpHistory.Push(startAddr);

            if (address > _codeEnd)
                _codeEnd = (ushort)address;

            startAddr = address;

            txtStartAddress.Text = string.Format("0X{0:X4}", startAddr);
        }

        //Undo the last jump. Pressed until the history runs out, which leaves the listing where it
        //was before any of them.
        internal void GoBack()
        {
            if (_jumpHistory.Count == 0)
                return;

            startAddr = _jumpHistory.Pop();
            txtStartAddress.Text = string.Format("0X{0:X4}", startAddr);
        }


    }
}