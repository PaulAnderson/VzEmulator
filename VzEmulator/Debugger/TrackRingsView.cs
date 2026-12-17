using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using VzEmulator.Peripherals;

namespace VzEmulator.Debugger
{
    //What the rings colour each sector by: its fill state, the bytes it holds, or the file
    //that claims it.
    public enum RingColourMode
    {
        //One flat colour per fill state, the same picture the track strip tells.
        FillState,
        //A heat map of each sector's data bytes, from navy through violet to amber.
        DataDensity,
        //One colour per file from the directory, and a warning colour for data no file
        //claims.
        Files,
        //The file hues with the data heat map laid over the top, so both pictures read
        //at once.
        FilesAndData,
        //The drive's activity over the fill-state colours: a glow on a sector a fraction
        //of a second after the drive has read it in cyan or written to it in amber,
        //fading over a second and a half.
        ActivityGlow,
        //The drive's whole history over the fill-state colours: a heat ramp from cold
        //navy to hot white, one wedge per sector at how much the drive has worn it.
        CumulativeHeat,
    }

    //Whether a sector is drawn where the .dsk slot says it is, or where the capture's flux
    //actually placed it. A disk built by the emulator or converted from a flat file puts
    //every sector in the same slot on every track, so the two agree; a flux capture may
    //not.
    public enum RingAlignmentMode
    {
        //Every sector in its .dsk slot, sector 0 at twelve o'clock.
        Aligned,
        //A pseudo-alignment: the white gap the formatter left between its last and its
        //first sector is turned to twelve o'clock and the sectors that were found spread
        //evenly across the arc that remains, so the capture's proportions show but the
        //track reads as roughly aligned.
        PseudoAligned,
        //Each sector at the angle its IDAM was actually found at on the captured flux.
        OriginalPositions,
        //The interleave's own spiral: every track's slots are turned by the interleave's
        //step times the track number, so the sector a track holds at a given angle drifts
        //track by track - the drift a formatter's interleaving writes onto the disk. Every
        //.dsk media carry the same slots on every track, so this is the spiral the
        //interleave implies, not positions recovered from flux.
        PhysicalSkew,
    }

    //The whole disk as concentric rings, one per track, each ring divided into its sectors
    //like the wheel it grew from - every track visible at once, turning together beneath
    //the head, which stays fixed at the bottom of the platter the way the drive's own head
    //does. How many rings there are and how many wedges a ring has is the medium's
    //geometry, not a stock constant.
    //
    //The map of the platter is expensive to draw (every sector's data sampled, every flux
    //track's IDAM positions decoded) and changes only when the medium or a write does, so
    //it is rendered once into a bitmap and rebuilt when the scanner's version, the colour
    //mode, the alignment mode or the size changes. Each animation frame just rotates that
    //bitmap and draws over it the parts that do not turn with it - the head at six
    //o'clock, the highlighted current track - and the parts that do - the hub's index
    //hole.
    public class TrackRingsView : Control
    {
        //One slot of a track, in degrees - twenty-two and a half for the stock sixteen.
        private float SectorSpan { get { return 360f / (scanner != null ? scanner.SectorsPerTrack : 16); } }
        private const float GapDegrees = 1.2f;      // the dark line between wedges
        //The colour a head reading between two tracks is marked in: off the platter's
        //navy-violet-amber data ramp and apart from the red of an ordinary head dot.
        private static readonly Color BetweenTracksColour = Color.FromArgb(235, 130, 30);
        private const int EdgeMargin = 16;          // room for labels around the platter
        private const int TrackLabelEvery = 5;      // print a track number this often
        private const int DataLevelSteps = 16;      // quantisation of the data heat ramp

        private DiskSectorScanner scanner;
        private int currentTrack = -1;
        private double rotationDegrees;
        private bool spinning = true;
        private int headBytePosition;
        private bool headBetweenTracks;
        private double headTrackFraction;
        private RingColourMode colourMode = RingColourMode.DataDensity;
        private RingAlignmentMode alignmentMode = RingAlignmentMode.Aligned;
        private string highlightedFile;
        //The sector the pointer last settled on, -1 when it is over nothing.
        private int hoverTrack = -1;
        private int hoverSlot = -1;

        //The cached picture of the platter and what it was drawn from.
        private Bitmap mapBitmap;
        private int cachedScanVersion = int.MinValue;
        private Size cachedSize;
        private RingColourMode cachedColourMode;
        private RingAlignmentMode cachedAlignmentMode;
        private string cachedHighlightedFile;
        private readonly Dictionary<int, TrackLayout> trackLayouts = new Dictionary<int, TrackLayout>();
        private readonly Pen[] dataLevelPens = new Pen[DataLevelSteps];
        private Color[] dataLevelColours = new Color[DataLevelSteps];

        private readonly Font smallFont;

        public TrackRingsView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = SystemColors.Control;
            smallFont = new Font(Font.FontFamily, 6.5f);
            for (int i = 0; i < dataLevelPens.Length; i++)
                dataLevelPens[i] = new Pen(Color.Black, 1f);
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

        public double RotationDegrees
        {
            get { return rotationDegrees; }
            set { if (rotationDegrees != value) { rotationDegrees = value; Invalidate(); } }
        }

        //Whether the platter is shown turning. On by default; when it is off the map stands
        //still and the rotation moves to the head's arm instead, so the drive still reads as
        //at work - a head walking the track is what the eye is really following.
        public bool Spinning
        {
            get { return spinning; }
            set { if (spinning != value) { spinning = value; Invalidate(); } }
        }

