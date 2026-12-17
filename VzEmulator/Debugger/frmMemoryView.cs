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

        //Byte mode's second layout: 16-bit words and an ASCII column instead of hex bytes and
        //raw glyphs. Byte mode only; the code view has no say in it and never shows the box.
        bool _decodedMode;

        //Which bytes of the visible window are part of a printable run, scanned once per
        //refresh over the whole window rather than per row, so a string that straddles a row
        //boundary is still found. Reused rather than reallocated a hundred times a second.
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
                //The decoded box belongs to the byte view, which is the only mode it changes, so
                //it starts hidden and only this constructor shows it. The mode it restores is
                //the last one the user chose; setting the flag before the box means the box's
                //own handler's early-out leaves it alone rather than overwriting the setting.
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

            //The two decoded-mode highlight sets are caller-owned, so ClearMarks does not
            //touch them and they are cleared here, every pass, the way the code view clears
            //its follow set.
            _annotator.PointerResults.Clear();
            _annotator.StringResults.Clear();

            if (_decodedMode)
            {
                //Printable runs are scanned over the whole window at once, not per row, so a
                //string that straddles a row boundary is still found. The scan costs one pass
                //over the same 128 bytes the render loop below reads anyway.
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

        //One row of the decoded layout: the address, four little-endian words, and an ASCII
        //column at the column the hex mode's glyphs used. Words pair relative to the row's
        //first byte rather than to an aligned boundary - at an odd start address the first
        //word is the first two bytes on the row, which is what the machine reads from here.
        //
        //The gaps are blanked rather than skipped: the refresh never clears the screen, and
        //the hex layout writes columns 6..29, so a mode switch would otherwise leave stale
        //hex digits between the words and where the old hex columns ended.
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

                //The whole word takes the cursor's blink, so the pair being edited reads as
                //one thing rather than as two unrelated digits.
                var isCursorWord = cursorLocation >= 0 && cursorLocation / 2 == slot;
                var colour = !(isCursorWord & cursorBlink & (this.ActiveControl == null));

                //The trailing space is the gap to the next word, so every column 6..25 is
                //written and nothing between the words is left over from the hex layout.
                _screen.WriteString(line, at, word.ToString("X4") + " ", colour);

                //Pointer candidates are a salience aid, not a proof - see IsPointerCandidate.
                if (MemUtils.IsPointerCandidate(word, EditingMemory.Size, blockAddr))
                    _screen.Mark(line, at, 4, _annotator.PointerResults);
            }

            //The gap after the words and the spare columns at the end of the row.
            _screen.WriteString(line, 25, "      ", true);
            _screen.WriteString(line, 40, "        ", true);

            for (var i = 0; i < RowLength; i++)
            {
                var value = EditingMemory[blockAddr + i];
                var isCursorByte = cursorLocation == windowStart + i;
                var colour = !(isCursorByte & cursorBlink & (this.ActiveControl == null));

                //Printable bytes show themselves, everything else a full stop. The raw value
                //is shown deliberately - no display-code inverse, which would corrupt genuine
                //ASCII bytes in the 0x60..0x7E range (and is wrong over video RAM anyway,
                //which holds display codes; see MemUtils.IsPrintable).
                var shown = MemUtils.IsPrintable(value) ? value : (byte)'.';
                _screen.WriteCell(line, CharColumn + i, CharacterScreen.Encode(shown, colour));

                if (_printableFlags[windowStart + i])
                    _screen.Mark(line, CharColumn + i, 1, _annotator.StringResults);

                //A search hit marks the two digits of the word that hold the byte, not the
                //hex column cells of the old layout, which no longer exist here. Without this
                //the Search button would silently stop highlighting anything.
                if (SearchResults.Contains(blockAddr + i))
                {
                    _screen.Mark(line, HexColumn + (i / 2) * 5 + (i % 2) * 2, 2);
                    _screen.MarkCell(line, CharColumn + i);
                }
            }

            if (cursorNibbleLocation > 0)
            {
                //Show the pending high nibble where the byte it will land is, inside its word.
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

        //One decision about where the window goes, at most four times a second. The listing itself
        //is redrawn ten times a second by the refresh timer; this is the only thing that moves it.
        //
        //The rate and the distance are deliberately separate, and that separation is the whole of
        //the fix. A Z80 at full speed leaves sixteen rows in well under a millisecond, so a window
        //that chased it every tick would move up to a hundred times a second by amounts too small
        //to read - a blur, and a blur that is always behind. So the window either holds still, or
        //makes a move big enough to follow.
        private void FollowMachine()
        {
            if (!_following || _cpu == null)
                return;

            var pc = _cpu.Registers.PC;

            //The row is found from the machine rather than taken from the last refresh. They are
            //usually the same answer, but the refresh and this tick are separate timers and the
            //machine can have moved between them; a decision made from a row that is one refresh
            //old is a decision about a window that is no longer on screen.
            var row = FindPcRow((int)pc);

            //Nothing to follow onto until there are rows on screen.
            if (row < 0)
            {
                //The machine has left the listing altogether. Scrolling towards it would be a blur
                //that arrives late, so put the window on top of it instead: one move, and the PC is
                //on the first row with a screen of code below it.
                //
                //The listing's end is widened rather than the jump refused, for the reason a click
                //on a label widens it: the machine runs wherever it likes, and a call out of the
                //listed range into a library or the ROM is normal. A range the machine has walked
                //out of is not an error, and reporting it four times a second would be.
                if (pc > _codeEnd)
                    _codeEnd = pc;

                MoveListingTo(pc);
                return;
            }

            var margin = _screen.Rows / 4;

            //Deep enough into the listing that the row is easy to keep track of. Leave it alone and
            //let the highlight walk down it, which is what makes a running program readable at all.
            if (row >= margin && row < _screen.Rows - margin)
                return;

            //The machine is near the bottom. Pull it back to the middle before it runs off the end,
            //so the next screenful is already on screen when it gets there.
            //
            //The rows already drawn are indexed rather than memory walked backwards over: a
            //disassembly only goes forward, so there is no way to ask what instruction is eight
            //before this one. Clamped at the first row, which is also what makes the top of a
            //listing hold still rather than being a special case - there is nowhere to scroll back
            //to, and the answer there is the same answer as the middle band.
            if (row >= _screen.Rows - margin)
            {
                var centre = row - _screen.Rows / 2;
                if (centre < 0) centre = 0;
                MoveListingTo(_rowAddresses[centre]);
            }
        }

        //Move the listing, and say so in the address box. Following writes it the way the main
        //window's fields do rather than unconditionally, so it cannot eat a half-typed address.
        private void MoveListingTo(int address)
        {
            if (address == startAddr)
                return;

            startAddr = address;

            if (txtStartAddress.Focused)
                return;

            txtStartAddress.Text = string.Format("0X{0:X4}", startAddr);
        }

        //Following on or off. The box and the flag are kept in step by hand, because the user's
        //scrolling turns following off and has to show that on the box without the box turning
        //following back on again.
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

            //Answer straight away rather than making the user wait out the interval, then let the
            //timer keep the window with the machine from here on.
            FollowTimer.Start();
            FollowMachine();
        }

        //Called from every seam where the user moves the listing themselves. The box un-ticks, and
        //that un-ticking is the whole of the feedback: nothing resumes following except the box.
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

        //The decoded layout on or off, from either the box or Ctrl+D. The box and the flag are
        //kept in step by hand, guarded by the early-out, so neither path can bounce the other.
        private void SetDecodedMode(bool decoded)
        {
            if (_decodedMode == decoded)
                return;

            _decodedMode = decoded;
            if (chkDecoded != null && chkDecoded.Checked != decoded)
                chkDecoded.Checked = decoded;

            EmulatorSettings.MemoryViewDecodedMode = decoded;

            //The box keeps focus after a click, and the form's key handling returns early while
            //a control has focus. Hand the keys back so the arrows and the nibble editing keep
            //working straight after ticking.
            this.ActiveControl = null;
        }

        private void chkDecoded_CheckedChanged(object sender, EventArgs e)
        {
            SetDecodedMode(chkDecoded.Checked);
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

            //A key that moved the listing is the user's move, so following stops. Stated before the
            //window moves, so a following tick cannot slip in between the two.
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

            //The decoded mode toggle. 'd' is not a hex digit, so intercepting it here
            //cannot steal an edit keystroke from the byte editor below.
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
            //A curving CRT profile insets the picture inside the rectangle it is scaled into,
            //so the profile goes along for the ride and the mapping shrinks with it; bypassed
            //filters draw full-bleed, so bypass asks for Off.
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
            //Walking into a reference is a deliberate look elsewhere, and following undoing it
            //straight away would make the call tree impossible to walk.
            StopFollowing();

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