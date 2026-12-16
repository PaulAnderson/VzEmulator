using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace VzEmulator.Debugger
{
    //The body the viewer cards share: a read-only RichTextBox that renders a
    //list of CardLines - each line's own colour laid over its text, with the
    //marked runs set over that - and owns the mono face and its slanted twin
    //they are drawn in. The sector card and the program listing both draw
    //through this, so the rendering rules live in one place: the chain link
    //bytes washed in the highlight wherever a dump holds them, a Basic line's
    //next-line address in italics, and the formatting reset after every line so
    //a mark's caret formatting never bleeds into the lines below.
    internal class CardTextView : RichTextBox
    {
        //The chain link bytes' marking: the two bytes that say where the file
        //continues, washed in pale amber so the eye finds them without reading
        //the dump.
        private static readonly Color LinkHighlightColour = Color.FromArgb(255, 255, 235, 150);

        private readonly Font monoFont;
        //The same face slanted: a RichTextBox has no per-range italic property,
        //so a run set in italics is one with its font swapped, and the run after
        //it is swapped back.
        private readonly Font italicMonoFont;

        public CardTextView(float fontSize)
        {
            monoFont = new Font("Consolas", fontSize);
            italicMonoFont = new Font(monoFont, FontStyle.Italic);
            ReadOnly = true;
            BorderStyle = BorderStyle.None;
            Font = monoFont;
            WordWrap = false;
            BackColor = Color.White;
        }

        //The face the lines are measured and rendered in, for a window sizing
        //itself to its content.
        public Font MonoFont
        {
            get { return monoFont; }
        }

        //The lines into the body, one paragraph each, with each line's own
        //colour laid over its text and the marked runs - the link bytes washed
        //in the highlight, a Basic line's next-line address in italics - set
        //over that. The caret is put back at the end before every append, so a
        //mark's collapsed selection can never strand the next line's insertion
        //point mid-text.
        public void SetLines(List<CardLine> lines)
        {
            Clear();
            foreach (var line in lines)
            {
                if (TextLength > 0)
                {
                    Select(TextLength, 0);
                    AppendText("\r\n");
                }
                int start = TextLength;
                Select(TextLength, 0);
                AppendText(line.Text);
                if (line.Colour != Color.Empty && line.Text.Length > 0)
                {
                    Select(start, line.Text.Length);
                    SelectionColor = line.Colour;
                }
                if (line.HighlightLength > 0)
                {
                    Select(start + line.HighlightStart, line.HighlightLength);
                    SelectionColor = LinkHighlightColour;
                }
                if (line.ItalicLength > 0)
                {
                    Select(start + line.ItalicStart, line.ItalicLength);
                    SelectionFont = italicMonoFont;
                }
                //Plain again for the next line: the caret's formatting carries
                //forward into what is appended after it, so a coloured note or
                //an italic run must not be left standing there to bleed into
                //the lines below.
                Select(TextLength, 0);
                SelectionColor = ForeColor;
                SelectionFont = monoFont;
            }
            Select(0, 0);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                monoFont.Dispose();
                italicMonoFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}