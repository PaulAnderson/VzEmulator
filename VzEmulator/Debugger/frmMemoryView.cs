using Konamiman.Z80dotNet;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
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

        const int HexColumn = 6;
        const int CharColumn = 32;

        const int BytesColumn = 5;
        const int TextColumn = 17;

        CharacterScreen _screen;

        HashSet<int> SearchResults = new HashSet<int>();

        HashSet<int> _searchHits = new HashSet<int>();

        List<int> _matchAddresses = new List<int>();

        byte[] _activePattern = new byte[0];

        int _matchCursor = -1;

        IMemoryAccessor EditingMemory;
        public IMemoryAccessor EditingMemoryAccessor => EditingMemory;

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

        bool _decodedMode;

        bool[] _printableFlags = new bool[RowLength * Lines];

        //Code mode shows instructions instead of bytes, from the start address to this one
        //inclusive. It has no cursor: the rows are instructions and not addresses, so an arrow key
        //has nothing to move along.
        bool _codeMode;
        ushort _codeEnd;
        Z80Disassembler _disassembler;
        AddressLabels _labels;

        //The machine, when the caller handed one over, and the state that follows it. Null in the
        //byte view and in every other window this form opens for, so every piece of following is
        //guarded on it and none of those windows change what they do.
        ICpu _cpu;
        bool _following;
        Timer FollowTimer;

        //Ticking the box from code - when scrolling turns following off, say - must not bounce back
        //through the box's own handler and turn following on again.
        bool _changingFollowBox;

        //What is on screen right now, so a click can be answered. The listing is redrawn every
        //ten milliseconds and a click has to be resolved against the rows that were drawn, not
        //against a scan of memory: the row under the cursor is the one the user is pointing at.
        FormsGraphicsPainter _painter;
        SearchResultsAnnotator _annotator;
        ushort[] _rowAddresses;
        int[] _labelColumns;
        int _rowCount;

        //What was decoded on the last pass. Kept rather than left as a local because the follow
        //decision has to know where the last row ends, and so has the highlight.
        List<DecodedInstruction> _rows;
        int _pcRow = -1;

        private TextboxValidation validation = new TextboxValidation();
        private bool IsFormClosing;

        //Where the listing was before each jump into a reference, so Back can undo them one at a
        //time. A call tree is walked down and back up, and the way up has to be a stack and not a
        //single remembered address.
        Stack<int> _jumpHistory = new Stack<int>();
        frmReferences _references;
        frmSearchResults _searchResults;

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

        //The same listing, with the machine alongside it so it can be followed. Following is not
        //switched on by asking for the listing: the box starts unticked and the listing is static
        //until it is asked to move.
        public frmMemoryView(IMemoryAccessor memory, ushort start, ushort end, string Title, ICpu cpu)
            : this(memory, start, end, Title, true, cpu)
        {
        }

        private frmMemoryView(IMemoryAccessor memory, ushort start, ushort end, string Title, bool codeMode)
            : this(memory, start, end, Title, codeMode, null)
        {
        }

        private frmMemoryView(IMemoryAccessor memory, ushort start, ushort end, string Title,
            bool codeMode, ICpu cpu)
        {
            InitializeComponent();

            if (!string.IsNullOrEmpty(Title))
            {
                this.Text = Title;
            }

            _codeMode = codeMode;
            _codeEnd = end;
            _cpu = cpu;

            //The code view asks for more columns than the machine has, because a whole disassembly
            //line does not fit in thirty-two. Nothing else changes: the painter is given the
            //geometry the screen was built with and renders it.
            var columns = codeMode ? ScreenConstants.CodeViewColumns : ScreenConstants.MemoryViewColumns;
            var rows = codeMode ? ScreenConstants.CodeViewRows : ScreenConstants.MemoryViewRows;
            _screen = new CharacterScreen(columns, rows);

            pictureBox1.MouseWheel += new MouseEventHandler(pictureBox1_MouseWheel);

            _painter = new FormsGraphicsPainter(pictureBox1, _screen.Cells, 5, _screen.Columns, _screen.Rows);
            _painter.UseFixedScale = true;
            //Enter in the search box runs the search.
            txtSearch.KeyDown += TxtSearch_KeyDown;

            //The screen's own marks are what the annotator highlights, so there is one set of
            //offsets rather than a second one the refresh has to keep in step with. The annotator
            //is kept because the code view marks a second kind of highlight into it - the row the
            //machine is on - and that has to be told apart from a search hit on screen.
            _annotator = new SearchResultsAnnotator();
            _annotator.SearchResults = _screen.Marks;
            _painter.Annotator = _annotator;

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

                if (_cpu != null)
                {
                    //Only a listing that was handed a machine can follow one. The box starts
                    //unticked, so asking for a listing shows a listing and not a moving window.
                    chkFollow.Visible = true;
                    //Built and stopped here rather than started: the box starts un-ticked, so
                    //nothing follows until it is asked to, and starting a timer whose every tick
                    //immediately returns would only be confusing to read.
                    FollowTimer = new Timer();
                    FollowTimer.Interval = 250; //ms
                    FollowTimer.Tick += (v, a) => FollowMachine();
                }
            }
            else
            {
                chkDecoded.Visible = true;
                _decodedMode = EmulatorSettings.MemoryViewDecodedMode;
                chkDecoded.Checked = _decodedMode;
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
            //The user's own scrolling takes over. Stated before the window moves, so a following
            //tick cannot slip in between the two and move it back.
            StopFollowing();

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
            _annotator.SearchHits.Clear();

            _annotator.PointerResults.Clear();
            _annotator.StringResults.Clear();

            if (_decodedMode)
            {
                MemUtils.MarkPrintableRuns(EditingMemory, startAddr, RowLength * Lines, _printableFlags);

                for (var line = 0; line < Lines; line++)
                {
                    DrawDecodedRow(line, blockAddr);
                    blockAddr += (ushort)RowLength;
                }
                return;
            }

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

        private void DrawDecodedRow(int line, int blockAddr)
        {
            var blockAddrChars = 4;
            if (blockAddr > 0xFFFF) blockAddrChars = 5;
            var blockAddrStr = string.Format($"{{0:X{blockAddrChars}}}", blockAddr);

            _screen.WriteString(line, 0, "     ", true);
            _screen.WriteString(line, 0, blockAddrStr, true);

            var windowStart = line * RowLength;

            for (var slot = 0; slot < RowLength / 2; slot++)
            {
                var word = MemUtils.WordAt(EditingMemory, blockAddr + slot * 2);
                var at = HexColumn + slot * 5;

                var isCursorWord = cursorLocation >= 0 && cursorLocation / 2 == slot;
                var colour = !(isCursorWord & cursorBlink & (this.ActiveControl == null));

                _screen.WriteString(line, at, word.ToString("X4") + " ", colour);
                if (MemUtils.IsPointerCandidate(word, EditingMemory.Size, blockAddr))
                    _screen.Mark(line, at, 4, _annotator.PointerResults);
            }

            _screen.WriteString(line, 25, "      ", true);
            _screen.WriteString(line, 40, "        ", true);

            for (var i = 0; i < RowLength; i++)
            {
                var value = EditingMemory[blockAddr + i];
                var isCursorByte = cursorLocation == windowStart + i;
                var colour = !(isCursorByte & cursorBlink & (this.ActiveControl == null));

                var shown = MemUtils.IsPrintable(value) ? value : (byte)'.';
                _screen.WriteCell(line, CharColumn + i, CharacterScreen.Encode(shown, colour));

                if (_printableFlags[windowStart + i])
                    _screen.Mark(line, CharColumn + i, 1, _annotator.StringResults);

                // Search hits take precedence over general search results/flux/etc.
                // Check for search hits anywhere in this row. Mark the entire row if any byte is a hit.
                bool isSearchHitRow = Enumerable.Range(0, RowLength).Any(j => _searchHits.Contains(blockAddr + j));
                if (isSearchHitRow)
                {
                    // Mark the entire row in both hex and char columns
                    _screen.Mark(line, HexColumn, RowLength * 5 );
                    _screen.MarkCell(line, CharColumn);
                }
                else if (SearchResults.Contains(blockAddr + i))
                {
                    _screen.Mark(line, HexColumn + (i / 2) * 5 + (i % 2) * 2, 2);
                    _screen.MarkCell(line, CharColumn + i);
                }
            }

            if (cursorNibbleLocation > 0)
            {
                var i = cursorLocation - windowStart;
                if (i >= 0 && i < RowLength)
                    _screen.WriteString(line, HexColumn + (i / 2) * 5 + (i % 2) * 2,
                        string.Format("{0:X1}", cursorNibbleValue >> 4), true);
            }
        }

        //Instructions rather than bytes. One row is one instruction, so the rows advance by the
        //length of each instruction and never overlap, and a listing that ran out of room says so
        //rather than looking as though the program ended.
        private void RefreshCodeScreen()
        {
            _screen.Clear(useLightColour);
            _screen.ClearMarks();
            _annotator.SearchHits.Clear();

            //The machine's row goes too, so it is cleared here with the rest rather than being
            //tracked across a window that has just moved.
            _annotator.FollowResults.Clear();
            _pcRow = -1;

            _rowCount = 0;
            _rows = null;
            for (var i = 0; i < _screen.Rows; i++)
                _labelColumns[i] = -1;

            if (_codeEnd < startAddr)
            {
                _screen.WriteString(0, 0, "End is below the start address", false);
                _screen.WriteString(1, 0, "Set MC Start and MC End first", false);
                return;
            }

            _rows = _disassembler.Disassemble((ushort)startAddr, _codeEnd, _screen.Rows);

            //A row that did not fit gives its place to the notice, so the listing never claims to
            //be complete when it is not.
            var noticeRow = -1;
            if (_disassembler.StoppedEarly && _rows.Count >= _screen.Rows)
            {
                _rows.RemoveAt(_rows.Count - 1);
                noticeRow = _screen.Rows - 1;
            }

            for (var row = 0; row < _rows.Count; row++)
            {
                var line = _rows[row];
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

            _rowCount = _rows.Count;

            if (noticeRow >= 0)
            {
                _screen.WriteString(noticeRow, 0,
                    "more from " + String.Format("0X{0:X4}", _disassembler.TruncatedAt), false);
            }

            //The row the machine is on, marked on every pass and not only when following moves the
            //window: between two follow ticks the PC walks down the middle of the screen and the
            //highlight has to walk with it. Cost is one scan of the rows already drawn.
            if (_cpu != null)
            {
                _pcRow = FindPcRow((int)_cpu.Registers.PC);
                if (_pcRow >= 0)
                    _screen.Mark(_pcRow, 0, TextColumn + _disassembler.Text(_rows[_pcRow]).Length,
                        _annotator.FollowResults);
            }
        }

        //Which drawn row the machine is on, or -1 when it is not on screen. The upper bound of a
        //row is the address the row below it starts at, which is what puts a PC that landed
        //mid-instruction on the right row without needing to know how long the instruction is.
        private int FindPcRow(int pc)
        {
            if (_rowCount == 0 || _rows == null)
                return -1;

            var last = _rowCount - 1;

            //The last row has no row below it to bound it with, so it is bounded by the end of the
            //instruction drawn on it. Everything past that is off the screen, above or below.
            var end = _rows[last].Address + _rows[last].Length;

            if (pc < _rowAddresses[0] || pc >= end)
                return -1;

            for (var row = 0; row < last; row++)
            {
                if (pc >= _rowAddresses[row] && pc < _rowAddresses[row + 1])
                    return row;
            }

            return last;
        }

        private void FollowMachine()
        {
            if (!_following || _cpu == null)
                return;

            var pc = _cpu.Registers.PC;

            var row = FindPcRow((int)pc);

            //Nothing to follow onto until there are rows on screen.
            if (row < 0)
            {
                if (pc > _codeEnd)
                    _codeEnd = pc;

                MoveListingTo(pc);
                return;
            }

            var margin = _screen.Rows / 4;

            if (row >= margin && row < _screen.Rows - margin)
                return;

            if (row >= _screen.Rows - margin)
            {
                var centre = row - _screen.Rows / 2;
                if (centre < 0) centre = 0;
                MoveListingTo(_rowAddresses[centre]);
            }
        }

        private void MoveListingTo(int address)
        {
            if (address == startAddr)
                return;

            startAddr = address;

            if (txtStartAddress.Focused)
                return;

            txtStartAddress.Text = string.Format("0X{0:X4}", startAddr);
        }

        private void SetFollowing(bool follow)
        {
            if (chkFollow != null && chkFollow.Checked != follow)
            {
                _changingFollowBox = true;
                try
                {
                    chkFollow.Checked = follow;
                }
                finally
                {
                    _changingFollowBox = false;
                }
            }

            _following = follow && _cpu != null;

            if (!_following)
            {
                if (FollowTimer != null)
                    FollowTimer.Stop();
                return;
            }

            if (FollowTimer == null)
                return;

            FollowTimer.Start();
            FollowMachine();
        }

        private void StopFollowing()
        {
            if (!_following)
                return;

            SetFollowing(false);
        }

        private void chkFollow_CheckedChanged(object sender, EventArgs e)
        {
            if (_changingFollowBox)
                return;

            SetFollowing(chkFollow.Checked);
        }

        private void SetDecodedMode(bool decoded)
        {
            if (_decodedMode == decoded)
                return;

            _decodedMode = decoded;
            if (chkDecoded != null && chkDecoded.Checked != decoded)
                chkDecoded.Checked = decoded;

            EmulatorSettings.MemoryViewDecodedMode = decoded;

            this.ActiveControl = null;
        }

        private void chkDecoded_CheckedChanged(object sender, EventArgs e)
        {
            SetDecodedMode(chkDecoded.Checked);
        }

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

            StopFollowing();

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

            _labels.SetName(address, txtLabelName.Text);
        }

        private void btnSearch_Click(object sender, EventArgs e)
        {
            RunSearch();
        }

        private void RunSearch()
        {
            byte[] pattern;
            string error;

            if (!MemorySearch.TryParseTerm(txtSearch.Text, chkHex.Checked, out pattern, out error))
            {
                MessageBox.Show(this, error, "Search", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var matches = MemorySearch.FindMatches(EditingMemory, pattern);

            _searchHits.Clear();
            _matchAddresses.Clear();
            foreach (var address in matches)
            {
                _matchAddresses.Add(address);
                for (var offset = 0; offset < pattern.Length; offset++)
                    _searchHits.Add(address + offset);
            }

            _activePattern = pattern;
            _matchCursor = -1;

            UpdateHitButtons();

            if (_searchResults != null && !_searchResults.IsDisposed)
                _searchResults.ShowHits(_matchAddresses, _activePattern);
        }

        private void TxtSearch_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                RunSearch();
                e.Handled = true;
            }
        }

        private void btnClear_Click(object sender, EventArgs e)
        {
            _searchHits.Clear();
            _matchAddresses.Clear();
            _activePattern = new byte[0];
            _matchCursor = -1;
            UpdateHitButtons();

            if (_searchResults != null && !_searchResults.IsDisposed)
                _searchResults.Close();
        }

        private void UpdateHitButtons()
        {
            var hasHits = _matchAddresses.Count > 0;
            btnNext.Enabled = hasHits;
            btnPrev.Enabled = hasHits;
        }

        private void btnNext_Click(object sender, EventArgs e)
        {
            MoveToNextHit();
        }

        private void MoveToNextHit()
        {
            if (_matchAddresses.Count == 0)
                return;

            int target;
            if (_matchCursor < 0)
            {
                var next = MemorySearch.FirstHitAtOrAfter(_matchAddresses, startAddr);
                if (next < 0)
                    next = _matchAddresses[0];    //Wrapped to the first hit
                _matchCursor = _matchAddresses.IndexOf(next);
                target = next;
            }
            else
            {
                _matchCursor = (_matchCursor + 1) % _matchAddresses.Count;
                target = _matchAddresses[_matchCursor];
            }

            ShowHit(target);
        }

        private void btnPrev_Click(object sender, EventArgs e)
        {
            MoveToPrevHit();
        }

        private void MoveToPrevHit()
        {
            if (_matchAddresses.Count == 0)
                return;

            int target;
            if (_matchCursor < 0)
            {
                var previous = MemorySearch.LastHitAtOrBefore(_matchAddresses, startAddr);
                if (previous < 0)
                    previous = _matchAddresses[_matchAddresses.Count - 1];  //Wrapped to the last
                _matchCursor = _matchAddresses.IndexOf(previous);
                target = previous;
            }
            else
            {
                _matchCursor = (_matchCursor - 1 + _matchAddresses.Count) % _matchAddresses.Count;
                target = _matchAddresses[_matchCursor];
            }

            ShowHit(target);
        }

        private void ShowHit(int address)
        {
            var lastTopRow = System.Math.Max(0, EditingMemory.Size - RowLength * Lines);
            var target = System.Math.Max(0, System.Math.Min(address, lastTopRow));

            GotoAddress(target, false);

            if (_searchResults != null && !_searchResults.IsDisposed)
                _searchResults.SelectHit(_matchCursor);
        }

        private void btnResults_Click(object sender, EventArgs e)
        {
            if (_searchResults == null || _searchResults.IsDisposed)
            {
                _searchResults = new frmSearchResults(this);
                _searchResults.FormClosed += new FormClosedEventHandler(_searchResults_FormClosed);
                _searchResults.Show(this);
            }
            _searchResults.BringToFront();
        }

        private void _searchResults_FormClosed(object sender, FormClosedEventArgs e)
        {
            _searchResults = null;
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
            if (e.KeyCode == Keys.F3)
            {
                if (e.Shift)
                    MoveToPrevHit();
                else
                    MoveToNextHit();
                e.Handled = true;
                return;
            }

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

            if (e.Control && e.KeyCode == Keys.D)
            {
                SetDecodedMode(!_decodedMode);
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

            if (_references != null)
                _references.Close();
        }

        private void pictureBox1_Click(object sender, EventArgs e)
        {
            this.ActiveControl = null;
        }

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

        //Which cell of the listing a click landed on.  
        private bool CellAt(Point location, out int row, out int column)
        {
            row = 0;
            column = 0;

 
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

 
        private void ShowReferencesTo(ushort address)
        {
            foreach (var reference in _disassembler.FindReferences(address))
                SearchResults.Add(reference.Address);

            var name = _labels.NameAt(address);
            if (name == null || name == "")
                name = String.Format("0X{0:X4}", address);

 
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
        }

        public bool CanGoBack
        {
            get { return _jumpHistory.Count > 0; }
        }
         
        internal void GotoAddress(int address)
        {
            GotoAddress(address, true);
        }
 
        internal void GotoAddress(int address, bool recordHistory)
        {
            StopFollowing();

            if (recordHistory)
                _jumpHistory.Push(startAddr);

            if (address > _codeEnd)
                _codeEnd = (ushort)address;

            startAddr = address;

            txtStartAddress.Text = string.Format("0X{0:X4}", startAddr);
        }

        internal void GoBack()
        {
            if (_jumpHistory.Count == 0)
                return;

            startAddr = _jumpHistory.Pop();
            txtStartAddress.Text = string.Format("0X{0:X4}", startAddr);
        }


    }
}