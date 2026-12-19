using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using VzEmulator.Peripherals;

namespace VzEmulator.Screen
{
    internal class ImageGraphicsPainter : GraphicsPainter
    {
        //The pixel aspect of whichever renderer produced the last image - graphics
        //modes stretch vertically per mode, text mode doesn't. The renderers' own
        //aspect values go stale when the other mode is active (SetUpGraphicsMode
        //only runs on a graphics render), so off-screen presenters read this
        //instead of querying a renderer directly.
        public float CurrentPixelAspectRatio { get; private set; }

        public ImageGraphicsPainter(byte[] VideoMemory, ILatchValue outputLatch, int RenderStartAddress, ILatchValue extendedGraphicsLatch = null)
            : base(VideoMemory, outputLatch, RenderStartAddress, extendedGraphicsLatch)
        {

        }
        public Bitmap GetImage()
        {
            SetModeFromOutputLatch(OutputLatch?.Value ?? 0);
            bool isGraphicsMode = ExtendedGraphicsMode.HasFlag(ScreenConstants.ExtendedGraphicsModeFlags.G_A_graphics);

            if (isGraphicsMode)
            {
                //todo scale pixels
                var bitmap = GraphicsModeRenderer.Render(null, ExtendedGraphicsMode);
                CurrentPixelAspectRatio = GraphicsModeRenderer.PixelAspectRatio;

                return bitmap.Clone(new Rectangle(0, 0, bitmap.Width, bitmap.Height), System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            }
            else
            {
                var bitmap = TextModeRenderer.Render(null, ExtendedGraphicsMode);
                CurrentPixelAspectRatio = TextModeRenderer.PixelAspectRatio;
                return bitmap;
            }
        }
    }
}
