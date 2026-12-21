using System;
using System.IO;
using System.Threading;
using Xunit;
using VzEmulator;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Integration
{
    //The end-to-end path the console mode walks: boot the real ROM headless,
    //capture everything the CPU writes to the screen in write order, and drive
    //input through the same keyboard queue a GUI or a --keys file would use.
    public class HeadlessRunTests
    {
        private const string MainRom = "VZ300.ROM";
        private static readonly TimeSpan BootTimeout = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan OutputTimeout = TimeSpan.FromSeconds(30);

        //The capture pump runs on its own thread and writes while the test reads,
        //so every access to the StringWriter is locked.
        private sealed class LockedScreenWriter : StringWriter
        {
            public override void Write(string value) { lock (this) { base.Write(value); } }
            public override void Write(char value) { lock (this) { base.Write(value); } }
            public override void Write(char[] buffer, int index, int count) { lock (this) { base.Write(buffer, index, count); } }
            public override void Flush() { lock (this) { base.Flush(); } }
            public string Text { get { lock (this) { return ToString(); } } }
            public bool Contains(string needle) { lock (this) { return ToString().Contains(needle); } }
        }

        //A machine booted to the command level with its screen output being captured.
        private sealed class Booted
        {
            public Machine Machine;
            public MachineRunner Runner;
            public ScreenOutputCapturer Capturer;
            public LockedScreenWriter Screen;
        }

        //Boots headless, wires the capturer in before anything can run, releases the
        //CPU, and waits for the command level. Returns null when the ROM is absent so
        //the test skips; fails the test, leaving no loose threads, when the boot
        //itself does not complete.
        private static Booted BootToCommandLevel()
        {
            if (!TestPaths.RomAvailable(MainRom)) return null;   //untracked ROM: skip when absent
            TestPaths.EnsureWorkingDirectory();

            var booted = new Booted();
            booted.Machine = new Machine();
            booted.Runner = new MachineRunner(booted.Machine);
            booted.Capturer = new ScreenOutputCapturer(booted.Machine, timestamps: false, positions: false);
            booted.Capturer.Attach();
            booted.Screen = new LockedScreenWriter();
            booted.Capturer.StartPump(booted.Screen);

            booted.Runner.Start(null, headless: true, TestPaths.RomPath(MainRom));
            booted.Machine.AutoStartCpu = true;
            booted.Runner.UnPause();

            var deadline = DateTime.UtcNow + BootTimeout;
            while (DateTime.UtcNow < deadline)
            {
                if (booted.Machine.Memory.GetWordAtAddress(VzConstants.CurrentBasicLinePtr) == 0xFFFF)
                    return booted;
                Thread.Sleep(15);
            }

            booted.Machine.StopCpuAfterNextInstruction();
            booted.Machine.WaitForCpuStop();
            booted.Capturer.Detach();
            booted.Capturer.StopAndDrain();
            throw new TimeoutException("The ROM did not reach the Basic command level within "
                                       + BootTimeout.TotalSeconds + " seconds.");
        }

        //Stops the machine and closes the capture. Called once per test, from its
        //finally block: StopAndDrain completes the queue, so it must not run twice.
        private static void Finish(Booted booted)
        {
            booted.Machine.StopCpuAfterNextInstruction();
            booted.Machine.WaitForCpuStop();
            booted.Capturer.Detach();
            booted.Capturer.StopAndDrain();
        }

        [Trait("Category", Categories.Integration)]
        [Trait("Category", Categories.Rom)]
        [Fact]
        public void ATypedLine_ReachesTheBASIC_AndItsOutputIsCaptured()
        {
            var booted = BootToCommandLevel();
            if (booted == null) return;

            try
            {
                //The boot banner alone proves the capture pipeline is wired: characters
                //were captured the moment the CPU started writing them.
                Assert.True(booted.Capturer.TextCharsCaptured > 0,
                    "The boot banner should already have been captured.");

                //Everything a user's keystrokes would do, in the order they'd do it.
                //21+21 rather than 6*7: VzKeyTable has no finished mapping for '*'
                //(its own todo marks it), so the ROM never sees it, while '+' is a
                //complete shift mapping the queue path handles.
                booted.Machine.Keyboard.QueueKeys("PRINT 21+21\r");

                var deadline = DateTime.UtcNow + OutputTimeout;
                while (DateTime.UtcNow < deadline && !booted.Screen.Contains("42"))
                    Thread.Sleep(15);

                //21+21 evaluates to 42 - a string neither the banner nor the echo of
                //the typed line between them can produce.
                Assert.True(booted.Screen.Contains("42"),
                    "PRINT 21+21 did not produce its result on the captured screen within "
                    + OutputTimeout.TotalSeconds + " seconds.");
            }
            finally
            {
                Finish(booted);
            }
        }

        [Trait("Category", Categories.Integration)]
        [Trait("Category", Categories.Rom)]
        [Fact]
        public void LoadingAProgramFile_ItsOutputReachesTheCapture()
        {
            var booted = BootToCommandLevel();
            if (booted == null) return;

            try
            {
                var bannerChars = booted.Capturer.TextCharsCaptured;
                Assert.True(bannerChars > 0, "The boot banner should already have been captured.");

                //The same prelude the GUI's run path and HeadlessRunner use: stop the
                //CPU before it touches the run pointers, zero them so the loader's
                //BASIC branch is not taken, load the file - which records its entry
                //address - and go. RunAndKeepRunning because a machine paused behind
                //a snapshot would otherwise freeze the run.
                booted.Machine.StopCpuAfterNextInstruction();
                while (booted.Machine.Cpu.State == CpuState.Running)
                    Thread.Sleep(0);
                booted.Machine.Cpu.Memory[VzConstants.StartBasicProgramPtr] = 0;
                booted.Machine.Cpu.Memory[VzConstants.StartBasicProgramPtr + 1] = 0;
                booted.Machine.Cpu.Memory[VzConstants.UserExecWordPtr] = 0;
                booted.Machine.Cpu.Memory[VzConstants.UserExecWordPtr + 1] = 0;

                var range = booted.Runner.LoadFile(TestPaths.Fixture("SquareNumbers.vz"));
                booted.Runner.RunAndKeepRunning(range.Start);

                //The program prints as it runs; wait for its first characters past the
                //banner. A program that never prints fails here rather than hanging:
                //the stop is unconditional afterwards.
                var deadline = DateTime.UtcNow + OutputTimeout;
                while (DateTime.UtcNow < deadline && booted.Capturer.TextCharsCaptured <= bannerChars)
                    Thread.Sleep(15);

                Assert.True(booted.Capturer.TextCharsCaptured > bannerChars,
                    "The loaded program produced no screen output within "
                    + OutputTimeout.TotalSeconds + " seconds.");
            }
            finally
            {
                Finish(booted);
            }
        }
    }
}