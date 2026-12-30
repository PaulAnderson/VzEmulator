using System.Collections.Generic;
using VzEmulator.Debug;
using VzEmulator.Tests.Support;
using Xunit;

namespace VzEmulator.Tests.Unit.Debugger
{
    //The stop decisions the debugger window hands to the controller. The pause button is
    //the interesting one: it arms a stop at the next line boundary rather than at a line
    //number, so the tests here are about *which* future line change halts and which do not.
    public class BasicDebuggerControllerTests
    {
        private const ushort LineNumberPointer = BasicSysVars.CurrentBasicLineNumber;

        private readonly FakeMemoryAccessor _memory = new FakeMemoryAccessor(0x10000);
        private readonly FakeCpu _cpu;
        private readonly BasicDebuggerController _controller;
        private readonly List<int> _halted = new List<int>();

        private int _resumes;

        public BasicDebuggerControllerTests()
        {
            _cpu = new FakeCpu(_memory);
            _controller = new BasicDebuggerController(_cpu, _memory, () => _resumes++);
            _controller.Halted += () => _halted.Add((int)_controller.CurrentLine);
        }

        //The interpreter writes the line number before executing the line, so moving it is
        //how a test says "the interpreter has started a new line".
        private void EnterLine(int lineNumber)
        {
            _memory[(int)LineNumberPointer] = (byte)(lineNumber & 0xFF);
            _memory[(int)LineNumberPointer + 1] = (byte)(lineNumber >> 8);
            _cpu.RaiseBeforeInstruction();
        }

        //Attach with the interpreter already inside a line, which is what Attach() reads
        //and compares against: the pointer is written directly, with no event, because
        //attaching is not entering a line.
        private void AttachOnLine(int lineNumber)
        {
            _memory[(int)LineNumberPointer] = (byte)(lineNumber & 0xFF);
            _memory[(int)LineNumberPointer + 1] = (byte)(lineNumber >> 8);
            _controller.Attach();
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void PauseAtNextLine_HaltsOnTheNextLineChange()
        {
            AttachOnLine(10);

            _controller.PauseAtNextLine();
            EnterLine(20);

            Assert.Equal(1, _cpu.PauseCalls);
            Assert.Equal(new[] { 20 }, _halted);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void PauseAtNextLine_DoesNotPauseTheCpuOrResumeIt()
        {
            AttachOnLine(10);

            //Arming is not stopping and not resuming: the window leaves the machine running
            //so it can reach the boundary the stop is waiting for.
            _controller.PauseAtNextLine();

            Assert.Equal(0, _cpu.PauseCalls);
            Assert.Equal(0, _resumes);
            Assert.Empty(_halted);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void PauseAtNextLine_WaitsForAChangeRatherThanForAnInstruction()
        {
            AttachOnLine(10);

            _controller.PauseAtNextLine();
            _cpu.RaiseBeforeInstruction(); //still line 10
            _cpu.RaiseBeforeInstruction();

            Assert.Equal(0, _cpu.PauseCalls);
            Assert.Empty(_halted);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Continue_ClearsThePause()
        {
            AttachOnLine(10);
            _controller.PauseAtNextLine();

            _controller.Continue();
            EnterLine(20);

            Assert.Equal(1, _resumes);
            Assert.Equal(0, _cpu.PauseCalls);
            Assert.Empty(_halted);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Run_ClearsThePause()
        {
            AttachOnLine(10);
            _controller.PauseAtNextLine();

            _controller.Run();
            EnterLine(20);

            Assert.Equal(1, _resumes);
            Assert.Equal(0, _cpu.PauseCalls);
            Assert.Empty(_halted);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void StepLine_HaltsOnTheNextLineChange()
        {
            AttachOnLine(10);

            _controller.StepLine();
            EnterLine(20);

            Assert.Equal(1, _resumes);
            Assert.Equal(1, _cpu.PauseCalls);
            Assert.Equal(new[] { 20 }, _halted);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Step_AfterAPauseStillWalksOneLineAtATime()
        {
            AttachOnLine(10);
            _controller.PauseAtNextLine();

            //The pause's own stop has not fired yet, so the user presses Step instead: the
            //pending flag is the same one, and a step should still stop at the next line.
            _controller.StepLine();
            EnterLine(20);

            Assert.Equal(new[] { 20 }, _halted);

            _controller.Continue();
            EnterLine(30);
            Assert.Equal(new[] { 20 }, _halted); //Continue took over and cleared it
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Attach_IsIdempotent()
        {
            AttachOnLine(10);
            _controller.Attach();

            _controller.PauseAtNextLine();
            EnterLine(20);

            //A second subscription would raise Halted twice for one line change.
            Assert.Single(_halted);
        }
    }
}