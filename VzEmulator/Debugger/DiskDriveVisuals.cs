using System;
using System.Drawing;
using System.Windows.Forms;
using VzEmulator.Peripherals;

namespace VzEmulator.Debugger
{
    //The colours the disk views share, one per fill state, so the ring map and the track
    //strip paint the same picture of the same sector.
    public static class DiskVisuals
    {
        public static readonly Color BlankColour = Color.FromArgb(240, 240, 240);
        public static readonly Color FormattedColour = Color.FromArgb(173, 208, 240);
        public static readonly Color WrittenColour = Color.FromArgb(120, 190, 120);
        public static readonly Color DamagedColour = Color.FromArgb(224, 100, 100);

        //The colour of a sector's fill state.
        public static Color ColourOf(SectorFillState state)
        {
            switch (state)
            {
                case SectorFillState.Formatted: return FormattedColour;
                case SectorFillState.Written: return WrittenColour;
                case SectorFillState.Damaged: return DamagedColour;
                default: return BlankColour;
            }
        }

        //The data-density colouring of the ring map: one byte's value becomes a colour on
        //a cool-to-warm ramp, from deep navy through violet to amber, so a sector reads as
        //a heat map of what its data area holds rather than a single flat colour. Zero
        //bytes are left out - the state's own colour shows through for them.
        public static Color DataValueColour(int value)
        {
            if (value <= 0)
                return BlankColour;
            //Two linear runs: navy to violet over 1..128, violet to amber over 128..255.
            int r, g, b;
            if (value <= 128)
            {
                int u = value - 1;                       // 0..127
                r = 40 + (150 - 40) * u / 127;
                g = 60;
                b = 120 + (140 - 120) * u / 127;
            }
            else
            {
                int u = value - 128;                     // 0..127
                r = 150 + (230 - 150) * u / 127;
                g = 60 + (170 - 60) * u / 127;
                b = 140 + (60 - 140) * u / 127;
            }
            return Color.FromArgb(r, g, b);
        }

        //The colour of the n-th file the directory claims: hues spread around the wheel by
        //the golden angle, so file colours stay apart however many there are.
        public static Color FileHueColour(int index)
        {
            return HsvToRgb((index * 137.508f) % 360f, 0.55f, 0.80f);
        }

        //The stops of the cumulative-heat ramp, cold to hot: deep navy through blue and
        //red to amber, white at the hottest. A sector's place on the ramp says how much
        //the drive has worn it.
        private static readonly Color[] HeatStops =
        {
            Color.FromArgb(18, 22, 64),     // cold - untouched
            Color.FromArgb(40, 80, 180),    // cool
            Color.FromArgb(200, 50, 50),    // warm
            Color.FromArgb(255, 170, 0),    // hot
            Color.FromArgb(255, 245, 215),  // hottest
        };

        //The cumulative-heat colouring: t is 0..1 of the drive's whole activity so far,
        //interpolated linearly between the stops.
        public static Color HeatColour(double t)
        {
            if (t <= 0)
                return HeatStops[0];
            if (t >= 1)
                return HeatStops[HeatStops.Length - 1];
            var scaled = t * (HeatStops.Length - 1);
            int at = (int)scaled;
            float f = (float)(scaled - at);
            Color a = HeatStops[at];
            Color b = HeatStops[at + 1];
            int r = (int)(a.R + (b.R - a.R) * f);
            int g = (int)(a.G + (b.G - a.G) * f);
            int blue = (int)(a.B + (b.B - a.B) * f);
            return Color.FromArgb(r, g, blue);
        }

        //Hue, saturation and value (0..360, 0..1, 0..1) as a colour, the conversion written
        //out rather than leaning on a library helper.
        private static Color HsvToRgb(float hue, float saturation, float value)
        {
            float sectorF = hue / 60f;
            int sector = (int)sectorF;
            float f = sectorF - sector;
            float p = value * (1 - saturation);
            float q = value * (1 - saturation * f);
            float t = value * (1 - saturation * (1 - f));
            float r, g, b;
            switch (sector % 6)
            {
                case 0: r = value; g = t; b = p; break;
                case 1: r = q; g = value; b = p; break;
                case 2: r = p; g = value; b = t; break;
                case 3: r = p; g = q; b = value; break;
                case 4: r = t; g = p; b = value; break;
                default: r = value; g = p; b = q; break;
            }
            return Color.FromArgb((int)(r * 255), (int)(g * 255), (int)(b * 255));
        }
    }

    //The disk's tracks as a strip: how far each has been written to, and where the head
    //is. Drawn beside the ring map so the track count reads at a glance.
    public class TrackStrip : Control
    {
        private const int TrackCellHeight = 22;

        private DiskSectorScanner scanner;
        private int currentTrack;

        public TrackStrip()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = SystemColors.Control;
        }

        public DiskSectorScanner Scanner
        {
            get { return scanner; }
            set { scanner = value; Invalidate(); }
        }

        public int CurrentTrack
        {
            get { return currentTrack; }
            set { if (currentTrack != value) { currentTrack = value; Invalidate(); } }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            int tracks = scanner != null ? scanner.TrackCount : 40;
            float cellWidth = Width / (float)tracks;
            float stripTop = 4;
            for (int track = 0; track < tracks; track++)
            {
                var cell = new RectangleF(track * cellWidth, stripTop, cellWidth - 1, TrackCellHeight);
                bool hasRecords = scanner != null && scanner.TrackHasRecords(track);
                bool hasData = scanner != null && scanner.TrackHasData(track);
                using (var brush = new SolidBrush(hasData ? DiskVisuals.WrittenColour
                    : hasRecords ? DiskVisuals.FormattedColour : DiskVisuals.BlankColour))
                    g.FillRectangle(brush, cell);
                using (var pen = new Pen(Color.FromArgb(120, 120, 120)))
                    g.DrawRectangle(pen, cell.X, cell.Y, cell.Width, cell.Height);

                if (track == currentTrack)
                {
                    using (var pen = new Pen(Color.FromArgb(200, 40, 40), 2))
                        g.DrawRectangle(pen, cell.X - 1, stripTop - 1, cell.Width + 1, TrackCellHeight + 1);
                }

                if (track % 10 == 0 || track == tracks - 1)
                {
                    using (var format = new StringFormat { Alignment = StringAlignment.Center })
                        g.DrawString(track.ToString(), Font, Brushes.Black, cell.X + cell.Width / 2, stripTop + TrackCellHeight + 1, format);
                }
            }
        }
    }
}