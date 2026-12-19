using System;
using System.Diagnostics;
using System.Threading;

namespace VzEmulator.Vnc
{
    //Paces the CPU to wall-clock speed by sleeping the deficit in
    //ProcessClockCycles, which the Z80dotNet library calls through its clock
    //synchronizer after each run slice. Installed as machine.Cpu.ClockSync in
    //headless mode to replace AudioOut's output-buffer busy-wait: an idle VZ
    //then costs almost no CPU, and typing stays legible - keyboard keys are
    //pulses that age in CPU cycles, so they would expire instantly at turbo
    //speed.
    internal class RealtimeClockPacer : IClockSynced
    {
        private const decimal DefaultClockFrequencyMhz = VzConstants.ClockFrequencyMhz;

        private decimal _clockFrequencyMhz = DefaultClockFrequencyMhz;
        private readonly Stopwatch _watch = new Stopwatch();
        private long _totalTStates;
        private long _lastCheckTStates;

        public decimal ClockFrequency
        {
            get { return _clockFrequencyMhz; }
            set { _clockFrequencyMhz = value > 0 ? value : DefaultClockFrequencyMhz; }
        }

        public bool ClockSyncEnabled { get; set; } = true;

        public void ProcessClockCycles(int periodLengthInCycles)
        {
            if (!ClockSyncEnabled)
                return;

            _totalTStates += (long)periodLengthInCycles;

            long tStatesPerMs = (long)(_clockFrequencyMhz * 1000m);
            if (tStatesPerMs <= 0)
                return;

            //Check at most about every 2 ms of emulated time, to keep the
            //overhead of the arithmetic negligible.
            if (_totalTStates - _lastCheckTStates < tStatesPerMs * 2)
                return;
            _lastCheckTStates = _totalTStates;

            if (!_watch.IsRunning)
            {
                //Start the clock on the first slice so setup time is not charged
                //against the deficit.
                _watch.Start();
                _lastCheckTStates = _totalTStates;
                return;
            }

            long expectedMs = _totalTStates / tStatesPerMs;
            long deficitMs = expectedMs - _watch.ElapsedMilliseconds;
            if (deficitMs > 0)
                Thread.Sleep((int)Math.Min(deficitMs, 50));
        }
    }
}