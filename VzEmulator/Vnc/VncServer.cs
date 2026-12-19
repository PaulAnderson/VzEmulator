using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace VzEmulator.Vnc
{
    //A minimal RFB 3.8 server: zero dependencies beyond System.Net.Sockets and
    //System.Drawing-free - one blocking accept thread, one handler thread per
    //client, SecurityType None, a single-user replacement policy and raw
    //encoding only. The framebuffer arrives as 256x192 B,G,R,A snapshots from
    //PublishFrame; a client connecting mid-render simply gets the last whole
    //frame, and the pixel copy is done per request under the client's pixel
    //format lock.
    internal class VncServer : IDisposable
    {
        public const int Width = 256;
        public const int Height = 192;
        public const string DesktopName = "VZ300 Emulator";

        private const string VersionString = "RFB 003.008\n";

        private TcpListener _listener;
        private Thread _acceptThread;
        private volatile bool _running;
        private volatile TcpClient _currentClient;
        private volatile byte[] _frame;

        //The client's pixel format, negotiated by SetPixelFormat. Guarded so a
        //frame send in progress is never converted with a half-updated format.
        private readonly object _pixelFormatLock = new object();
        private int _clientBitsPerPixel = 32;
        private bool _clientLittleEndian = true;
        private int _clientRedMax = 255;
        private int _clientGreenMax = 255;
        private int _clientBlueMax = 255;
        private int _clientRedShift = 16;
        private int _clientGreenShift = 8;
        private int _clientBlueShift = 0;

        //Raised on the client handler thread with the X11 keysym and whether the
        //key is pressed. Release events are not filtered here - the consumer
        //ignores them, because VZ keys are pulses.
        public event Action<uint, bool> KeyDown;
        public event Action<string> ClientConnected;
        public event Action ClientDisconnected;

        public bool IsRunning { get { return _running; } }

        public void Start(string bindAddress, int port)
        {
            if (_running)
                throw new InvalidOperationException("VNC server already started");

            _frame = new byte[Width * Height * 4]; //black until the first pump tick
            _listener = new TcpListener(IPAddress.Parse(bindAddress), port);
            _listener.Start();
            _running = true;

            _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "VNC accept" };
            _acceptThread.Start();
        }

        public void Stop()
        {
            if (!_running)
                return;
            _running = false;
            try { _listener.Stop(); } catch { }
            CloseQuietly(Interlocked.Exchange(ref _currentClient, null));
        }

        //Called by the render pump with a whole, freshly allocated frame. The
        //reference swap is the thread-safety mechanism: readers take the array
        //once and never see a torn mix of two frames.
        public void PublishFrame(byte[] frame)
        {
            _frame = frame;
        }

        public void Dispose()
        {
            Stop();
        }

        private void AcceptLoop()
        {
            while (_running)
            {
                TcpClient client;
                try
                {
                    client = _listener.AcceptTcpClient();
                }
                catch (SocketException)
                {
                    break; //listener stopped
                }
                catch (ObjectDisposedException)
                {
                    break;
                }

                if (!_running)
                {
                    CloseQuietly(client);
                    break;
                }

                //Single-user server: a new connection replaces the current one.
                //The old handler's socket goes away, so its command loop ends on
                //the next read or write and reports the disconnect.
                var previous = Interlocked.Exchange(ref _currentClient, client);
                CloseQuietly(previous);

                var handler = new Thread(() => HandleClient(client))
                {
                    IsBackground = true,
                    Name = "VNC client"
                };
                handler.Start();
            }
        }

        private void HandleClient(TcpClient client)
        {
            try
            {
                client.NoDelay = true;
                var stream = client.GetStream();
                Handshake(stream);
                var description = DescribeClient(client);
                var handler = ClientConnected;
                if (handler != null) handler(description);
                CommandLoop(stream);
            }
            catch (Exception)
            {
                //Any failure mid-session just ends this client's connection; the
                //accept loop carries on and a new client can connect.
            }
            finally
            {
                CloseQuietly(client);
                var handler = ClientDisconnected;
                //Only report the disconnect if this connection is still the
                //current one - if it was replaced, the new client's connect event
                //already tells the story.
                if (handler != null && ReferenceEquals(_currentClient, client))
                    handler();
            }
        }

        private void Handshake(NetworkStream stream)
        {
            //RFB handshaking begins with the SERVER: it sends the highest
            //protocol version it supports, and the client replies with the
            //version it wants to use. Real clients (TightVNC, RealVNC) wait
            //for our version before sending theirs, so reading first would
            //deadlock; sending first also stays compatible with clients that
            //speak first (their bytes simply queue in the socket).
            WriteExact(stream, Encoding.ASCII.GetBytes(VersionString));

            var version = new byte[12];
            ReadExact(stream, version, 12);
            //Accept RFB 3.3, 3.7 and 3.8 clients; anything else is refused.
            var text = Encoding.ASCII.GetString(version, 0, 12).Trim();
            int minor;
            if (!text.StartsWith("RFB 003.") || !int.TryParse(text.Substring(8), out minor)
                || minor < 3 || minor > 8)
                throw new IOException("Unsupported RFB version: " + text);

            if (minor >= 7)
            {
                //Security types: one entry, None. The value for None is 1 - 0
                //is "authentication failure" and 2 is VNC Authentication.
                stream.WriteByte(1);
                stream.WriteByte(1);
                var selection = new byte[1];
                ReadExact(stream, selection, 1);
                if (selection[0] != 1)
                    throw new IOException("Client chose security type " + selection[0]);

                if (minor >= 8)
                {
                    //RFB 3.8 confirms the security handshake with a
                    //SecurityResult, then takes the client's ClientInit. We
                    //are single-user, so the shared-desktop flag is ignored.
                    WriteBe32(stream, 0);
                    var clientInit = new byte[1];
                    ReadExact(stream, clientInit, 1);
                }
            }
            //RFB 3.3 (and the misreported 3.5) has no security negotiation -
            //the server goes straight to ServerInit after the version exchange.

            var init = new MemoryStream();
            WriteBe16(init, Width);
            WriteBe16(init, Height);
            //ServerInit carries the server's preferred pixel format: a 16-byte
            //PIXEL_FORMAT (bpp, depth, big-endian flag, true-colour flag,
            //r/g/b max, r/g/b shift, 3 pad). Clients usually override it with
            //SetPixelFormat, which the command loop applies.
            init.WriteByte(32); //bits per pixel
            init.WriteByte(24); //depth
            init.WriteByte(0);  //big-endian flag: little-endian pixels
            init.WriteByte(1);  //true-colour flag
            WriteBe16(init, 255); //red max
            WriteBe16(init, 255); //green max
            WriteBe16(init, 255); //blue max
            init.WriteByte(16); //red shift
            init.WriteByte(8);  //green shift
            init.WriteByte(0);  //blue shift
            init.WriteByte(0); init.WriteByte(0); init.WriteByte(0); //pad
            var name = Encoding.ASCII.GetBytes(DesktopName);
            WriteBe32(init, name.Length);
            init.Write(name, 0, name.Length);
            WriteExact(stream, init.ToArray());
        }

        private void CommandLoop(NetworkStream stream)
        {
            while (_running)
            {
                var type = new byte[1];
                ReadExact(stream, type, 1);

                switch (type[0])
                {
                    case 0: //SetPixelFormat - 3 pad + 16-byte pixel format
                        var pf = new byte[19];
                        ReadExact(stream, pf, 19);
                        ApplyPixelFormat(pf);
                        break;
                    case 2: //SetEncodings - 1 pad + Be16 count + 4 per encoding
                        var encHead = new byte[3];
                        ReadExact(stream, encHead, 3);
                        var count = Be16(encHead, 1);
                        if (count < 0 || count > 4096)
                            throw new IOException("Encodings count out of range: " + count);
                        var encodings = new byte[4 * count];
                        ReadExact(stream, encodings, 0, encodings.Length);
                        break;
                    case 3: //FramebufferUpdateRequest - incremental + x,y,w,h
                        ReadExact(stream, new byte[9], 9); //area ignored: we always send the full frame
                        SendFramebufferUpdate(stream);
                        break;
                    case 4: //KeyEvent - down flag + 2 pad + keysym
                        var key = new byte[7];
                        ReadExact(stream, key, 7);
                        var pressed = key[0] != 0;
                        var keysym = (uint)Be32(key, 3);
                        var handler = KeyDown;
                        if (handler != null) handler(keysym, pressed);
                        break;
                    case 5: //PointerEvent - button mask + x,y (no pointer to drive)
                        ReadExact(stream, new byte[5], 5);
                        break;
                    case 6: //ClientCutText - 3 pad + Be32 length + text
                        var lenHead = new byte[7];
                        ReadExact(stream, lenHead, 7);
                        var length = Be32(lenHead, 3);
                        if (length < 0 || length > 1024 * 1024)
                            throw new IOException("CutText length out of range: " + length);
                        var textBuffer = new byte[length];
                        ReadExact(stream, textBuffer, 0, length); //drain and discard
                        break;
                    default:
                        throw new IOException("Unknown RFB message type: " + type[0]);
                }
            }
        }

        private void ApplyPixelFormat(byte[] pf)
        {
            //pf is the 19-byte message body: pf[0..2] pad, then the 16-byte
            //PIXEL_FORMAT - bpp, depth, big-endian flag, true-colour flag,
            //r/g/b max (Be16), r/g/b shift, 3 pad.
            var bitsPerPixel = pf[3];
            if (bitsPerPixel != 8 && bitsPerPixel != 16 && bitsPerPixel != 32)
                throw new IOException("Unsupported pixel format: " + bitsPerPixel + "bpp");
            if (pf[6] != 1)
                throw new IOException("Only true-colour pixel formats are supported");

            var littleEndian = pf[5] == 0;
            var redMax = Be16(pf, 7);
            var greenMax = Be16(pf, 9);
            var blueMax = Be16(pf, 11);

            lock (_pixelFormatLock)
            {
                _clientBitsPerPixel = bitsPerPixel;
                _clientLittleEndian = littleEndian;
                _clientRedMax = redMax;
                _clientGreenMax = greenMax;
                _clientBlueMax = blueMax;
                _clientRedShift = pf[13];
                _clientGreenShift = pf[14];
                _clientBlueShift = pf[15];
            }
        }

        private void SendFramebufferUpdate(NetworkStream stream)
        {
            byte[] frame = _frame;
            if (frame == null || frame.Length != Width * Height * 4)
                return; //no frame yet; the client will request again

            lock (_pixelFormatLock)
            {
                int bytesPerPixel = _clientBitsPerPixel / 8;
                if (_clientBitsPerPixel % 8 != 0 || bytesPerPixel < 1 || bytesPerPixel > 4)
                    return; //format we cannot produce; wait for a usable one

                bool directCopy = _clientBitsPerPixel == 32 && _clientLittleEndian
                    && _clientRedShift == 16 && _clientGreenShift == 8 && _clientBlueShift == 0
                    && _clientRedMax == 255 && _clientGreenMax == 255 && _clientBlueMax == 255;

                var payload = new byte[Width * Height * bytesPerPixel];
                if (directCopy)
                {
                    Buffer.BlockCopy(frame, 0, payload, 0, payload.Length);
                }
                else
                {
                    ConvertFrame(frame, payload, bytesPerPixel);
                }

                //16-byte header: message type 0 + pad, one rectangle, x/y = 0,
                //width/height, encoding raw (0). Pixel bytes follow immediately.
                var header = new byte[16];
                header[3] = 1; //rectangle count
                header[8] = (byte)(Width >> 8);
                header[9] = (byte)(Width & 0xff);
                header[10] = (byte)(Height >> 8);
                header[11] = (byte)(Height & 0xff);

                WriteExact(stream, header);
                WriteExact(stream, payload);
            }
        }

        //Converts the 256x192 B,G,R,A snapshot into the client's pixel format.
        private void ConvertFrame(byte[] source, byte[] payload, int bytesPerPixel)
        {
            int redShift = _clientRedShift;
            int greenShift = _clientGreenShift;
            int blueShift = _clientBlueShift;
            bool littleEndian = _clientLittleEndian;

            for (int i = 0; i < Width * Height; i++)
            {
                int b = source[i * 4 + 0];
                int g = source[i * 4 + 1];
                int r = source[i * 4 + 2];

                uint pixel = (uint)((Scale(r, _clientRedMax) << redShift)
                    | (Scale(g, _clientGreenMax) << greenShift)
                    | (Scale(b, _clientBlueMax) << blueShift));

                int offset = i * bytesPerPixel;
                if (littleEndian)
                {
                    for (int j = 0; j < bytesPerPixel; j++)
                        payload[offset + j] = (byte)(pixel >> (8 * j));
                }
                else
                {
                    for (int j = 0; j < bytesPerPixel; j++)
                        payload[offset + j] = (byte)(pixel >> (8 * (bytesPerPixel - 1 - j)));
                }
            }
        }

        private static int Scale(int value, int max)
        {
            return (max * value) / 255;
        }

        private static string DescribeClient(TcpClient client)
        {
            try
            {
                var endpoint = client.Client.RemoteEndPoint as IPEndPoint;
                if (endpoint != null)
                    return endpoint.Address + ":" + endpoint.Port;
            }
            catch { }
            return "client";
        }

        private static void CloseQuietly(TcpClient client)
        {
            if (client == null) return;
            try { client.Close(); } catch { }
        }

        private static void ReadExact(NetworkStream stream, byte[] buffer, int offset, int count)
        {
            int read = 0;
            while (read < count)
            {
                int got = stream.Read(buffer, offset + read, count - read);
                if (got <= 0)
                    throw new EndOfStreamException("Client closed the connection");
                read += got;
            }
        }

        private static void ReadExact(NetworkStream stream, byte[] buffer, int count)
        {
            ReadExact(stream, buffer, 0, count);
        }

        private static void WriteExact(NetworkStream stream, byte[] data)
        {
            //NetworkStream.Write returns void; a short write would corrupt the
            //stream, so flush per chunk rather than trusting a single call.
            stream.Write(data, 0, data.Length);
            stream.Flush();
        }

        private static int Be16(byte[] buffer, int offset)
        {
            return (buffer[offset] << 8) | buffer[offset + 1];
        }

        private static int Be32(byte[] buffer, int offset)
        {
            return (buffer[offset] << 24) | (buffer[offset + 1] << 16)
                 | (buffer[offset + 2] << 8) | buffer[offset + 3];
        }

        private static void WriteBe16(Stream stream, int value)
        {
            stream.WriteByte((byte)(value >> 8));
            stream.WriteByte((byte)value);
        }

        private static void WriteBe32(Stream stream, int value)
        {
            stream.WriteByte((byte)(value >> 24));
            stream.WriteByte((byte)(value >> 16));
            stream.WriteByte((byte)(value >> 8));
            stream.WriteByte((byte)value);
        }
    }
}