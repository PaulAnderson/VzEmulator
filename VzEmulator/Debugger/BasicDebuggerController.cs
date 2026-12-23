using System;
using System.Collections.Generic;
using System.Threading;

namespace VzEmulator.Debug
{
    //The breakpoint store, as the gutter and the toolbar see it. BasicDebuggerController is
    //the production implementation; the seam exists so the gutter's click-to-toggle path can
    //be reasoned about without a CPU, and so a window test is not coupled to it.
    public interface IBreakpointSet
    {
        void SetBreakpoint(int lineNumber, bool on);
        void ClearBreakpoints();
        bool HasBreakpoint(int lineNumber);
        int BreakpointCount { get; }

        //Every line number currently armed, including ones the text no longer carries. The
        //window uses this to say how many breakpoints are orphaned rather than leaving them
        //invisible in the count.
        IEnumerable<int> Numbers { get; }
    }

    //The single authority on BASIC debug state for one machine: which line numbers carry a
    //breakpoint, whether a stop on the next line is pending, and the machine's own
    //stop/resume. Owned by the presenter, disposed with the debugger window.
    //
    //The hook is Cpu.BeforeInstructionExecution, subscribed only while attached, so there is
    //no cost when the window is closed. Per instruction the handler does one word read and
    //compares against the last line seen; a breakpoint or pending step stops the machine when
    //the line number changes, edge-wise - which is also why every pass of a FOR loop re-fires.
    //
    //Threading: the handler runs on the CPU thread and touches only volatile fields plus the
    //breakpoint set under its lock. UI-thread code writes through the public methods.
    public sealed class BasicDebuggerController : IDisposable, IBreakpointSet
    {
        private readonly ICpu _cpu;
        private readonly IIndexer _memory;
        private readonly Action _resume;
        private readonly SynchronizationContext _context;

        //Set by StepLine and PauseAtNextLine, cleared by Continue/Run. Read on the CPU thread.
        private volatile bool _stopOnNewLine;

        //The line number last seen; edge-triggering compares against it. Updated on every
        //change, so re-arming after RUN/GOTO/CONT is automatic. 0xFFFF (command level) is a
        //legitimate value, not a sentinel.
        private volatile ushort _lastSeenLine;

        private readonly HashSet<int> _breakpoints = new HashSet<int>();
        private readonly object _breakpointLock = new object();

        private bool _attached;

        //Raised when the machine has stopped on a breakpoint or a step. Raised on the CPU
        //thread, unless a SynchronizationContext was supplied, in which case it is posted to
        //that context's thread. Subscribers must not touch the UI directly otherwise.
        public event Action Halted;

        public CpuState CpuState => _cpu.State;
        public bool IsRunning => _cpu.State == CpuState.Running;

        //The line number the interpreter is executing now (0xFFFF = command level), or
        //CommandLevel before any line has been seen while attached.
        public ushort CurrentLine
        {
            get { return _lastSeenLine; }
        }

        //resume is what puts the CPU thread back on its feet - Machine.StartCpuTask in
        //production - because Z80dotNet's own Continue blocks its caller.
        public BasicDebuggerController(ICpu cpu, IIndexer memory, Action resume, SynchronizationContext context = null)
        {
            _cpu = cpu;
            _memory = memory;
            _resume = resume;
            _context = context;
        }

        //Start watching the line number. Idempotent. The first line change after attaching
        //is compared against what is in memory now, so a breakpoint set on the current line
        //fires on the next entry into it, not on attach.
        public void Attach()
        {
            if (_attached)
                return;
            _lastSeenLine = MemUtils.WordAt(_memory, BasicSysVars.CurrentBasicLineNumber);
            _cpu.BeforeInstructionExecution += OnBeforeInstructionExecution;
            _attached = true;
        }

        public void Detach()
        {
            if (!_attached)
                return;
            _cpu.BeforeInstructionExecution -= OnBeforeInstructionExecution;
            _attached = false;
        }

        private void OnBeforeInstructionExecution(object sender, InstructionEventArgs args)
        {
            var line = MemUtils.WordAt(_memory, BasicSysVars.CurrentBasicLineNumber);
            if (line == _lastSeenLine)
                return;
            _lastSeenLine = line;

            var stop = _stopOnNewLine;
            if (!stop)
            {
                lock (_breakpointLock)
                    stop = _breakpoints.Contains(line);
            }
            if (!stop)
                return;

            //The stop flag on InstructionEventArgs would not work here: this event's args
            //object is built fresh and never checked - the adapter only honours StopWhenComplete
            //on the *after*-instruction event. Cpu.Pause() sets the adapter's _isStopping flag,
            //which that check does see: the instruction in flight completes, the CPU thread
            //stops itself, and the flag clears on the way out.
            _cpu.Pause();

            var handler = Halted;
            if (handler == null)
                return;
            var context = _context;
            if (context != null)
                context.Post(_ => handler(), null);
            else
                handler();
        }

        //Go, stopping at the next breakpoint only.
        public void Continue()
        {
            _stopOnNewLine = false;
            _resume();
        }

        //Stop at the start of the next line the interpreter enters.
        public void StepLine()
        {
            _stopOnNewLine = true;
            _resume();
        }

        //Go all the way: no step pending, breakpoints still armed.
        public void Run()
        {
            _stopOnNewLine = false;
            _resume();
        }

        //Arm a stop at the start of the next line the interpreter enters, and leave the
        //machine running so it gets there. This is the pause button's stop when a BASIC line
        //is executing: parking at an arbitrary instruction instead would be just as safe to
        //read, but the boundary is the one point where the interpreter's state is coherent
        //by construction, and the line number the handler is watching is the one about to run.
        //
        //The caller decides when to give up on the boundary arriving - a program that loops
        //inside one line never changes the line number, so the edge this waits on never fires.
        public void PauseAtNextLine()
        {
            _stopOnNewLine = true;
        }

        public void SetBreakpoint(int lineNumber, bool on)
        {
            lock (_breakpointLock)
            {
                if (on)
                    _breakpoints.Add(lineNumber);
                else
                    _breakpoints.Remove(lineNumber);
            }
        }

        //Clear every breakpoint, wherever it was set - the window's Clear All must also drop
        //ones typed on lines the listing does not currently show.
        public void ClearBreakpoints()
        {
            lock (_breakpointLock)
                _breakpoints.Clear();
        }

        public bool HasBreakpoint(int lineNumber)
        {
            lock (_breakpointLock)
                return _breakpoints.Contains(lineNumber);
        }

        public int BreakpointCount
        {
            get { lock (_breakpointLock) return _breakpoints.Count; }
        }

        //A snapshot under the lock, so a window reading it never walks a set another thread
        //is mutating. Copying a few dozen ints beats sharing the HashSet for safety.
        public IEnumerable<int> Numbers
        {
            get
            {
                lock (_breakpointLock)
                {
                    var copy = new int[_breakpoints.Count];
                    _breakpoints.CopyTo(copy, 0);
                    return copy;
                }
            }
        }

        public void Dispose()
        {
            Detach();
        }
    }
}