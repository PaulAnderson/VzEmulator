using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using VzEmulator.Peripherals;
using VzEmulator.Screen;

namespace VzEmulator.Vnc
{
    //The reusable VNC service: owns the RFB server, a render pump thread and
    //the keysym wiring. Used by both the headless runner and the GUI's menu
    //toggle. The pump renders with its own ImageGraphicsPainter - never the
    //GUI painter, and never shared between the two - and publishes whole
    //frames so slow clients cannot see a torn screen.
    internal class VncController : IDisposable
    {
        private const int PumpIntervalMs = 20; //~50 Hz, matching the GUI render timer's spirit

        private readonly Machine _machine;
        private readonly VncServer _server = new VncServer();
        private readonly X11KeysymMapper _mapper = new X11KeysymMapper();
        private readonly ManualResetEventSlim _stopEvent = new ManualResetEventSlim(false);
        private Thread _pumpThread;
        private volatile bool _running;

        public event Action<string> ClientConnected;
        public event Action ClientDisconnected;

        public bool IsRunning { get { return _running; } }

        public VncController(Machine machine)
        {
            _machine = machine;
            _server.KeyDown += OnServerKeyDown;
            _server.ClientConnected += description =>
            {
                var handler = ClientConnected;
                if (handler != null) handler(description);
            };
            _server.ClientDisconnected += () =>
            {
                var handler = ClientDisconnected;
                if (handler != null) handler();
            };
        }

        public void Start(string bindAddress, int port)
        {
            if (_running)
                return;
            _server.Start(bindAddress, port);
            _running = true;
            _stopEvent.Reset();
            _pumpThread = new Thread(PumpLoop) { IsBackground = true, Name = "VNC render pump" };
            _pumpThread.Start();
        }

        public void Stop()
        {
            if (!_running)
                return;
            _running = false;
            _stopEvent.Set();
            _server.Stop();
            var thread = _pumpThread;
            _pumpThread = null;
            if (thread != null)
            {
                try { thread.Join(1000); } catch { }
            }
        }

        public void Dispose()
        {
            Stop();
        }

        private void PumpLoop()
        {
            //Font loading reads "Fonts/Font.png" relative to the current
            //directory; the GUI and the headless runner both normalise that
            //before we get here, but a failure here must not take the thread
            //down silently - leave the server publishing its black frame.
            ImageGraphicsPainter painter;
            try
            {
                painter = new ImageGraphicsPainter(_machine.VideoMemory.Content,
                    _machine.OutputLatch, 0, _machine.AuExtendedGraphicsLatch);
            }
            catch (Exception)
            {
                return;
            }

            while (_running)
            {
                try
                {
                    var frame = RenderFrame(painter);
                    if (frame != null)
                        _server.PublishFrame(frame);
                }
                catch (Exception)
                {
                    //One bad frame must not kill the pump; the next tick retries.
                }
                _stopEvent.Wait(PumpIntervalMs);
            }
        }

        //Renders one frame into a freshly allocated 256x192 B,G,R,A array.
        private static byte[] RenderFrame(ImageGraphicsPainter painter)
        {
            var bitmap = painter.GetImage(); //text mode returns a SHARED bitmap - never dispose it
            using (var canvas = new Bitmap(VncServer.Width, VncServer.Height, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(canvas))
                {
                    g.FillRectangle(Brushes.Black, 0, 0, canvas.Width, canvas.Height);
                    DrawScreen(g, bitmap, painter.CurrentPixelAspectRatio);
                }
                var data = canvas.LockBits(new Rectangle(0, 0, canvas.Width, canvas.Height),
                    ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    var frame = new byte[data.Stride * canvas.Height];
                    Marshal.Copy(data.Scan0, frame, 0, frame.Length);
                    return frame;
                }
                finally
                {
                    canvas.UnlockBits(data);
                }
            }
        }

        //Places the mode bitmap onto the fixed 256x192 canvas the way the window
        //presents it. GraphicsModeRenderer.Render(null, ...) returns the raw mode
        //bitmap - the aspect-correcting stretch the window applies lives in
        //Renderer.CopyGraphicsBitmap, so without this a graphics mode would be
        //pasted 1:1 into the top-left corner. Text mode is natively 256x192, so
        //the same arithmetic reduces to a straight copy.
        private static void DrawScreen(Graphics g, Bitmap bitmap, float pixelAspectRatio)
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.CompositingQuality = CompositingQuality.HighSpeed;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;

            //ScaleToFill without the window's border: fill the canvas, honouring
            //the mode's pixel aspect, and never overshooting it in either direction.
            var scaleX = (float)VncServer.Width / bitmap.Width;
            var scaleY = scaleX * pixelAspectRatio;
            if (bitmap.Height * scaleY > VncServer.Height)
            {
                scaleY = (float)VncServer.Height / bitmap.Height;
                scaleX = scaleY / pixelAspectRatio;
            }
            if (scaleX < 1 || scaleY < 1)
                g.InterpolationMode = InterpolationMode.HighQualityBilinear; //force smoothing if scaled down, as the window does

            var destWidth = bitmap.Width * scaleX;
            var destHeight = bitmap.Height * scaleY;
            g.DrawImage(bitmap, new RectangleF(
                (VncServer.Width - destWidth) / 2f,
                (VncServer.Height - destHeight) / 2f,
                destWidth, destHeight));
        }

        private void OnServerKeyDown(uint keysym, bool pressed)
        {
            //VZ keys are pulses that age out on their own; a release event would
            //re-enqueue the key, so only presses are processed.
            if (!pressed)
                return;

            int? keyValue;
            Keys keys;
            bool idleGap;
            if (!_mapper.TryMap(keysym, out keyValue, out keys, out idleGap))
                return;

            var keyState = new Keyboard.KeyState(keyValue, keys);
            if (!keyState.IsKeyPressed || _machine.Keyboard.IsKeyValueVZKey(keyState))
                _machine.Keyboard.EnqueueKeyState(keyState);

            if (idleGap)
                _machine.Keyboard.EnqueueKeyState(new Keyboard.KeyState(null, Keys.None));
        }
    }
}