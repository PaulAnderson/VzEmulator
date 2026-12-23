using System;
using System.Drawing;
using System.Windows.Forms;

namespace VzEmulator.Debug
{
    //A multiline TextBox that reports where its view actually is, so the gutter beside it can
    //keep up. A Win32 EDIT control paints its own rows and offers no per-line notification;
    //these are the messages every form of scrolling happens to pass through.
    //
    //ViewChanged is raised *after* base.WndProc has run, so the view has already moved when
    //the gutter hears about it. Coverage is best-effort by nature: the window's 100 ms timer
    //also invalidates the gutter, so a message this filter misses corrects itself within a
    //tenth of a second rather than leaving the numbers stranded.
    //
    //Nothing here is P/Invoked. The control answers "what is at this pixel" in managed code,
    //and that turned out to be the only question that mattered - see GetViewAnchor.
    internal sealed class BasicSourceTextBox : TextBox
    {
        private const int WM_VSCROLL = 0x00E5;
        private const int WM_HSCROLL = 0x00EB;
        private const int WM_MOUSEWHEEL = 0x020A;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_PASTE = 0x0302;
        private const int WM_SIZE = 0x0005;

        //Raised after the control has moved its view.
        public event EventHandler ViewChanged;

        //The pixel height of one row. The control lays its rows out at the font's GDI height,
        //and measuring it here rather than hard-coding a number means a font change or a DPI
        //change is picked up rather than argued with. The visible symptom of being wrong is
        //gutter numbers drifting as you scroll.
        public int LinePitch
        {
            get { return (int)Font.GetHeight(); }
        }

        //The rows the control holds. TextBox.Lines splits on \r, \n and \r\n, the same as
        //BasicListingModel, so a row index here is a row index there.
        public int RowCount
        {
            get { return Lines.Length; }
        }

        //Where the visible view starts: the row at the top edge, and the y of that row's top.
        //The offset is zero or negative - it is how much of the row has already scrolled past.
        //
        //Both values have to come from the control rather than be worked out, and the obvious
        //way of getting them is wrong twice over:
        //
        //  - EM_GETFIRSTVISIBLELINE is one SendMessage and looks like exactly this. It is not.
        //    It returns the first line whose *top* has passed the top edge, so on a
        //    partially-scrolled view it names the row *below* the one straddling the edge.
        //    Measured at 96 dpi on a scrolled document it returned row 114 where row 113 was
        //    the one at y=0. Anchoring the gutter to it therefore puts every number up to a
        //    whole row's height above its text and drops the straddling row's number entirely.
        //  - A pitch taken from the font is right about the *spacing* - 15px for Consolas
        //    10.125, which is what the control was measured using - but says nothing about
        //    where the first row starts, which is the part that moves as the view scrolls.
        //
        //GetCharIndexFromPosition is the control's own answer to "what is at this pixel", and
        //it is the same call the caret is drawn with, so it cannot disagree with the text.
        public void GetViewAnchor(out int row, out int offset)
        {
            row = 0;
            offset = 0;
            if (!IsHandleCreated)
                return;

            var index = GetCharIndexFromPosition(Point.Empty);
            if (index < 0)
                return;
            row = GetLineFromCharIndex(index);

            //Nothing reports a row's y directly, but the row *below* this one can be walked
            //to: go down a few pixels until the line changes, and that pixel is where it
            //starts. One pitch less is where this row started, which is off-screen by
            //definition. The walk is at most one pitch long, so this stays cheap enough to
            //run from a 100 ms timer.
            var pitch = LinePitch;
            if (pitch <= 1)
                return;

            for (var y = 1; y <= pitch; y++)
            {
                var next = GetCharIndexFromPosition(new Point(0, y));
                if (next < 0 || GetLineFromCharIndex(next) != row)
                {
                    offset = y - pitch;
                    return;
                }
            }

            //No boundary inside a pitch, so the view is not scrolled and this is the first row.
        }

        protected override void WndProc(ref Message m)
        {
            var msg = m.Msg;
            base.WndProc(ref m);

            if (!ViewsCanMove(msg))
                return;

            var handler = ViewChanged;
            if (handler != null)
                handler(this, EventArgs.Empty);
        }

        //Which messages can leave the view somewhere new. The scrollbar sends WM_VSCROLL and
        //WM_HSCROLL; the wheel and the cursor, Home/End and Page keys arrive as key messages;
        //a paste that scrolls into the pasted text arrives as WM_PASTE; resizing changes how
        //many rows fit at all.
        private static bool ViewsCanMove(int msg)
        {
            switch (msg)
            {
                case WM_VSCROLL:
                case WM_HSCROLL:
                case WM_MOUSEWHEEL:
                case WM_KEYDOWN:
                case WM_SYSKEYDOWN:
                case WM_PASTE:
                case WM_SIZE:
                    return true;
                default:
                    return false;
            }
        }
    }
}