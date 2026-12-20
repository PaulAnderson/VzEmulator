using Xunit;
using VzEmulator.Debug;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Debugger
{
    public class BasicVariableTableTests
    {
        private const int Area = 0x10;

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Walk_IntegerVariable_DecodesItsValue()
        {
            var memory = new FakeMemoryAccessor(0x100);
            memory.SetContents(Area, new byte[] { 0x02, 0x00, (byte)'A', 0x2A, 0x00 });

            var variables = BasicVariableTable.Walk(memory, Area, Area + 5);

            Assert.Single(variables);
            var info = variables[0];
            Assert.Equal("A", info.Name);
            Assert.Equal('I', info.Type);
            Assert.Equal("42", info.Value);
            Assert.Equal("A%", info.DisplayName);
            Assert.Equal((ushort)Area, info.Address);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Walk_IntegerVariable_DecodesNegativeValues()
        {
            var memory = new FakeMemoryAccessor(0x100);
            memory.SetContents(Area, new byte[] { 0x02, 0x00, (byte)'B', 0xFE, 0xFF });

            var variables = BasicVariableTable.Walk(memory, Area, Area + 5);

            Assert.Single(variables);
            Assert.Equal("-2", variables[0].Value);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Walk_StringVariable_DecodesItsBytes()
        {
            var memory = new FakeMemoryAccessor(0x100);
            //Descriptor at Area: string, length 3, pointer 0x0030.
            memory.SetContents(Area, new byte[] { 0x03, 0x00, (byte)'B', 0x03, 0x30, 0x00 });
            memory.SetContents(0x30, new byte[] { (byte)'A', (byte)'B', (byte)'C' });

            var variables = BasicVariableTable.Walk(memory, Area, Area + 6);

            Assert.Single(variables);
            Assert.Equal("B", variables[0].Name);
            Assert.Equal('S', variables[0].Type);
            Assert.Equal("ABC", variables[0].Value);
            Assert.Equal("B$", variables[0].DisplayName);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Walk_RealVariable_DecodesItsExponentForm()
        {
            var memory = new FakeMemoryAccessor(0x100);
            //1.5: fraction byte 0x40 (0.5 of 2^0), exponent byte 0x81 (2^0).
            memory.SetContents(Area, new byte[] { 0x04, 0x00, (byte)'C', 0x00, 0x00, 0x40, 0x81 });

            var variables = BasicVariableTable.Walk(memory, Area, Area + 7);

            Assert.Single(variables);
            Assert.Equal('R', variables[0].Type);
            Assert.Equal("1.5", variables[0].Value);
            Assert.Equal("C", variables[0].DisplayName);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Walk_EntryWithAnUnknownTypeByte_StopsTheWalk()
        {
            var memory = new FakeMemoryAccessor(0x100);
            memory.SetContents(Area, new byte[] { 0x01, 0x00, (byte)'A', 0x00, 0x00 });

            Assert.Empty(BasicVariableTable.Walk(memory, Area, Area + 5));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Walk_EntryWithALostBoundary_StopsTheWalk()
        {
            var memory = new FakeMemoryAccessor(0x100);
            memory.SetContents(Area, new byte[] { 0x02, 0x01, (byte)'A', 0x00, 0x00 });   // entry[1] must be 0

            Assert.Empty(BasicVariableTable.Walk(memory, Area, Area + 5));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Walk_EntryWithANameOutsideTheLetters_StopsTheWalk()
        {
            var memory = new FakeMemoryAccessor(0x100);
            memory.SetContents(Area, new byte[] { 0x02, 0x00, (byte)'a', 0x00, 0x00 });   // lower case is not a BASIC name

            Assert.Empty(BasicVariableTable.Walk(memory, Area, Area + 5));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Walk_StopsAtTheEntryCap()
        {
            const int entries = 600;
            var memory = new FakeMemoryAccessor(entries * 5 + 16);
            for (int i = 0; i < entries; i++)
                memory.SetContents(i * 5, new byte[] { 0x02, 0x00, (byte)('A' + (i % 26)), 0x00, 0x00 });

            var variables = BasicVariableTable.Walk(memory, 0, entries * 5);

            Assert.Equal(BasicVariableTable.MaxEntries, variables.Count);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void DecodeRealBytes_DecodesTheStockExponentForm()
        {
            Assert.Equal(0.0, VzEmulator.Debug.BasicVariableTable.DecodeRealBytes(0, 0, 0, 0));
            Assert.Equal(1.5, VzEmulator.Debug.BasicVariableTable.DecodeRealBytes(0, 0, 0x40, 0x81));
            Assert.Equal(-1.5, VzEmulator.Debug.BasicVariableTable.DecodeRealBytes(0, 0, 0xC0, 0x81));
            Assert.Equal(2.0, VzEmulator.Debug.BasicVariableTable.DecodeRealBytes(0, 0, 0x00, 0x82));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void FormatRealValue_FormsTheShortestFaithfulText()
        {
            Assert.Equal("0", VzEmulator.Debug.BasicVariableTable.FormatRealValue(0));
            Assert.Equal("1.5", VzEmulator.Debug.BasicVariableTable.FormatRealValue(1.5));
            Assert.Equal("2", VzEmulator.Debug.BasicVariableTable.FormatRealValue(2.0));
            Assert.Equal("100", VzEmulator.Debug.BasicVariableTable.FormatRealValue(100.0));
            Assert.Equal("-3.25", VzEmulator.Debug.BasicVariableTable.FormatRealValue(-3.25));
            //The 23-bit fraction stores 0.001 as 0.0009999999310821295; the text must
            //snap back to what was meant, not show the noise.
            Assert.Equal("0.001", VzEmulator.Debug.BasicVariableTable.FormatRealValue(0.0009999999310821295));
        }
    }
}