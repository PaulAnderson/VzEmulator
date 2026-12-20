using Xunit;
using VzEmulator.Peripherals;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Peripherals
{
    //The printer accumulates bytes written to its port and flushes them as one
    //line whenever a carriage return arrives. Everything else is deliberately
    //dormant: no memory window, no reads back.
    public class PrinterTests
    {
        private static IPeripheral Port(Printer printer) { return printer; }
        private static IPrinterOutput Output(Printer printer) { return printer; }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void CarriageReturn_PrintsTheLine_AndRaisesTheEvent()
        {
            var printer = new Printer();
            var port = Port(printer);
            var linesPrinted = 0;
            printer.LinePrinted += (sender, args) => linesPrinted++;

            foreach (var character in "HELLO")
                port.HandlePortWrite(0x0E, (byte)character);
            port.HandlePortWrite(0x0E, (byte)'\r');

            Assert.Equal(new[] { "HELLO" }, Output(printer).PrintedLines);
            Assert.Equal(1, linesPrinted);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void CharactersAccumulate_OnlyTheCarriageReturnFlushes()
        {
            var printer = new Printer();
            var port = Port(printer);
            var linesPrinted = 0;
            printer.LinePrinted += (sender, args) => linesPrinted++;

            port.HandlePortWrite(0x0E, (byte)'A');
            port.HandlePortWrite(0x0E, (byte)'B');

            Assert.Empty(Output(printer).PrintedLines);
            Assert.Equal(0, linesPrinted);

            port.HandlePortWrite(0x0E, (byte)'\r');
            Assert.Equal(new[] { "AB" }, Output(printer).PrintedLines);
            Assert.Equal(1, linesPrinted);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void LineFeed_IsIgnored_AndDoesNotStartALine()
        {
            var printer = new Printer();
            var port = Port(printer);

            port.HandlePortWrite(0x0E, (byte)'A');
            port.HandlePortWrite(0x0E, (byte)'\n');
            port.HandlePortWrite(0x0E, (byte)'B');
            port.HandlePortWrite(0x0E, (byte)'\r');

            //The line feed contributes nothing; the two letters share one line.
            Assert.Equal(new[] { "AB" }, Output(printer).PrintedLines);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void SeveralCarriageReturns_PrintSeveralLines()
        {
            var printer = new Printer();
            var port = Port(printer);
            var linesPrinted = 0;
            printer.LinePrinted += (sender, args) => linesPrinted++;

            foreach (var character in "ONE\rTWO\r")
                port.HandlePortWrite(0x0E, (byte)character);

            Assert.Equal(new[] { "ONE", "TWO" }, Output(printer).PrintedLines);
            Assert.Equal(2, linesPrinted);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void ThePrinter_ClaimsItsPort_AndNoMemoryWindow()
        {
            var printer = new Printer();
            var port = Port(printer);

            Assert.Equal(0x0E, port.PortRange.Item1);
            Assert.Equal(0x0E, port.PortRange.Item2);
            Assert.Null(port.MemoryRange);
            Assert.Null(port.HandlePortRead(0x0E));
            Assert.Null(port.HandleMemoryRead(0x0E));
            Assert.False(port.HandleMemoryWrite(0x0E, 0x55));

            port.Reset();   //nothing to restore, and nothing breaks
        }
    }
}