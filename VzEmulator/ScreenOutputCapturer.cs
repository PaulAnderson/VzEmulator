using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using VzEmulator.Peripherals;

namespace VzEmulator
{
    //Captures the characters the emulated code writes to the screen *in the order
    //it writes them*, from the VRAM write monitor rather than by re-scanning the
    //finished screen. ScreenOutput fires on the CPU thread for every write to
    //0x7000-0x77FF, so this is output order by construction; file-loading writes
    //go through IMemoryAccessor instead of the router and emit nothing.
    //
    //The handler runs on the CPU thread: it decodes the character, applies the
    //same output-order heuristics the GUI screen-log window uses, and pushes the
    //result onto a queue a host-thread pump drains to a TextWriter. Only printable
    //characters plus the CR/LF inserted on line wraps are emitted.
    internal class ScreenOutputCapturer
    {
        public class CapturedChar
        {
            public char Value;
            public int X = -1; //screen column, or -1 for control output (CR/LF)
            public int Y = -1; //screen row, or -1
            public double Milliseconds;
        }

        private readonly Machine _machine;
        private readonly bool _timestamps;
        private readonly bool _positions;

        private readonly BlockingCollection<CapturedChar> _queue = new BlockingCollection<CapturedChar>();
        private Thread _pump;
        private TextWriter _writer;

        //Filter state. Only the CPU thread ever fires MemoryChanged, so these need
        //no locking - the same argument the GUI window relies on inside its Invoke.
        private int _lastAddress = -1;
        private byte _lastValue;
        private bool _clearing;
        private int _clearingCount;

        //A clear-screen (vz_cls, the kernel's CLS) fills all 512 cells with
        //spaces in one sequential run. The scroll heuristic below must not treat
        //the wrap to address 0 that follows such a fill as a screen redraw -
        //that wrap is new output on a screen that was just cleared.
        //Starts true: file-loading VRAM writes go through IMemoryAccessor and
        //never reach this monitor, so the first writes it sees are real output.
        private int _spaceRun;
        private int _spaceRunAddress = -1;
        private bool _screenHasText = true;

        public long TextCharsCaptured { get; private set; }
        public long GraphicsWritesSuppressed { get; private set; }

        public ScreenOutputCapturer(Machine machine, bool timestamps, bool positions)
        {
            _machine = machine;
            _timestamps = timestamps;
            _positions = positions;
        }

        public void Attach()
        {
            _machine.ScreenOutput.MemoryChanged += OnMemoryChanged;
        }

        public void Detach()
        {
            _machine.ScreenOutput.MemoryChanged -= OnMemoryChanged;
        }

        public void StartPump(TextWriter writer)
        {
            _writer = writer;
            _pump = new Thread(Pump) { IsBackground = true };
            _pump.Start();
        }

        //Stop accepting captures, let the pump drain the queue and flush, then
        //return how many characters were captured. Call only after the CPU has
        //stopped, so nothing is lost between the stop and the drain.
        public int StopAndDrain()
        {
            _queue.CompleteAdding();
            if (_pump != null)
                _pump.Join();
            var captured = TextCharsCaptured;
            if (_writer != null)
                _writer.Flush();
            return (int)Math.Min(captured, int.MaxValue);
        }

        private void Pump()
        {
            foreach (var item in _queue.GetConsumingEnumerable())
            {
                _writer.Write(Format(item));
            }
            _writer.Flush();
        }

        private string Format(CapturedChar item)
        {
            var builder = new StringBuilder();
            if (_timestamps)
                builder.Append(string.Format(CultureInfo.InvariantCulture, "[{0:F1}]", item.Milliseconds));
            if (_positions)
                builder.Append(item.X < 0 ? "" : string.Format(CultureInfo.InvariantCulture, "({0},{1})", item.X, item.Y));
            builder.Append(item.Value);
            return builder.ToString();
        }

        private void OnMemoryChanged(object sender, AddressChangedEventArgs e)
        {
            //In graphics mode VRAM writes are pixel data, not characters; counting
            //them and emitting nothing beats decoding garbage.
            if ((_machine.OutputLatch.Value & (byte)VzConstants.OutputLatchBits.GraphicsMode) != 0)
            {
                GraphicsWritesSuppressed++;
                return;
            }

            var address = e.Address - VzConstants.VideoRamStart;
            var c = e.NewData;
            if ((c & 0x60) == 0x60) c -= 0x40; //character set conversion
            if ((c & 0x1F) == c) c += 0x40;    //character set conversion

            //Track sequential spaces (a run of 512 means a clear-screen fill).
            //The heuristic must judge the screen as it was *before* the character
            //now being processed: the first character printed after a clear is
            //itself what turns the screen back into text.
            bool screenHadText = _screenHasText;
            if (c == 0x20 && (address == _spaceRunAddress + 1 || (_spaceRunAddress < 0 && address == 0)))
                _spaceRun++;
            else
                _spaceRun = 0;
            _spaceRunAddress = address;
            if (_spaceRun >= 512)
                _screenHasText = false;
            else if (c != 0x20)
                _screenHasText = true;

            //Output-order heuristics, ported from the GUI screen-log window.
            if (address == _lastAddress && c == _lastValue) return;
            if (address == _lastAddress + 1 && c == 0x20) return; //ignore space after cursor movement

            //Insert CR/LF if the last address was end of line and this address is
            //start of line; lines are 32 characters long.
            if (address % 32 == 0 && _lastAddress % 32 > 0 && address > _lastAddress
                || address % 32 == 0 && _lastAddress == address - 32
                || _lastAddress != 32 * 15 && address == 32 * 15)
            {
                if (_lastAddress < 510) //the last char of the screen is filtered out above
                    Enqueue('\r', -1, -1);
                Enqueue('\n', -1, -1);
            }
            if (address != 480 && address % 32 == 0 && _lastAddress % 32 > 0 && address < _lastAddress && _lastAddress - address < 32)
                return; //ignore character on first column of line; cursor moves there before going down a line
            if (_lastAddress >= 32 * 15 && address == 0 && screenHadText) //moved from last row to first position with text on screen: likely a scroll redraw; a wrap straight after a clear-screen fill is new output, not a redraw
            {
                _clearing = true;
            }
            if (_clearing)
            {
                if (address < 32 * 16 - 1 && _clearingCount < 512)
                {
                    _clearingCount++;
                    return;
                }
                _clearingCount = 0;
                _clearing = false;
            }
            if (address == 480 && _lastAddress > 480)
            {
                _lastAddress = address;
                _lastValue = c;
                return;
            }

            _lastAddress = address;
            _lastValue = c;

            //Printables only, per the CLI's capture rule.
            if (c < 0x20 || c > 0x7E) return;

            Enqueue((char)c, address % 32, address / 32);
        }

        private void Enqueue(char value, int x, int y)
        {
            //Emulated time: the cycle counter lags by at most one instruction,
            //which is deterministic and independent of host speed.
            var milliseconds = _machine.ClockCycleCount / (double)VzConstants.ClockFrequencyMhz / 1000.0;
            _queue.Add(new CapturedChar { Value = value, X = x, Y = y, Milliseconds = milliseconds });
            TextCharsCaptured++;
        }
    }
}