        public int HeadBytePosition
        {
            get { return headBytePosition; }
            set { if (headBytePosition != value) { headBytePosition = value; Invalidate(); } }
        }

        //Whether the drive is reading with its head between two tracks rather than over
        //one - a seek that stopped a step short. The head's dot then rides the gap
        //between the rings and the gap is drawn through in the warning colour, so a read
        //of the flux straddling two tracks reads at a glance.
        public bool HeadBetweenTracks
        {
            get { return headBetweenTracks; }
            set { if (headBetweenTracks != value) { headBetweenTracks = value; Invalidate(); } }
        }

        //How far into the gap the head sits, from zero (over a track) to one (a whole
        //step short of the next): the dot's radius between the two rings.
        public double HeadTrackFraction
        {
            get { return headTrackFraction; }
            set { if (headTrackFraction != value) { headTrackFraction = value; Invalidate(); } }
        }

        //Raised when a click lands on a sector, naming the track and slot it hit - the
        //watcher turns that into a window onto the sector's own bytes.
        public event EventHandler<SectorClickEventArgs> SectorClicked;

        //Raised when the pointer settles on a sector, naming the track and slot - but only
        //when the pair changes, so the watcher can show a card per resting place without
        //rebuilding it on every mouse pixel. Leaving a sector for the blank between wedges
        //raises SectorHoverLeft; so does leaving the control.
        public event EventHandler<SectorClickEventArgs> SectorHoverChanged;
        public event EventHandler SectorHoverLeft;

        //Raised when the right button lands on a sector - the watcher's window onto the
        //sector's bytes rather than the left button's.
        public event EventHandler<SectorClickEventArgs> SectorRightClicked;

        public RingColourMode ColourMode
        {
            get { return colourMode; }
            set { if (colourMode != value) { colourMode = value; Invalidate(); } }
        }

        public RingAlignmentMode AlignmentMode
        {
            get { return alignmentMode; }
            set { if (alignmentMode != value) { alignmentMode = value; Invalidate(); } }
        }

        //The file the watcher's legend has picked, if any: in the file colour modes its
        //wedges get outlined, so the file's extent reads at a glance. Null when nothing is
        //picked.
        public string HighlightedFile
        {
            get { return highlightedFile; }
            set { if (highlightedFile != value) { highlightedFile = value; Invalidate(); } }
        }

        //The drive's read and write history, for the two activity colour modes. The rings
        //read it live rather than baking it into the cached map - it changes every access
        //and the map is expensive - and it is never painted into the map's bitmap, only
        //drawn over it each frame.
        private SectorActivityTracker activity;

