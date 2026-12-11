using System;
using System.Drawing;
using System.Windows.Forms;
using VzEmulator.Peripherals;

namespace VzEmulator.Debugger
{
    //The disk itself, drawn the way a sector map shows it: one revolution of a track split
    //into its sixteen sectors, the head arm pointing at where on the track the drive is,
    //and each wedge coloured by what the scanner found in that sector. The wheel turns at
    //the display rate; the arm's angle comes from the byte position the drive is really at.
    public class SectorWheel : Control
    {
        public static readonly Color BlankColour = Color.FromArgb(240, 240, 240);
        public static readonly Color FormattedColour = Color.FromArgb(173, 208, 240);
        public static readonly Color WrittenColour = Color.FromArgb(120, 190, 120);
        public static readonly Color DamagedColour = Color.FromArgb(224, 100, 100);

        private const int DegreesPerSlot = 360 / DiskSectorScanner.SectorsPerTrack;
        private const double GapDegrees = 1.5;      // the visual gap between wedges

        private DiskSectorScanner scanner;
        private int currentTrack;
        private int headBytePosition;
        private double rotationDegrees;

        public SectorWheel()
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

        public int HeadBytePosition
        {
            get { return headBytePosition; }
            set { if (headBytePosition != value) { headBytePosition = value; Invalidate(); } }
        }

        public double RotationDegrees
        {
            get { return rotationDegrees; }
            set { rotationDegrees = value; Invalidate(); }
        }

        //The slot the head is over right now, so it can be picked out of the wheel.
        public int HeadSlot
        {
            get { return headBytePosition / DiskSectorScanner.SectorSlotLength; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            float size = Math.Min(Width, Height);
            float outerRadius = size / 2f - 14;
            float innerRadius = outerRadius * 0.30f;
            var centre = new PointF(Width / 2f, Height / 2f);

            //The wedge geometry is passed as plain floats: the framework assemblies in use
            //have the coordinate overloads of FillPie and DrawPie but not their
            //RectangleF ones.
            float wedgeX = centre.X - outerRadius;
            float wedgeY = centre.Y - outerRadius;
            float wedgeSize = outerRadius * 2;
            for (int slot = 0; slot < DiskSectorScanner.SectorsPerTrack; slot++)
            {
                var state = scanner == null ? SectorFillState.Blank : scanner.StateOf(currentTrack, slot);
                float start = (float)(rotationDegrees + slot * DegreesPerSlot + GapDegrees / 2 - 90);
                float sweep = DegreesPerSlot - (float)GapDegrees;
                using (var brush = new SolidBrush(ColourOf(state)))
                    g.FillPie(brush, wedgeX, wedgeY, wedgeSize, wedgeSize, start, sweep);
                using (var pen = new Pen(Color.FromArgb(70, 70, 70)))
                    g.DrawPie(pen, wedgeX, wedgeY, wedgeSize, wedgeSize, start, sweep);

                //The sector number sits at the middle of its wedge, upright whichever way
                //the wheel is turned.
                float midAngle = (float)(rotationDegrees + (slot + 0.5) * DegreesPerSlot - 90) * (float)Math.PI / 180f;
                float labelRadius = (innerRadius + outerRadius) / 2f;
                float labelX = centre.X + labelRadius * (float)Math.Cos(midAngle);
                float labelY = centre.Y + labelRadius * (float)Math.Sin(midAngle);
                string label = Disk.SectorOfSlot(slot).ToString();
                using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(label, Font, Brushes.Black, labelX, labelY, format);

                if (slot == HeadSlot)
                {
                    using (var pen = new Pen(Color.FromArgb(30, 30, 120), 2.5f))
                        g.DrawPie(pen, wedgeX, wedgeY, wedgeSize, wedgeSize, start, sweep);
                }
            }

            //The hub, with the track number in it.
            using (var brush = new SolidBrush(Color.FromArgb(60, 60, 60)))
                g.FillEllipse(brush, centre.X - innerRadius, centre.Y - innerRadius, innerRadius * 2, innerRadius * 2);
            using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString("T" + currentTrack, Font, Brushes.White, centre, format);

            //The head arm, pointing at the byte the drive is reading or writing.
            double armAngle = (rotationDegrees + headBytePosition * 360.0 / DiskSectorScanner.TrackLength - 90)
                * Math.PI / 180.0;
            float armX = (float)(centre.X + (outerRadius + 8) * Math.Cos(armAngle));
            float armY = (float)(centre.Y + (outerRadius + 8) * Math.Sin(armAngle));
            using (var pen = new Pen(Color.FromArgb(40, 40, 40), 3))
                g.DrawLine(pen, centre.X, centre.Y, armX, armY);
            using (var brush = new SolidBrush(Color.FromArgb(200, 40, 40)))
                g.FillRectangle(brush, armX - 4, armY - 4, 8, 8);
        }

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
    }

    //The forty tracks of the disk as a strip: how far each has been written to, and where
    //the head is. Drawn under the wheel so the track count reads at a glance.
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

            int tracks = DiskSectorScanner.TrackCount;
            float cellWidth = Width / (float)tracks;
            float stripTop = 4;
            for (int track = 0; track < tracks; track++)
            {
                var cell = new RectangleF(track * cellWidth, stripTop, cellWidth - 1, TrackCellHeight);
                bool hasRecords = scanner != null && scanner.TrackHasRecords(track);
                bool hasData = scanner != null && scanner.TrackHasData(track);
                using (var brush = new SolidBrush(hasData ? SectorWheel.WrittenColour
                    : hasRecords ? SectorWheel.FormattedColour : SectorWheel.BlankColour))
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