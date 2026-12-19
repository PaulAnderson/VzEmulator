using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace VzEmulator.Screen
{
    public abstract class Renderer
    {
        protected Byte[] _Memory;
        protected ushort _VideoMemoryStartAddress;
        protected DirectBitmap _GraphicsBitmap;

        public IAnnotator Annotator;

        protected virtual int Width { get; set; }
        protected virtual int Height { get; set; }
        protected const float AspectRatio = 1;

        //The vertical stretch the current mode applies to its pixels - the factor
        //ScaleToFill multiplies scaleX by. GraphicsModeRenderer overrides it with
        //the active mode's value, so an off-screen presenter (the VNC pump) can
        //reproduce the stretch CopyGraphicsBitmap gives the window instead of
        //pasting the raw mode bitmap 1:1 into a corner.
        public virtual float PixelAspectRatio { get { return AspectRatio; } }

        public bool UseFixedScale { get; set; }
        public int FixedScale { get; set; }
        public bool UseSmoothing { get; set; }

        protected ImageAttributes ImageAttributes { get; set; }

        public void SetDefaultImageAttributes()
        {
            ImageAttributes = new ImageAttributes();
        }
        public void SetGrayScaleImageAttributes()
        {

            var matrix = new[]
            {
                new[] { 0.299f, 0.299f, 0.299f, 0, 0 },
                new[] { 0.587f, 0.587f, 0.587f, 0, 0 },
                new[] { 0.114f, 0.114f, 0.114f, 0, 0 },
                new[] { 0f,      0,      0,      1, 0 },
                new[] { 0f,      0,      0,      0, 1 },
            };

            var ia = new ImageAttributes();
            ia.SetColorMatrix(new ColorMatrix(matrix));
            ImageAttributes = ia;
        }
        protected Renderer(byte[] Memory, ushort VideoMemoryStartAddress)
        {
            _Memory = Memory;
            _VideoMemoryStartAddress = VideoMemoryStartAddress;
            if (_Memory.Length - 1 < VideoMemoryStartAddress)
                throw new Exception("VideoMemoryStartAddress outside memory range");

        }

        public abstract Bitmap Render(System.Drawing.Graphics gr, ScreenConstants.ExtendedGraphicsModeFlags ModeFlags);

        protected void CopyGraphicsBitmap(Graphics gr, DirectBitmap graphicsBitmap, float aspectRatio)
        {
            gr.CompositingMode = CompositingMode.SourceCopy;
            if (UseSmoothing)
            {
                gr.CompositingQuality = CompositingQuality.HighQuality;
                gr.InterpolationMode = InterpolationMode.HighQualityBilinear;
            }
            else
            {
                gr.CompositingQuality = CompositingQuality.HighSpeed;
                gr.InterpolationMode = InterpolationMode.NearestNeighbor;
            }

            float scalex;
            float scaley;
            ScaleToFill(gr.ClipBounds.Width, gr.ClipBounds.Height, aspectRatio, out scalex, out scaley);

            if (scalex < 1 || scaley < 1) gr.InterpolationMode = InterpolationMode.HighQualityBilinear; //force smoothing if scaled down

            var srcRect = new Rectangle(0, 0, Width, Height);
            var destRect = new Rectangle(Margin, Margin, (int)(Width * scalex), (int)(Height * scaley));
            var destPoints = ToPoints(destRect);

            gr.DrawImage(graphicsBitmap.Bitmap, destPoints, srcRect, GraphicsUnit.Pixel, ImageAttributes);

        }

        //The border the screen is drawn inside. Everything on screen sits inside it, so a click
        //has to be measured from here rather than from the corner of the control.
        public const int Margin = 16;

        //The rectangle the screen occupies, given the size of the control it is painted into.
        //CopyGraphicsBitmap draws through this, and anything that needs to turn a click back into
        //a cell asks for the same thing, because the same arithmetic kept twice is how a click
        //starts landing on the wrong row.
        public Rectangle RenderedArea(int clipWidth, int clipHeight)
        {
            var scalex = 0f;
            var scaley = 0f;
            ScaleToFill(clipWidth, clipHeight, AspectRatio, out scalex, out scaley);
            return new Rectangle(Margin, Margin, (int)(Width * scalex), (int)(Height * scaley));
        }

        //How large a cell is drawn at. The screen fills as much of the control as it can, but a
        //fixed scale keeps whole numbers so the glyphs stay crisp instead of being resampled.
        private void ScaleToFill(float clipWidth, float clipHeight, float aspectRatio,
                                 out float scaleX, out float scaleY)
        {
            var availableWidth = clipWidth - Margin * 2;
            var availableHeight = clipHeight - Margin * 2;

            scaleX = availableWidth / Width;
            if (UseFixedScale && scaleX > 1) scaleX = (int)scaleX;
            scaleY = scaleX * aspectRatio;

            if (Height * scaleY > availableHeight)
            {
                scaleY = availableHeight / Height;
                if (UseFixedScale && scaleY > 1) scaleY = (int)scaleY;
                scaleX = scaleY / aspectRatio;
            }
        }

        protected PointF[] ToPoints(Rectangle rectangle)
        {
            var points = new PointF[3]
            {
                new PointF( rectangle.Left,rectangle.Top),
                new PointF( rectangle.Right,rectangle.Top),
                new PointF(rectangle.Left,rectangle.Bottom),
            };
            return points;
        }
    }
}
