using System.Collections.Generic;


namespace VzEmulator.Screen
{
    //A character buffer with a geometry, rather than a flat array the caller has to know the shape
    //of. The emulator's screen is one of these, as is the debugger's byte view; the code view is
    //one too, only wider, because a whole disassembly line does not fit in the machine's 32 columns.
    //
    //What used to be spelled out at every use site - a row length, a line count, and the arithmetic
    //that turns a row and column into an offset - lives here, so a caller can ask for column 6 of
    //row 3 without knowing how many columns there are.
    //
    //Nothing here knows about pixels. The painter is handed Cells() and renders whatever geometry
    //the screen was built with, which is why a wider one costs no new rendering code.
    public class CharacterScreen
    {
        private byte[] _cells;
        private HashSet<int> _marks = new HashSet<int>();
        private int _columns;
        private int _rows;

        public CharacterScreen(int columns, int rows)
        {
            _columns = columns;
            _rows = rows;
            //Sized from the geometry rather than assumed to be big enough, so a wider screen is
            //only wider.
            _cells = new byte[columns * rows];
        }

        public int Columns { get { return _columns; } }
        public int Rows { get { return _rows; } }

        //The buffer the painter reads, handed out as it is rather than copied: it is repainted on
        //every frame and a copy per frame is the expensive half.
        public byte[] Cells { get { return _cells; } }

        public int OffsetAt(int row, int column)
        {
            return row * _columns + column;
        }

        //Blank the whole screen, in the font's own colour terms rather than in byte terms.
        public void Clear(bool colour)
        {
            var blank = Encode(' ', colour);
            for (var i = 0; i < _cells.Length; i++)
                _cells[i] = blank;
        }

        //Write a string at a cell. Text longer than what is left on the row is clipped rather than
        //allowed to run into the next row, so one long line cannot silently eat the ones below it.
        public void WriteString(int row, int column, string text, bool colour)
        {
            if (text == null)
                return;
            if (row < 0 || row >= _rows)
                return;
            if (column < 0)
                return;

            var offset = row * _columns + column;
            for (var i = 0; i < text.Length; i++)
            {
                if (column + i >= _columns)
                    return;
                _cells[offset + i] = Encode(text[i], colour);
            }
        }

        //Write a string at a cell and mark the cells it covers, which is how a row gets highlighted
        //without the caller having to work out where the row ends.
        public void WriteString(int row, int column, string text, bool colour, bool mark)
        {
            WriteString(row, column, text, colour);
            if (mark)
                Mark(row, column, text.Length);
        }

        //Write one cell from a value the caller already holds, with no character conversion. Used
        //where the value on screen is a screen code rather than something that started as a char.
        public void WriteCell(int row, int column, byte value)
        {
            if (row < 0 || row >= _rows)
                return;
            if (column < 0 || column >= _columns)
                return;

            _cells[row * _columns + column] = value;
        }

        //The set the annotator highlights, in buffer offsets, so it works at any width without a
        //new annotator for each.
        public HashSet<int> Marks { get { return _marks; } }

        public void Mark(int row, int column, int length)
        {
            Mark(row, column, length, _marks);
        }

        //The same cells, marked into a set the caller owns. The code view marks two things that
        //have to look different on screen - what a search found, and the row the machine is
        //executing - and only the caller knows which is which, so the set comes with it rather
        //than being another property of the screen.
        public void Mark(int row, int column, int length, HashSet<int> marks)
        {
            if (row < 0 || row >= _rows)
                return;

            for (var i = 0; i < length; i++)
            {
                var at = column + i;
                if (at < 0 || at >= _columns)
                    continue;
                marks.Add(row * _columns + at);
            }
        }

        public void MarkCell(int row, int column)
        {
            Mark(row, column, 1);
        }

        public void ClearMarks()
        {
            _marks.Clear();
        }

        //The font is addressed by a screen code, not by a byte. The printable half of ASCII is the
        //upper row of each glyph and the colour rows are the ones below it, so which side of 0x40 a
        //character lands on is what "colour" selects.
        public static byte Encode(int value, bool colour)
        {
            if (colour)
            {
                if (value < 0x40) value += 0x40;
            }
            else
            {
                if (value > 0x40) value -= 0x40;
            }
            return (byte)value;
        }
    }
}