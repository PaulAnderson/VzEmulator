using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace VzEmulator.Peripherals
{
    //Byte-oriented seam between the RS-232 framing logic and whatever is at the far
    //end of the wire: a TCP peer (netcat, PuTTY), or (for tests) nothing at all.
    //Everything above this interface sees plain bytes - never bits - so host terminals
    //are immune to whatever bit-level quirks the cartridge turns out to have.
    //
    //Threading rules (shared by every implementation):
    // - Send/TryReceive are called from the CPU thread: they never block and never
    //   throw. A full queue drops the byte and counts it. The cartridge has no
    //   CTS/RTS lines, so honest flow control is "bounded queue + visible drop
    //   count", never back-pressure on the emulator.
    // - Transport threads never touch CPU-thread state; transport failures surface
    //   only as Connected/Disconnected events raised on the transport thread.
    // - Close() is idempotent and safe to race with a menu-toggle-during-form-close.
    public interface Rs232Link
    {
        bool IsConnected { get; }
        void Open();                                   // never throws
        void Close();                                  // idempotent, stops threads
        void Send(byte value);                         // CPU thread; never blocks/throws
        bool TryReceive(out byte value);               // CPU thread; false when empty
        event EventHandler Connected;
        event EventHandler Disconnected;
        long SentCount { get; }                        // bytes the framer handed the link
        long ReceivedCount { get; }                    // bytes dequeued from the link
        long DroppedBytes { get; }                     // bytes lost because a queue was full
    }

    //Owns the two bounded queues and the counters; subclasses own the transport.
    internal abstract class Rs232LinkBase : Rs232Link
    {
        private const int QueueCapacity = 256;
        protected const int PollMillis = 50;
        private readonly ConcurrentQueue<byte> _toFarEnd = new ConcurrentQueue<byte>();
        private readonly ConcurrentQueue<byte> _fromFarEnd = new ConcurrentQueue<byte>();
        private long _sentCount;
        private long _receivedCount;
        private long _droppedBytes;

        public abstract bool IsConnected { get; }
        public abstract void Open();
        public abstract void Close();
        public event EventHandler Connected;
        public event EventHandler Disconnected;
        public virtual void Send(byte value)
        {
            if (!IsConnected)
            {
                Interlocked.Increment(ref _droppedBytes);
                return;
            }
            if (_toFarEnd.Count >= QueueCapacity)
            {
                Interlocked.Increment(ref _droppedBytes);
                return;
            }
            _toFarEnd.Enqueue(value);
            Interlocked.Increment(ref _sentCount);
        }

        public bool TryReceive(out byte value)
        {
            if (_fromFarEnd.TryDequeue(out value))
            {
                Interlocked.Increment(ref _receivedCount);
                return true;
            }
            value = 0;
            return false;
        }

        public long SentCount => Interlocked.Read(ref _sentCount);
        public long ReceivedCount => Interlocked.Read(ref _receivedCount);
        public long DroppedBytes => Interlocked.Read(ref _droppedBytes);

        //Called by transport threads with a byte read from the far end. Overflow
        //drops with a count, exactly like the send side: the far end is allowed to
        //outrun the cartridge, and the drop count is how that shows up. Returns
        //whether the byte made it in, so subclasses can count successful deliveries.
        protected bool DeliverToGuest(byte value)
        {
            if (_fromFarEnd.Count >= QueueCapacity)
            {
                Interlocked.Increment(ref _droppedBytes);
                return false;
            }
            _fromFarEnd.Enqueue(value);
            return true;
        }

        //Drain helper for transport write threads: returns false when nothing is
        //queued for the far end.
        protected bool TryTakeForFarEnd(out byte value) => _toFarEnd.TryDequeue(out value);

        protected void RaiseConnected() => Connected?.Invoke(this, EventArgs.Empty);
        protected void RaiseDisconnected() => Disconnected?.Invoke(this, EventArgs.Empty);

        //Counts a byte the framer handed the link; the far-end queue path in
        //Send() does this, and subclasses that bypass the queue (loopback) still
        //want the counter to mean what the interface says it means.
        protected void CountSent() => Interlocked.Increment(ref _sentCount);

        protected static void JoinWithTimeout(Thread thread)
        {
            if (thread == null || thread == Thread.CurrentThread) return;
            try { thread.Join(1000); } catch { }
        }
    }

    //A link whose far end is itself: everything sent comes straight back. Used by
    //tests, and available as a no-peer mode later.
    internal class LoopbackRs232Link : Rs232LinkBase
    {
        public override bool IsConnected => true;
        public override void Open() { }
        public override void Close() { }

        public override void Send(byte value)
        {
            if (DeliverToGuest(value)) CountSent();
        }
    }

    //Listens for one TCP peer (netcat, PuTTY's telnet mode) and bridges it. Port 23
    //by default so `nc localhost 23` works with zero configuration. When the peer
    //vanishes mid-stream the listener immediately resumes accepting - the user never
    //has to touch the menu again.
    internal class TcpServerRs232Link : Rs232LinkBase
    {
        private readonly int _port;
        private TcpListener _listener;
        private Thread _acceptThread;
        private Thread _readThread;
        private Thread _writeThread;
        private volatile TcpClient _client;
        private volatile bool _stopping;
        private volatile bool _listenFailed;           //Open() could not bind the port
        private int _connectionId;                     //bumped per accepted client; stale threads check it
        private readonly ManualResetEventSlim _wake = new ManualResetEventSlim();

        public TcpServerRs232Link(int port)
        {
            _port = port;
        }

        public override bool IsConnected => _client != null && !_stopping;

        //True once after a failed Open(): the port could not be bound (in use, or no
        //permission). IsConnected is false both before any peer arrives and after a
        //failed bind, so the caller needs this to tell the two apart.
        public bool ListenFailed => _listenFailed;

        public override void Open()
        {
            if (_stopping) return;
            try
            {
                _listener = new TcpListener(IPAddress.Any, _port);
                _listener.Start();
                _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "Rs232 accept" };
                _acceptThread.Start();
            }
            catch
            {
                //Port in use or no permission: we simply are not connected, and the
                //UI learns that from the presenter. Never throw out of Open.
                _listenFailed = true;
                StopInternals();
            }
        }

        private void AcceptLoop()
        {
            while (!_stopping)
            {
                TcpClient client;
                try { client = _listener.AcceptTcpClient(); }
                catch
                {
                    if (_stopping) return;             //Close() tore the listener down mid-accept
                    continue;
                }
                var previous = _client;
                _client = client;
                int id = Interlocked.Increment(ref _connectionId);
                _readThread = new Thread(() => ReadLoop(client, id)) { IsBackground = true, Name = "Rs232 read" };
                _writeThread = new Thread(() => WriteLoop(client, id)) { IsBackground = true, Name = "Rs232 write" };
                _readThread.Start();
                _writeThread.Start();
                if (previous != null)
                {
                    try { previous.Close(); } catch { }    //a replacement peer supersedes the old socket
                }
                RaiseConnected();
            }
        }

        private void ReadLoop(TcpClient client, int id)
        {
            var buffer = new byte[512];
            try
            {
                var stream = client.GetStream();
                while (!_stopping)
                {
                    int read = stream.Read(buffer, 0, buffer.Length);
                    if (read <= 0) break;               //peer vanished
                    for (int i = 0; i < read; i++) DeliverToGuest(buffer[i]);
                }
            }
            catch
            {
                //Peer vanished, or Close() closed the socket under the read.
            }
            PeerGone(client, id);
        }

        private void WriteLoop(TcpClient client, int id)
        {
            byte value;
            while (!_stopping && Volatile.Read(ref _connectionId) == id)
            {
                if (TryTakeForFarEnd(out value))
                {
                    try { client.GetStream().WriteByte(value); }
                    catch { break; }
                }
                else _wake.Wait(PollMillis);
            }
            PeerGone(client, id);
        }

        //The connection this thread belonged to is dead. Close the socket and, if it
        //is still the live one, announce it exactly once.
        private void PeerGone(TcpClient client, int id)
        {
            try { client.Close(); } catch { }
            if (Volatile.Read(ref _connectionId) == id && _client == client)
            {
                _client = null;
                RaiseDisconnected();
            }
        }

        public override void Close()
        {
            if (_stopping) return;
            _stopping = true;
            StopInternals();
            _wake.Set();
            JoinWithTimeout(_acceptThread);
            JoinWithTimeout(_readThread);
            JoinWithTimeout(_writeThread);
        }

        private void StopInternals()
        {
            try { _listener?.Stop(); } catch { }
            var client = _client;
            _client = null;
            try { client?.Close(); } catch { }
        }
    }

    //Dials out and keeps trying: 1s, 2s, 4s ... up to a 30s cap between attempts, so
    //a listener that is down while the emulator starts (or comes up late) is picked
    //up automatically. Bytes queued for send while disconnected are dropped and
    //counted - the far end was not there to receive them.
    internal class TcpClientRs232Link : Rs232LinkBase
    {
        private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);
        private readonly string _host;
        private readonly int _port;
        private Thread _connectThread;
        private Thread _readThread;
        private Thread _writeThread;
        private volatile TcpClient _client;
        private volatile bool _stopping;
        private int _connectionId;
        private readonly ManualResetEventSlim _wake = new ManualResetEventSlim();

        public TcpClientRs232Link(string host, int port)
        {
            _host = host;
            _port = port;
        }

        public override bool IsConnected => _client != null && !_stopping;

        public override void Open()
        {
            if (_stopping) return;
            _connectThread = new Thread(ConnectLoop) { IsBackground = true, Name = "Rs232 connect" };
            _connectThread.Start();
        }

        private void ConnectLoop()
        {
            int attempt = 0;
            while (!_stopping)
            {
                TcpClient client = null;
                try
                {
                    client = new TcpClient();
                    if (!client.ConnectAsync(_host, _port).Wait(ConnectTimeout))
                        throw new TimeoutException();
                }
                catch
                {
                    try { client?.Close(); } catch { }
                    SleepWithWake(BackoffFor(attempt));
                    attempt++;
                    continue;
                }
                _client = client;
                attempt = 0;
                int id = Interlocked.Increment(ref _connectionId);
                _readThread = new Thread(() => ReadLoop(client, id)) { IsBackground = true, Name = "Rs232 connect read" };
                _writeThread = new Thread(() => WriteLoop(client, id)) { IsBackground = true, Name = "Rs232 connect write" };
                _readThread.Start();
                _writeThread.Start();
                RaiseConnected();
                //When the connection dies, the read thread is the first to notice;
                //it closes the socket, which frees the write thread too.
                JoinWithTimeout(_readThread);
                try { client.Close(); } catch { }
                _wake.Set();
                if (_client == client)                 //if PeerGone did not get there first
                {
                    _client = null;
                    RaiseDisconnected();
                }
                SleepWithWake(BackoffFor(attempt));
                attempt++;
            }
        }

        private void ReadLoop(TcpClient client, int id)
        {
            var buffer = new byte[512];
            try
            {
                var stream = client.GetStream();
                while (!_stopping)
                {
                    int read = stream.Read(buffer, 0, buffer.Length);
                    if (read <= 0) break;
                    for (int i = 0; i < read; i++) DeliverToGuest(buffer[i]);
                }
            }
            catch { }
            PeerGone(client, id);
        }

        private void WriteLoop(TcpClient client, int id)
        {
            byte value;
            while (!_stopping && Volatile.Read(ref _connectionId) == id)
            {
                if (TryTakeForFarEnd(out value))
                {
                    try { client.GetStream().WriteByte(value); }
                    catch { break; }
                }
                else _wake.Wait(PollMillis);
            }
            PeerGone(client, id);
        }

        private void PeerGone(TcpClient client, int id)
        {
            try { client.Close(); } catch { }
            if (Volatile.Read(ref _connectionId) == id && _client == client)
            {
                _client = null;
                RaiseDisconnected();
            }
        }

        private void SleepWithWake(TimeSpan delay)
        {
            //A Close() during the backoff sleep must not leave the thread parked:
            //wait on the shared wake event so Close can cut it short.
            _wake.Wait((int)Math.Ceiling(delay.TotalMilliseconds));
            _wake.Reset();
        }

        private static TimeSpan BackoffFor(int attempt)
        {
            long seconds = 1L << (int)Math.Min(attempt, 5);   //1,2,4,8,16,32 -> capped at 30
            return TimeSpan.FromSeconds(Math.Min(seconds, 30));
        }

        public override void Close()
        {
            if (_stopping) return;
            _stopping = true;
            var client = _client;
            _client = null;
            try { client?.Close(); } catch { }
            _wake.Set();
            JoinWithTimeout(_connectThread);
            JoinWithTimeout(_readThread);
            JoinWithTimeout(_writeThread);
        }
    }
}