using System;
using System.Collections.Generic;

namespace VzEmulator.Debug
{
    //One row of the program text: its place in the text, and the BASIC line number it
    //carries (0 when the row has no leading number). The row is the unit the gutter draws
    //and the unit a breakpoint click maps back to a number.
    public sealed class BasicListingRow
    {
        public int RowIndex;    //ordinal of the row in the text, 0-based
        public int LineNumber;  //0 when the row carries no leading number
        public int StartChar;   //index of the row's first character in the text
        public int Length;      //the row's length without its terminator
    }

    //The text <-> line-number mapping for the merged BASIC window. The text box *is* the
    //listing, so all the debugger used to work out in RebuildListing - which rows exist,
    //which row holds a given line number - becomes a table rebuilt from the text on change.
    //
    //Deliberately no WinForms in here: it is the piece worth testing, and it is the piece
    //the gutter and the "current line is not in the text" logic both key off.
    //
    //Line-ending handling is the text box's own: WinForms TextBox.Lines splits on \r, \n
    //and \r\n, and so does this table, so row index and line index agree.
    public sealed class BasicListingModel
    {
        //The machine's own ceiling on a BASIC line number. The tokenizer refuses anything
        //above this ("line number above 63999 - skipped"), and so must the gutter, or it
        //would number a line the tokenizer would reject. VzBasicTokenizer reads this
        //constant rather than its own literal so the two cannot drift.
        public const int MaxLineNumber = 63999;

        private readonly List<BasicListingRow> _rows = new List<BasicListingRow>();
        private readonly Dictionary<int, int> _rowByLine = new Dictionary<int, int>();

        private string _text = "";

        //The text the table describes. Set only through Rebuild.
        public string Text
        {
            get { return _text; }
        }

        public int LineCount
        {
            get { return _rows.Count; }
        }

        //Bumped on every Rebuild, so a repaint that is driven by "the model changed" has
        //something to compare against.
        public int Version { get; private set; }

        public BasicListingRow RowAt(int rowIndex)
        {
            if (rowIndex < 0 || rowIndex >= _rows.Count)
                return null;
            return _rows[rowIndex];
        }

        //The first row carrying this line number, or -1 when no row does. Duplicates are
        //possible in free text (and the tokenizer's own listing keeps only the first), so
        //this is the first, not "the" one.
        public int RowIndexOfLine(int lineNumber)
        {
            int row;
            return _rowByLine.TryGetValue(lineNumber, out row) ? row : -1;
        }

        //The char index a row starts at - what EM_SETSEL and GetFirstCharIndexFromLine
        //want. -1 when the row does not exist.
        public int CharIndexOfRow(int rowIndex)
        {
            var row = RowAt(rowIndex);
            return row == null ? -1 : row.StartChar;
        }

        //Whether any row in the text carries this line number.
        public bool ContainsLine(int lineNumber)
        {
            return RowIndexOfLine(lineNumber) >= 0;
        }

        //Recompute the table from the text. Cheap enough to do on every TextChanged: one
        //pass over the rows, sub-millisecond for ten thousand lines.
        public void Rebuild(string text)
        {
            _text = text ?? "";
            _rows.Clear();
            _rowByLine.Clear();

            var at = 0;
            while (at < _text.Length)
            {
                var end = at;
                while (end < _text.Length && _text[end] != '\r' && _text[end] != '\n')
                    end++;

                if (end == _text.Length)
                    break; //the text ended without a break; there is no last empty row

                AddRow(at, end);
                at = end + 1;
                //A \r\n pair is one break, not two.
                if (at < _text.Length && _text[end] == '\r' && _text[at] == '\n')
                    at++;
            }

            if (at < _text.Length)
                AddRow(at, _text.Length); //the final row, with no terminator after it

            Version++;
        }

        //Record the row spanning [start, end). Duplicates keep the first row, matching the
        //de-dupe rule the old listing drew with.
        private void AddRow(int start, int end)
        {
            var body = _text.Substring(start, end - start);
            int number;
            var row = new BasicListingRow
            {
                RowIndex = _rows.Count,
                LineNumber = TryParseLeadingNumber(body, out number) ? number : 0,
                StartChar = start,
                Length = body.Length
            };
            _rows.Add(row);
            if (row.LineNumber != 0 && !_rowByLine.ContainsKey(row.LineNumber))
                _rowByLine.Add(row.LineNumber, row.RowIndex);
        }

        //Whether a text line's leading run of digits is a BASIC line number - i.e. whether
        //this row will become that line when the window tokenises.
        //
        //The rule is the load path's, not the tokenizer's alone. VzBasicTokenizer advances
        //past leading *spaces* only (VzBasicTokenizer.cs:164), but TryTokenise trims with
        //TrimStart() before it gets there, so a tab-led line loads. A gutter that refused it
        //would be calling a working line unnumbered, which is the same lie in the other
        //direction. Hence leading whitespace of any kind.
        //
        //Everything else is the tokenizer's rule exactly:
        //  - the number is the contiguous digit run from there;
        //  - no digits at all is not a number (the tokenizer errors "no line number - skipped");
        //  - above MaxLineNumber is not a number (the tokenizer errors "above 63999").
        public static bool TryParseLeadingNumber(string textLine, out int number)
        {
            number = 0;
            if (string.IsNullOrEmpty(textLine))
                return false;

            var at = 0;
            while (at < textLine.Length && char.IsWhiteSpace(textLine[at]))
                at++;

            var numberStart = at;
            while (at < textLine.Length && textLine[at] >= '0' && textLine[at] <= '9')
                at++;
            if (at == numberStart)
                return false;

            unchecked
            {
                for (var i = numberStart; i < at; i++)
                    number = number * 10 + (textLine[i] - '0');
            }
            if (number > MaxLineNumber)
                return false;

            return true;
        }
    }
}