        public SectorActivityTracker Activity
        {
            get { return activity; }
            set { activity = value; Invalidate(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            if (scanner == null)
                return;
            var geometry = GeometryOf();
            if (MapIsStale())
                RebuildMap();
            if (mapBitmap != null)
            {
                //Rotate the cached platter about its centre: the map is baked at rest, so
                //the whole disk turns with one transform. With the spin off the platter is
                //left standing and the turn is given to the arm instead.
                var state = g.Save();
                g.TranslateTransform(geometry.CentreX, geometry.CentreY);
                if (spinning)
                    g.RotateTransform((float)rotationDegrees);
                g.DrawImage(mapBitmap, -geometry.CentreX, -geometry.CentreY);
                g.Restore(state);
            }
            DrawOverlays(g, geometry);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int track, slot;
            if (!TryHitSector(e.Location, out track, out slot))
            {
                IfHoveringRaiseLeft();
                return;
            }
            if (track == hoverTrack && slot == hoverSlot)
                return;    // the same sector: the card stands as it is
            hoverTrack = track;
            hoverSlot = slot;
            var changed = SectorHoverChanged;
            if (changed != null)
                changed(this, new SectorClickEventArgs(track, slot));
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            IfHoveringRaiseLeft();
            base.OnMouseLeave(e);
        }

        //The pointer has left the sector it was showing (or the control): the watcher
        //takes its card back, unless another card is pinned.
        private void IfHoveringRaiseLeft()
        {
            if (hoverTrack < 0)
                return;
            hoverTrack = -1;
            hoverSlot = -1;
            var left = SectorHoverLeft;
            if (left != null)
                left(this, EventArgs.Empty);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            int track, slot;
            if (!TryHitSector(e.Location, out track, out slot))
                return;
            var args = new SectorClickEventArgs(track, slot);
            if (e.Button == MouseButtons.Right)
            {
                var rightClicked = SectorRightClicked;
                if (rightClicked != null)
                    rightClicked(this, args);
                return;
            }
            var handler = SectorClicked;
            if (handler != null)
                handler(this, args);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (mapBitmap != null) mapBitmap.Dispose();
                smallFont.Dispose();
                foreach (var pen in dataLevelPens) pen.Dispose();
            }
            base.Dispose(disposing);
        }

        //Where the rings sit: track 0 outermost, the outer edge kept clear of the control's
        //bounds for the labels, and the track numbers climbing inwards towards the hub the
        //way they climb inwards on the real disk.
        private Geometry GeometryOf()
        {
            float outer = Math.Min(ClientSize.Width, ClientSize.Height) / 2f - EdgeMargin;
            if (outer < 20)
                outer = 20;
            return new Geometry
            {
                CentreX = ClientSize.Width / 2f,
                CentreY = ClientSize.Height / 2f,
                OuterRadius = outer,
                InnerRadius = outer * 0.30f,
                Thickness = (outer - outer * 0.30f) / scanner.TrackCount,
            };
        }

        //The radius a track's ring runs along its middle. Track 0 is the outermost ring,
        //so the distance runs inwards as the track number rises.
        private static float MidRadiusOf(Geometry geometry, int track)
        {
            return geometry.OuterRadius - geometry.Thickness * (track + 0.5f);
        }

        private bool MapIsStale()
        {
            return mapBitmap == null
                | cachedScanVersion != scanner.ScanVersion
                | cachedSize != ClientSize
                | cachedColourMode != colourMode
                | cachedAlignmentMode != alignmentMode
                | cachedHighlightedFile != highlightedFile;
        }

        //Render the platter's rings into the cached bitmap, and remember what they
        //were rendered from so staleness can be spotted.
        private void RebuildMap()
        {
            cachedSize = ClientSize;
            cachedColourMode = colourMode;
            cachedAlignmentMode = alignmentMode;
            cachedHighlightedFile = highlightedFile;
            cachedScanVersion = scanner.ScanVersion;

            if (mapBitmap != null)
            {
                mapBitmap.Dispose();
                mapBitmap = null;
            }
            if (ClientSize.Width < 4 | ClientSize.Height < 4)
                return;
            mapBitmap = new Bitmap(ClientSize.Width, ClientSize.Height);

            var geometry = GeometryOf();
            var flux = scanner.Medium as FluxDisk;
            BuildLayouts(flux);
            BuildDataRamp();
            var fileColours = BuildFileColours();

            using (var g = Graphics.FromImage(mapBitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                for (int track = 0; track < scanner.TrackCount; track++)
                    DrawTrackRings(g, geometry, track, fileColours);
            }
        }

        //The resting angle of every slot, per track: slot times the span in the aligned
        //mode, the interleave's spiral turned track by track in the physical-skew mode, the
        //angle each sector's IDAM was found at on the captured flux in the original-positions
        //mode, or the capture's sectors spread evenly into the arc its own gap leaves in the
        //pseudo-aligned mode - falling back to aligned wherever the capture has nothing to
        //say.
        private void BuildLayouts(FluxDisk flux)
        {
            trackLayouts.Clear();
            //The spiral's step, worked out once: how many slots one track's wedge turn on
            //the next.
            int skewSteps = alignmentMode == RingAlignmentMode.PhysicalSkew ? SkewSteps() : 0;
            for (int track = 0; track < scanner.TrackCount; track++)
            {
                var layout = new TrackLayout(scanner.SectorsPerTrack);
                for (int slot = 0; slot < scanner.SectorsPerTrack; slot++)
                    layout.Starts[slot] = slot * SectorSpan;

                if (alignmentMode == RingAlignmentMode.PhysicalSkew)
                {
                    //Track 0 keeps its slots where they are and every inner track's slots
                    //have moved on by one skew step - the interleave's own turn, accumulated
                    //track by track into the spiral a formatted disk actually carries.
                    for (int slot = 0; slot < scanner.SectorsPerTrack; slot++)
                        layout.Starts[slot] = TurnedToNorth((slot + track * skewSteps) * SectorSpan);
                }
                else if (flux != null
                    & (alignmentMode == RingAlignmentMode.OriginalPositions | alignmentMode == RingAlignmentMode.PseudoAligned))
                {
                    var offsets = flux.SectorIdamOffsets(track);
                    int bitCount = flux.RevolutionBitCount(track);
                    if (offsets != null & bitCount > 0)
                    {
                        var captured = new float[scanner.SectorsPerTrack];
                        for (int slot = 0; slot < scanner.SectorsPerTrack; slot++)
                        {
                            int sector = flux.SectorOfSlot(slot);
                            captured[slot] = (sector >= 0 & sector < offsets.Length & offsets[sector] >= 0)
                                ? offsets[sector] * 360f / bitCount : -1f;
                        }

                        if (alignmentMode == RingAlignmentMode.OriginalPositions)
                        {
                            for (int slot = 0; slot < scanner.SectorsPerTrack; slot++)
                                if (captured[slot] >= 0f)
                                    layout.Starts[slot] = captured[slot];
                        }
                        else
                        {
                            PseudoAlignTrack(layout, captured);
                        }
                    }
                }
                trackLayouts[track] = layout;
            }
        }

        //A pseudo-alignment of one track's wedge angles. The capture left a white gap where
        //the formatter stopped short of a full revolution; rather than centre that gap on
        //twelve o'clock, the track's leading edge - the sector that begins just after the
        //gap - is turned to twelve, and the sectors that were found step evenly clockwise
        //from there, so the track reads as roughly aligned while keeping the capture's own
        //proportions. A sector that was not found keeps its slot's place in the order,
        //squeezed into the arc by its aligned fraction and turned by the same amount.
        private void PseudoAlignTrack(TrackLayout layout, float[] captured)
        {
            var found = new List<int>();
            for (int slot = 0; slot < captured.Length; slot++)
                if (captured[slot] >= 0f)
                    found.Add(slot);
            if (found.Count < 2)
                return;                     //nothing worth spreading - the aligned angles stand

            //Order the found sectors by the angle they were recorded at.
            found.Sort((a, b) => captured[a].CompareTo(captured[b]));

            //The widest run of angles with no sector start in it - the formatter's gap - and
            //which of the found sectors it comes after. That sector's leading edge is the
            //track's leading edge.
            float widest = 0f;
            int gapBefore = found.Count - 1;
            for (int i = 0; i < found.Count; i++)
            {
                var to = i == found.Count - 1 ? captured[found[0]] + 360f : captured[found[i + 1]];
                if (to - captured[found[i]] > widest)
                {
                    widest = to - captured[found[i]];
                    gapBefore = i;
                }
            }
            widest = Math.Min(widest, 360f - 16f);   //keep a visible gap and a workable arc

            //The found sector that follows the gap opens at twelve o'clock, and the others
            //step evenly clockwise from it. The steps are counted round the circle in rank
            //space before the turn, so the sectors that sit before the gap in the capture's
            //own order wrap on past the last one - turning a negative multiple of the step
            //would fling them to the far side of the circle and open a hole wherever the
            //capture's revolution happened to start.
            float arc = 360f - widest;
            float step = arc / found.Count;
            int lead = (gapBefore + 1) % found.Count;
            for (int i = 0; i < found.Count; i++)
                layout.Starts[found[i]] = TurnedToNorth(((i - lead + found.Count) % found.Count) * step);

            //The ones that were not found keep their slot's order, squeezed into the arc in
            //proportion to where the aligned layout would have put them and turned the same
            //way, so they stay between the found sectors' angles.
            for (int slot = 0; slot < captured.Length; slot++)
                if (captured[slot] < 0f)
                    layout.Starts[slot] = TurnedToNorth(slot * SectorSpan * arc / 360f - lead * step);
        }

        //An angle brought back into the first turn, so a start can be negative without
        //confusing the wedge drawing or the click test.
        private static float TurnedToNorth(float angle)
        {
            var turned = angle % 360f;
            return turned < 0f ? turned + 360f : turned;
        }

        //The heat ramp, quantised to a handful of pens so drawing a sector's data is a
        //loop over cheap compares rather than a pen per pixel.
        private void BuildDataRamp()
        {
            for (int i = 0; i < DataLevelSteps; i++)
            {
                dataLevelColours[i] = DiskVisuals.DataValueColour((i + 1) * 255 / DataLevelSteps);
                dataLevelPens[i].Color = dataLevelColours[i];
            }
        }

        //One colour per directory file, spread around the hue wheel by the golden angle so
        //neighbouring files never sit close in colour.
        private Dictionary<string, Color> BuildFileColours()
        {
            var colours = new Dictionary<string, Color>();
            foreach (var file in scanner.Files)
            {
                if (!colours.ContainsKey(file.Name))
                    colours[file.Name] = DiskVisuals.FileHueColour(colours.Count);
            }
            return colours;
        }

        private void DrawTrackRings(Graphics g, Geometry geometry, int track, Dictionary<string, Color> fileColours)
        {
            float midRadius = MidRadiusOf(geometry, track);
            var ringBounds = new RectangleF(geometry.CentreX - midRadius, geometry.CentreY - midRadius,
                midRadius * 2, midRadius * 2);
            TrackLayout layout;
            if (!trackLayouts.TryGetValue(track, out layout))
                layout = new TrackLayout(scanner.SectorsPerTrack);

            //The wedge is the ring minus the gap either side; at the smallest window sizes
            //a ring is a pixel wide, so the pen keeps a usable minimum.
            using (var wedgePen = new Pen(Color.FromArgb(50, 50, 55), Math.Max(0.6f, geometry.Thickness - 0.7f)))
            {
                wedgePen.StartCap = LineCap.Flat;
                wedgePen.EndCap = LineCap.Flat;
                //Blank wedges first: in the original-positions mode a written sector can
                //sit at an angle a blank slot's kept-aligned wedge also covers, and the
                //sector must survive on top of the fiction underneath it.
                for (int pass = 0; pass < 2; pass++)
                    for (int slot = 0; slot < scanner.SectorsPerTrack; slot++)
                    {
                        var state = scanner.StateOf(track, slot);
                        if ((state == SectorFillState.Blank) != (pass == 0))
                            continue;
                        //The map is baked at rest: physical angle minus ninety puts twelve
                        //o'clock at the top of GDI's angle scale.
                        float start = layout.Starts[slot] - 90f + GapDegrees / 2;
                        wedgePen.Color = SectorColour(track, slot, state, fileColours);
                        g.DrawArc(wedgePen, ringBounds, start, SectorSpan - GapDegrees);
                    }
                //The data lines go over every wedge, so no later slot's wedge can cut
                //an earlier slot's data in half.
                if (colourMode == RingColourMode.DataDensity | colourMode == RingColourMode.FilesAndData)
                    for (int slot = 0; slot < scanner.SectorsPerTrack; slot++)
                    {
                        var state = scanner.StateOf(track, slot);
                        if (state != SectorFillState.Formatted & state != SectorFillState.Written)
                            continue;
                        DrawDataPixels(g, geometry, track, slot, midRadius, layout.Starts[slot]);
                    }
                //A thin border round every sector that has something in it: without one
                //neighbouring wedges run together, which the original-positions view in
                //particular makes hard to read.
                using (var borderPen = new Pen(Color.FromArgb(35, 35, 40), 1f))
                {
                    float halfBand = Math.Max(0.6f, geometry.Thickness - 0.7f) / 2f;
                    for (int slot = 0; slot < scanner.SectorsPerTrack; slot++)
                    {
                        if (scanner.StateOf(track, slot) == SectorFillState.Blank)
                            continue;
                        for (int side = 0; side < 2; side++)
                        {
                            float edge = layout.Starts[slot] + (side == 0 ? GapDegrees / 2 : SectorSpan - GapDegrees / 2);
                            float angle = (edge - 90f) * (float)Math.PI / 180f;
                            g.DrawLine(borderPen,
                                geometry.CentreX + (midRadius - halfBand) * (float)Math.Cos(angle),
                                geometry.CentreY + (midRadius - halfBand) * (float)Math.Sin(angle),
                                geometry.CentreX + (midRadius + halfBand) * (float)Math.Cos(angle),
                                geometry.CentreY + (midRadius + halfBand) * (float)Math.Sin(angle));
                        }
                    }
                }
            }

            //In the file colour modes a damaged wedge a file claims is painted in the file's
            //hue, so a file's unreadable sectors would silently look healthy - damage gets
            //an outline of its own over those, whether or not anything is picked.
            if (colourMode == RingColourMode.Files | colourMode == RingColourMode.FilesAndData)
            {
                using (var damagedPen = new Pen(DiskVisuals.DamagedColour, 1.8f))
                    for (int slot = 0; slot < scanner.SectorsPerTrack; slot++)
                    {
                        if (scanner.FileOf(track, slot) == null
                            || scanner.StateOf(track, slot) != SectorFillState.Damaged)
                            continue;
                        g.DrawArc(damagedPen, ringBounds, layout.Starts[slot] - 90f + GapDegrees / 2,
                            SectorSpan - GapDegrees);
                    }
            }

            //A file picked from the legend gets a bright outline round every wedge it
            //claims, so the file's extent reads at a glance in the file colour modes. Its
            //damaged wedges are outlined in thick red instead: picking an impacted file
            //picks out exactly which of its sectors are unreadable.
            if (highlightedFile != null
                & (colourMode == RingColourMode.Files | colourMode == RingColourMode.FilesAndData))
            {
                using (var highlightPen = new Pen(Color.White, 2.4f))
                using (var damagedPen = new Pen(DiskVisuals.DamagedColour, 3f))
                    for (int slot = 0; slot < scanner.SectorsPerTrack; slot++)
                    {
                        if (highlightedFile != scanner.FileOf(track, slot))
                            continue;
                        var pen = scanner.StateOf(track, slot) == SectorFillState.Damaged
                            ? damagedPen : highlightPen;
                        g.DrawArc(pen, ringBounds, layout.Starts[slot] - 90f + GapDegrees / 2,
                            SectorSpan - GapDegrees);
                    }
            }
        }

        private Color SectorColour(int track, int slot, SectorFillState state, Dictionary<string, Color> fileColours)
        {
            switch (colourMode)
            {
                case RingColourMode.FillState:
                    return DiskVisuals.ColourOf(state);

                case RingColourMode.Files:
                case RingColourMode.FilesAndData:
                    //Track 0 is the file system's own home: directory and bitmap, not files.
                    if (track == 0)
                        return Color.FromArgb(96, 96, 116);
                    string name = scanner.FileOf(track, slot);
                    if (name != null)
                    {
                        Color colour;
                        if (fileColours.TryGetValue(name, out colour))
                            return colour;
                    }
                    //Data the directory does not claim - lost sectors, scratch space, or a
                    //disk whose file system was never written.
                    if (state == SectorFillState.Written)
                        return Color.FromArgb(232, 140, 48);
                    return DiskVisuals.ColourOf(state);

                default:
                    return DiskVisuals.ColourOf(state);
            }
        }

        //A sector's data as radial lines: one sample every couple of pixels of arc, up to
        //the hundred and twenty-eight bytes there are, each coloured by what the byte holds.
        //Zero bytes draw nothing, so the state's own colour shows through for the gaps.
        private void DrawDataPixels(Graphics g, Geometry geometry, int track, int slot, float midRadius, float startAngle)
        {
            if (geometry.Thickness < 2.4f)
                return;                             // too thin a ring to sample inside
            var data = scanner.SectorDataOf(track, slot);
            float arcLength = (float)(2 * Math.PI * midRadius) * (SectorSpan - GapDegrees) / 360f;
            int samples = (int)(arcLength / 2.2f);
            if (samples < 4) samples = 4;
            if (samples > 128) samples = 128;

            //The band runs inwards from the outside, so the data lines sit half a pixel
            //clear of both of the track's ring edges.
            float inner = geometry.OuterRadius - geometry.Thickness * (track + 1) + 0.8f;
            float outer = inner + geometry.Thickness - 1.6f;
            float step = (SectorSpan - GapDegrees) / samples;
            for (int level = 0; level < DataLevelSteps; level++)
            {
                //Not a using: the pens belong to the view and outlive every map rebuild -
                //disposing one here would leave the next rebuild drawing with a dead pen.
                var pen = dataLevelPens[level];
                {
                    for (int i = 0; i < samples; i++)
                    {
                        int value = data[i * 128 / samples];
                        int levelOfValue = (value - 1) * DataLevelSteps / 255;
                        if (value <= 0 || levelOfValue != level)
                            continue;
                        float angle = (startAngle + (i + 0.5f) * step - 90f) * (float)Math.PI / 180f;
                        float x1 = geometry.CentreX + inner * (float)Math.Cos(angle);
                        float y1 = geometry.CentreY + inner * (float)Math.Sin(angle);
                        float x2 = geometry.CentreX + outer * (float)Math.Cos(angle);
                        float y2 = geometry.CentreY + outer * (float)Math.Sin(angle);
                        g.DrawLine(pen,x1,y1,x2,y2);
                    }
                }
            }
        }

        //Everything that moves or changes independently of the platter's own picture: the
        //head's arm, the current track's outline, the hub, the track numbers and the
        //density legend.
        private void DrawOverlays(Graphics g, Geometry geometry)
        {
            //The drive's activity over the wedges, under the same turn as the platter -
            //a glow that follows the last read or write as it fades, or the cumulative
            //heat of everything the drive has ever done to the sector. Read live from the
            //clock each frame; never baked into the cached map, which changes only when
            //the medium or a write does.
            if ((colourMode == RingColourMode.ActivityGlow | colourMode == RingColourMode.CumulativeHeat)
                && activity != null)
            {
                var state = g.Save();
                g.TranslateTransform(geometry.CentreX, geometry.CentreY);
                if (spinning)
                    g.RotateTransform((float)rotationDegrees);
                DrawActivity(g, geometry);
                g.Restore(state);
            }

            //The inner disk beyond the last track: the hub's disc, reaching in to where the
            //rings end, and the index hole in it carried round by the disk's own turning,
            //the way the hole on a real disk is.
            float hubRadius = geometry.InnerRadius;
            if (hubRadius > 8)
            {
                using (var brush = new SolidBrush(Color.FromArgb(70, 70, 80)))
                    g.FillEllipse(brush, geometry.CentreX - hubRadius, geometry.CentreY - hubRadius, hubRadius * 2, hubRadius * 2);
                var holeAngle = (float)((spinning ? rotationDegrees : 0.0) * Math.PI / 180.0);
                var holeX = geometry.CentreX + hubRadius * 0.5f * (float)Math.Sin(holeAngle);
                var holeY = geometry.CentreY - hubRadius * 0.5f * (float)Math.Cos(holeAngle);
                using (var brush = new SolidBrush(BackColor))
                    g.FillEllipse(brush, holeX - 4f, holeY - 4f, 8f, 8f);
                DrawCentreText(g, "T" + CentreTrackText(), Color.White, 9f);
            }

            //The current track, outlined where its ring begins and ends.
            if (currentTrack >= 0 & currentTrack < scanner.TrackCount)
            {
                float midRadius = MidRadiusOf(geometry, currentTrack);
                using (var pen = new Pen(Color.FromArgb(190, 40, 40, 40), 1.6f))
                {
                    g.DrawEllipse(pen, geometry.CentreX - midRadius - geometry.Thickness / 2 + 0.8f,
                        geometry.CentreY - midRadius - geometry.Thickness / 2 + 0.8f,
                        (midRadius + geometry.Thickness / 2 - 0.8f) * 2,
                        (midRadius + geometry.Thickness / 2 - 0.8f) * 2);
                    g.DrawEllipse(pen, geometry.CentreX - midRadius + geometry.Thickness / 2 - 0.8f,
                        geometry.CentreY - midRadius + geometry.Thickness / 2 - 0.8f,
                        (midRadius - geometry.Thickness / 2 + 0.8f) * 2,
                        (midRadius - geometry.Thickness / 2 + 0.8f) * 2);
                }
                //A read between two tracks also draws the circle the head is actually
                //riding - the gap between the rings - all the way round, in the orange
                //that says "off a track" against the platter's own colours.
                if (headBetweenTracks)
                {
                    float gapRadius = midRadius - (float)headTrackFraction * geometry.Thickness;
                    using (var pen = new Pen(BetweenTracksColour, 1.6f))
                        g.DrawEllipse(pen, geometry.CentreX - gapRadius, geometry.CentreY - gapRadius,
                            gapRadius * 2, gapRadius * 2);
                }
            }

            //The head's arm: while the disk spins it is fixed at six o'clock the way the
            //drive's own head is, with the disk turning beneath it; with the spin off the arm
            //takes the disk's rotation and walks round the platter instead. Either way a dot
            //marks the track the head is reading or writing.
            float armTip = geometry.OuterRadius + 8f;
            var armAngle = (float)((spinning ? 180.0 : rotationDegrees) * Math.PI / 180.0);
            float armX = geometry.CentreX + armTip * (float)Math.Sin(armAngle);
            float armY = geometry.CentreY - armTip * (float)Math.Cos(armAngle);
            using (var pen = new Pen(Color.FromArgb(130, 130, 138), 2f))
                g.DrawLine(pen, geometry.CentreX, geometry.CentreY, armX, armY);
            if (currentTrack >= 0 & currentTrack < scanner.TrackCount)
            {
                //The dot marks the track the head is on, or - when it is reading between
                //two tracks - the gap it is actually riding, in the same orange the gap
                //circle is drawn in.
                float midRadius = MidRadiusOf(geometry, currentTrack);
                float dotRadius = headBetweenTracks
                    ? midRadius - (float)headTrackFraction * geometry.Thickness
                    : midRadius;
                float dotX = geometry.CentreX + dotRadius * (float)Math.Sin(armAngle);
                float dotY = geometry.CentreY - dotRadius * (float)Math.Cos(armAngle);
                using (var brush = new SolidBrush(headBetweenTracks ? BetweenTracksColour : Color.FromArgb(220, 50, 50)))
                    g.FillEllipse(brush, dotX - 3f, dotY - 3f, 6f, 6f);
            }

            //Track numbers down twelve o'clock, on small chips so they read over the rings.
            using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                for (int track = 0; track < scanner.TrackCount; track += TrackLabelEvery)
                {
                    float midRadius = MidRadiusOf(geometry, track);
                    var label = track.ToString();
                    var size = g.MeasureString(label, smallFont);
                    var chip = new RectangleF(geometry.CentreX - size.Width / 2 - 2, geometry.CentreY - midRadius - size.Height / 2 - 1,
                        size.Width + 4, size.Height + 2);
                    using (var brush = new SolidBrush(Color.FromArgb(235, 240, 240, 240)))
                        g.FillRectangle(brush, chip);
                    using (var brush = new SolidBrush(Color.FromArgb(90, 90, 95)))
                        g.DrawString(label, smallFont, brush, chip, format);
                }
            }

            //The data-density legend, only where its colours are actually in use.
            if (colourMode == RingColourMode.DataDensity | colourMode == RingColourMode.FilesAndData)
            {
                var bar = new Rectangle(10, ClientSize.Height - 26, 110, 10);
                using (var brush = new LinearGradientBrush(bar, dataLevelColours[0], dataLevelColours[DataLevelSteps - 1],
                    LinearGradientMode.Horizontal))
                    g.FillRectangle(brush, bar);
                using (var pen = new Pen(Color.FromArgb(120, 120, 125)))
                    g.DrawRectangle(pen, bar);
                using (var brush = new SolidBrush(Color.FromArgb(90, 90, 95)))
                {
                    g.DrawString("00", smallFont, brush, bar.X, bar.Y + bar.Height + 1);
                    g.DrawString("FF", smallFont, brush, bar.Right - 14, bar.Y + bar.Height + 1);
                }
            }

            //The cumulative-heat legend: the ramp itself, with its cold and hot ends named.
            if (colourMode == RingColourMode.CumulativeHeat)
            {
                var bar = new Rectangle(10, ClientSize.Height - 26, 110, 10);
                using (var brush = new LinearGradientBrush(bar, DiskVisuals.HeatColour(0), DiskVisuals.HeatColour(1),
                    LinearGradientMode.Horizontal))
                    g.FillRectangle(brush, bar);
                using (var pen = new Pen(Color.FromArgb(120, 120, 125)))
                    g.DrawRectangle(pen, bar);
                using (var brush = new SolidBrush(Color.FromArgb(90, 90, 95)))
                {
                    g.DrawString("cold", smallFont, brush, bar.X, bar.Y + bar.Height + 1);
                    g.DrawString("hot", smallFont, brush, bar.Right - 14, bar.Y + bar.Height + 1);
                }
            }
            else if (colourMode == RingColourMode.ActivityGlow)
            {
                //The two swatches the glow is made of: cyan for a read, amber for a write.
                using (var brush = new SolidBrush(Color.FromArgb(190, 0, 190, 255)))
                    g.FillRectangle(brush, 10, ClientSize.Height - 26, 12, 10);
                using (var brush = new SolidBrush(Color.FromArgb(190, 255, 170, 0)))
                    g.FillRectangle(brush, 26, ClientSize.Height - 26, 12, 10);
                using (var brush = new SolidBrush(Color.FromArgb(90, 90, 95)))
                {
                    g.DrawString("read", smallFont, brush, 42, ClientSize.Height - 26);
                    g.DrawString("write", smallFont, brush, 76, ClientSize.Height - 26);
                }
            }
        }

        //The activity overlay, drawn in platter coordinates - the caller has turned the
        //graphics about the hub for the disk's own rotation. Every sector's wedge gets
        //its glow or its heat; a sector with neither is left as it is.
        private void DrawActivity(Graphics g, Geometry geometry)
        {
            int now = Environment.TickCount;
            float halfBand = Math.Max(1f, geometry.Thickness / 2f - 1f);
            for (int track = 0; track < scanner.TrackCount; track++)
            {
                TrackLayout layout;
                if (!trackLayouts.TryGetValue(track, out layout))
                    continue;
                float midRadius = MidRadiusOf(geometry, track);
                float inner = midRadius - halfBand;
                float outer = midRadius + halfBand;
                if (inner <= 0.5f)
                    continue;
                for (int slot = 0; slot < scanner.SectorsPerTrack; slot++)
                {
                    float start = layout.Starts[slot] - 90f + GapDegrees / 2;
                    float sweep = SectorSpan - GapDegrees;
                    if (colourMode == RingColourMode.ActivityGlow)
                    {
                        int readAlpha = activity.GlowAlpha(track, slot, now, false);
                        int writeAlpha = activity.GlowAlpha(track, slot, now, true);
                        if (readAlpha > 0)
                            FillWedge(g, inner, outer, start, sweep, Color.FromArgb(readAlpha, 0, 190, 255));
                        if (writeAlpha > 0)
                            FillWedge(g, inner, outer, start, sweep, Color.FromArgb(writeAlpha, 255, 170, 0));
                    }
                    else
                    {
                        int heat = activity.HeatOf(track, slot);
                        if (heat <= 0)
                            continue;
                        double level = activity.MaxHeat > 0 ? heat / (double)activity.MaxHeat : 0;
                        var colour = DiskVisuals.HeatColour(level);
                        //A little see-through, so the sector's own colour still reads
                        //under the heat.
                        FillWedge(g, inner, outer, start, sweep,
                            Color.FromArgb((colour.A * 7) / 10, colour.R, colour.G, colour.B));
                    }
                }
            }
        }

        //One wedge of a track's ring, filled: the outer arc, across to the inner arc and
        //back, shut - the same band the map's own wedges are drawn in, angles as the map
        //uses them (twelve o'clock is the top, round clockwise).
        private static void FillWedge(Graphics g, float inner, float outer, float startAngle, float sweepAngle,
            Color colour)
        {
            using (var path = new GraphicsPath())
            {
                path.AddArc(-outer, -outer, outer * 2f, outer * 2f, startAngle, sweepAngle);
                path.AddArc(-inner, -inner, inner * 2f, inner * 2f, startAngle + sweepAngle, -sweepAngle);
                path.CloseFigure();
                using (var brush = new SolidBrush(colour))
                    g.FillPath(brush, path);
            }
        }

        //The track number in the hub: the whole track the head is on, or the fractional
        //track it sits at while reading between two tracks - "T3.5" for the gap halfway
        //in.
        private string CentreTrackText()
        {
            if (currentTrack < 0)
                return "0";
            return headBetweenTracks
                ? (currentTrack + headTrackFraction).ToString("0.##")
                : currentTrack.ToString();
        }

        private void DrawCentreText(Graphics g, string text, Color colour, float emSize)
        {
            using (var font = new Font(Font.FontFamily, emSize, FontStyle.Bold))
            using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            using (var brush = new SolidBrush(colour))
            {
                var box = new RectangleF(0, 0, ClientSize.Width, ClientSize.Height);
                g.DrawString(text, font, brush, box, format);
            }
        }

        //The logical sector number a physical slot holds, per the medium's interleave.
        private int SectorOfSlot(int slot)
        {
            var flux = scanner.Medium as FluxDisk;
            if (flux != null)
                return flux.SectorOfSlot(slot);
            var disk = scanner.Medium as Disk;
            if (disk != null)
                return disk.SectorOfSlot(slot);
            var order = Disk.KnownSectorOrder(scanner.SectorsPerTrack);
            return order[slot % order.Length];
        }

        //How many slots one track's wedges turn on the next in the physical-skew mode: the
        //slots between logical sector 0 and logical sector 1. The stock sixteen-slot
        //interleave puts them three slots apart, so each track spirals by three - sixty-seven
        //and a half degrees - and the disk's sectors read as the spiral they were written as.
        //One is used when the medium has no interleave to say, or when its sectors are laid
        //straight round: a step of one is no spiral, but every slot still sits where its own
        //track put it.
        private int SkewSteps()
        {
            int sectorZeroAt = 0;
            int sectorOneAt = -1;
            for (int slot = 0; slot < scanner.SectorsPerTrack; slot++)
            {
                int sector = SectorOfSlot(slot);
                if (sector == 0)
                    sectorZeroAt = slot;
                else if (sector == 1 && sectorOneAt < 0)
                    sectorOneAt = slot;
            }
            if (sectorOneAt < 0)
                return 1;
            int steps = (sectorOneAt - sectorZeroAt + scanner.SectorsPerTrack) % scanner.SectorsPerTrack;
            return steps == 0 ? 1 : steps;
        }

        //Which sector the pointer is over, if any: the track under its distance from the
        //hub, the slot under its angle turned back past the rotation. Hovering and clicking
        //both go through here so the two always agree.
        private bool TryHitSector(Point location, out int track, out int slot)
        {
            track = 0;
            slot = 0;
            if (scanner == null)
                return false;
            var geometry = GeometryOf();
            var dx = location.X - geometry.CentreX;
            var dy = location.Y - geometry.CentreY;
            var radius = (float)Math.Sqrt(dx * dx + dy * dy);
            //Track 0 is the outermost ring, so the distance runs outwards as it falls.
            track = (int)((geometry.OuterRadius - radius) / geometry.Thickness);
            if (track < 0 | track >= scanner.TrackCount)
                return false;

            //Turn the pointer back past the disk's rotation to the angle it sits at on the
            //platter, physical degrees from twelve o'clock. With the spin off the platter
            //stands still, so there is no rotation to turn back through.
            var angle = (float)(Math.Atan2(dy, dx) * 180 / Math.PI) + 90f - (spinning ? (float)rotationDegrees : 0f);
            angle = ((angle % 360f) + 360f) % 360f;

            slot = (int)(angle / SectorSpan);
            if (slot < 0) slot = 0;
            if (slot >= scanner.SectorsPerTrack) slot = scanner.SectorsPerTrack - 1;
            TrackLayout layout;
            if (trackLayouts.TryGetValue(track, out layout))
            {
                //The wedges sit where their starts put them, so the sector under the pointer
                //is the one whose wedge it fell inside: the last start at or before its
                //angle, wrapping past twelve o'clock - not merely the nearest start, which
                //would hand out the neighbour whenever the click sat past a wedge's middle.
                float best = float.MaxValue;
                for (int s = 0; s < scanner.SectorsPerTrack; s++)
                {
                    var delta = (angle - layout.Starts[s] + 360f) % 360f;
                    if (delta < best)
                    {
                        best = delta;
                        slot = s;
                    }
                }
            }
            return true;
        }

        //The platter's geometry: centre, outer and inner radii, and one track's thickness.
        private struct Geometry
        {
            public float CentreX;
            public float CentreY;
            public float OuterRadius;
            public float InnerRadius;
            public float Thickness;
        }

        //Where each sector of a track rests, in physical degrees from twelve o'clock,
        //one angle per slot of the medium.
        private class TrackLayout
        {
            public readonly float[] Starts;

            public TrackLayout(int sectorsPerTrack)
            {
                Starts = new float[sectorsPerTrack];
            }
        }
    }

    //The track and slot a click landed on, slot being the track's slot division rather
    //than the sector number, which the watch's own layout owns.
    public class SectorClickEventArgs : EventArgs
    {
        public SectorClickEventArgs(int track, int slot)
        {
            Track = track;
            Slot = slot;
        }

        public int Track { get; private set; }
        public int Slot { get; private set; }
    }
}