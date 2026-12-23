using System;
using System.Drawing;
using System.Windows.Forms;

namespace VzEmulator.Debug
{
    //The strip to the left of the BASIC source text box: a breakpoint dot, the line number
    //each row carries, and a marker on the row the machine is on. Clicking a row toggles
    //that row's line number.
    //
    //It holds no state of its own - the form hands it the model, where the view starts and
    //the current line before each paint, so there is exactly one place that knows how the
    //gutter and the text box are lined up.
    //
    //Row-to-pixel arithmetic assumes the text box does not wrap (the merged window sets
    //WordWrap = false for that reason) and that one row is one font height tall, which is
    //true of a plain EDIT control. Where the first row starts is *not* assumed: it moves as
    //the view scrolls and only the control itself can say where it is. See
    //BasicSourceTextBox.GetViewAnchor for why the obvious message does not answer it.
    internal sealed class BasicLineGutter : Panel
    {
        //20px for the marker-and-dot strip, then a right-aligned number column. The old list
        //box's GutterWidth + NumberColumnWidth is too narrow once the current-line marker
        //joins the dot strip.
        public const int PreferredWidth = 72;

        private const int MarkerStripWidth = 20;
        private const int NumberColumnWidth = 52;

        private const int DotDiameter = 9;

        private const char CurrentLineMarker = '►';

        //The old debugger's colours, so the visual language is preserved.
        private static readonly Color CurrentLineBack = Color.FromArgb(255, 251, 204);
        private static readonly Color BreakpointDot = Color.FromArgb(208, 32, 32);

        private readonly ToolTip _tip = new ToolTip();

        //The rows to number and mark. Set by the form; null means nothing to draw.
        public BasicListingModel Model;

        //Set by the form before every paint and before every click mapping.
        public int FirstVisibleLine;

        //The y of FirstVisibleLine's top. Zero when the view is snapped to a row boundary,
        //negative by up to a pitch when it has scrolled between two: the part of that row
        //which has already run off the top edge.
        public int FirstVisibleLineOffset;

        //Deliberately zero, not 1. The form supplies this from the text box before every paint,
        //and a one-pixel pitch is never what anyone wants: it stacks every number on top of the
        //one above it and reads as a smear rather than a list. Zero means "not told yet", and
        //both entry points below decline to draw or map in that state, so a missed hand-off is
        //an empty gutter - obviously wrong - instead of a plausible-looking blob.
        public int LinePitch;

        //The line number to mark, or 0 for none.
        public int CurrentLine;

        //Whether a line number carries an armed breakpoint. Null means "none do".
        public Func<int, bool> HasBreakpoint;

        //Raised with the clicked row, whether or not it carries a line number - the form
        //decides what an unnumbered row means.
        public event Action<int> RowClicked;

        public BasicLineGutter()
        {
            //Double-buffered so a repaint while the machine is running does not flicker.
            DoubleBuffered = true;
            BackColor = SystemColors.Control;
            Width = PreferredWidth;
            Padding = new Padding(0);
            Margin = new Padding(0);

            //Breakpoints are keyed by line *number*, not by row, so a number typed twice puts
            //a dot on both rows. Worth saying where the user will look for it.
            _tip.SetToolTip(this, "Breakpoints are per line number: a number typed twice " +
                "shows a dot on every row that carries it.");
        }

        //The row a y coordinate falls on, or -1 when it is off the top, past the last row, or
        //there is nothing to map onto.
        public int RowAtY(int y)
        {
            if (LinePitch <= 0 || Model == null)
                return -1;
            if (y < 0 || y >= ClientSize.Height)
                return -1;

            //Subtract the offset rather than add it. A negative offset means the first row has
            //already run partway off the top, so the pixel at the top edge sits |offset| into
            //it and the row below starts at -offset.
            var row = FirstVisibleLine + (y - FirstVisibleLineOffset) / LinePitch;
            return row >= 0 && row < Model.LineCount ? row : -1;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left)
                return;

            var row = RowAtY(e.Y);
            if (row < 0)
                return;

            var handler = RowClicked;
            if (handler != null)
                handler(row);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            var model = Model;
            var pitch = LinePitch;
            if (model == null || pitch <= 0)
                return;

            var g = e.Graphics;
            var offset = FirstVisibleLineOffset;

            //One row more than fits, so the half-filled row at the bottom edge is drawn too.
            //The offset shortens the run the first row occupies, so it counts against it.
            var last = FirstVisibleLine + (ClientSize.Height - offset) / pitch + 1;
            if (last > model.LineCount)
                last = model.LineCount;

            var font = Font;

            //Only the visible rows, and only their line numbers - asking for the whole text
            //here would be a whole detokenised listing's worth of work on every repaint.
            for (var row = FirstVisibleLine; row < last; row++)
            {
                var info = model.RowAt(row);
                if (info == null)
                    break;

                var top = offset + (row - FirstVisibleLine) * pitch;
                var cell = new Rectangle(0, top, ClientSize.Width, pitch);

                if (info.LineNumber != 0 && info.LineNumber == CurrentLine)
                {
                    using (var back = new SolidBrush(CurrentLineBack))
                        g.FillRectangle(back, cell);
                }

                if (info.LineNumber == 0)
                    continue;

                if (HasBreakpoint != null && HasBreakpoint(info.LineNumber))
                {
                    //The dot's old geometry: 9x9, centred in the row, near the left of the
                    //strip so the numbers keep the same column they always had.
                    using (var dot = new SolidBrush(BreakpointDot))
                        g.FillEllipse(dot, MarkerStripWidth - DotDiameter - 1,
                            top + (pitch - DotDiameter) / 2, DotDiameter, DotDiameter);
                }

                if (info.LineNumber == CurrentLine)
                    TextRenderer.DrawText(g, CurrentLineMarker.ToString(), font,
                        new Rectangle(1, top, MarkerStripWidth - 2, pitch),
                        SystemColors.ControlText, TextFormatFlags.HorizontalCenter |
                        TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);

                //Right-aligned, and with GDI rather than GDI+: the text box lays its rows out
                //with GDI metrics and the two can disagree by a pixel at some DPIs, which
                //would show up as the numbers sitting a hair off their rows.
                TextRenderer.DrawText(g, info.LineNumber.ToString(), font,
                    new Rectangle(MarkerStripWidth, top, NumberColumnWidth, pitch),
                    SystemColors.ControlText, TextFormatFlags.Right | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            }
        }
    }
}