using Xunit;
using VzEmulator;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit
{
    //The console front end's argument parser: every flag, the value rules that
    //go with it, and the exact UsageException messages that stand in for a help
    //page. Option matching is case-insensitive throughout.
    public class HeadlessOptionsTests
    {
        [Trait("Category", Categories.Unit)]
        [Fact]
        public void NoArguments_ProducesDefaults()
        {
            var options = HeadlessOptions.Parse(new string[0]);

            Assert.False(options.ConsoleMode);
            Assert.Null(options.Program);
            Assert.Null(options.Rom);
            Assert.Null(options.Disk);
            Assert.Null(options.Keys);
            Assert.Null(options.Out);
            Assert.False(options.Interactive);
            Assert.False(options.Timestamps);
            Assert.False(options.Positions);
            Assert.True(options.ExitCmdLevel);
            Assert.Equal(0, options.Cycles);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TheConsoleFlag_TurnsOnConsoleMode()
        {
            Assert.True(HeadlessOptions.Parse(new[] { "--console" }).ConsoleMode);
            Assert.True(HeadlessOptions.Parse(new[] { "--CONSOLE" }).ConsoleMode);   //case-insensitive
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Headless_IsRecognised_ButDoesNotTurnOnConsoleMode()
        {
            //--headless exists for compatibility; only --console flips the flag.
            Assert.False(HeadlessOptions.Parse(new[] { "--headless" }).ConsoleMode);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Help_RaisesTheUsageText()
        {
            foreach (var flag in new[] { "--help", "-h" })
            {
                var exception = Assert.Throws<UsageException>(() => HeadlessOptions.Parse(new[] { flag }));
                Assert.True(exception.IsHelp);
                Assert.Equal(HeadlessOptions.UsageText, exception.Message);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void ValueOptions_StoreTheirValue_AndTurnOnConsoleMode()
        {
            var options = HeadlessOptions.Parse(new[]
            {
                "--rom", "vz.rom", "--disk", "test.dsk", "--keys", "keys.txt", "--out", "screen.txt"
            });

            Assert.Equal("vz.rom", options.Rom);
            Assert.Equal("test.dsk", options.Disk);
            Assert.Equal("keys.txt", options.Keys);
            Assert.Equal("screen.txt", options.Out);
            Assert.True(options.ConsoleMode);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void AFlagWithNoValueAfterIt_Throws()
        {
            var exception = Assert.Throws<UsageException>(() =>
                HeadlessOptions.Parse(new[] { "--console", "--rom" }));

            Assert.Equal("--rom needs a value", exception.Message);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Clock_MustBeBetweenZeroAndAHundredMegahertz()
        {
            Assert.Equal(20, HeadlessOptions.Parse(new[] { "--clock", "20" }).ClockMhz);
            Assert.Equal(100, HeadlessOptions.Parse(new[] { "--clock", "100" }).ClockMhz);   //top edge

            foreach (var bad in new[] { "0", "101", "-5" })
            {
                var exception = Assert.Throws<UsageException>(() => HeadlessOptions.Parse(new[] { "--clock", bad }));
                Assert.Contains(bad, exception.Message);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Cycles_MustBePositive()
        {
            Assert.Equal(500, HeadlessOptions.Parse(new[] { "--cycles", "500" }).Cycles);

            var exception = Assert.Throws<UsageException>(() => HeadlessOptions.Parse(new[] { "--cycles", "0" }));
            Assert.Contains("--cycles", exception.Message);

            Assert.Throws<UsageException>(() => HeadlessOptions.Parse(new[] { "--cycles", "abc" }));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Timeout_MustBePositive_AndClampsToTheIntRange()
        {
            Assert.Equal(5000, HeadlessOptions.Parse(new[] { "--timeout", "5000" }).TimeoutMs);
            Assert.Throws<UsageException>(() => HeadlessOptions.Parse(new[] { "--timeout", "-1" }));
            //A value past int.MaxValue is clamped rather than rejected.
            Assert.Equal(int.MaxValue, HeadlessOptions.Parse(new[] { "--timeout", "99999999999" }).TimeoutMs);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void ExitCmdLevel_CanBeTurnedOffAndBackOn()
        {
            Assert.True(HeadlessOptions.Parse(new[] { "--exit-cmdlevel" }).ExitCmdLevel);
            Assert.False(HeadlessOptions.Parse(new[] { "--no-exit-cmdlevel" }).ExitCmdLevel);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void AnUnknownOption_Throws()
        {
            var exception = Assert.Throws<UsageException>(() => HeadlessOptions.Parse(new[] { "--bogus" }));
            Assert.Equal("Unknown option: --bogus", exception.Message);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void PositionalArguments_AreTheProgramFile_AndOnlyOneIsAllowed()
        {
            Assert.Equal("myprog.vz", HeadlessOptions.Parse(new[] { "myprog.vz" }).Program);

            var exception = Assert.Throws<UsageException>(() =>
                HeadlessOptions.Parse(new[] { "one.vz", "two.vz" }));
            Assert.Contains("Only one program file", exception.Message);
        }
    }
}