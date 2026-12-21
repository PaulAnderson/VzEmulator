using System.Collections.Generic;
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
            //The writers' target is the value area, not the entry header - writing at
            //Address would clobber the type byte and the name.
            Assert.Equal((ushort)(Area + 3), info.ValueAddress);
            Assert.Equal((ushort)Area, info.EntryAddress);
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
        public void Collect_ResolvesThePointerWords_AndReadsTheAreaTheyPointTo()
        {
            //The live-machine layout: 0x78F9/0x78FD hold pointer words, and the entries
            //live at the address they point to - not at the pointer slots themselves.
            const int Area = 0x100;

            var memory = new FakeMemoryAccessor(0x7A00);
            //Area start 0x100, creation watermark 0x107 - the one integer entry's size.
            memory.SetContents(0x78F9, new byte[] { 0x00, 0x01 });
            memory.SetContents(0x78FD, new byte[] { 0x07, 0x01 });
            memory.SetContents(Area, new byte[] { 0x02, 0x00, (byte)'Z', 0x64, 0x00 });

            var variables = BasicVariableTable.Collect(memory);

            Assert.Single(variables);
            Assert.Equal("Z", variables[0].Name);
            Assert.Equal("100", variables[0].Value);
            Assert.Equal((ushort)Area, variables[0].Address);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Collect_ReturnsEmptyWhenTheWatermarkIsAtOrBelowTheAreaStart()
        {
            var memory = new FakeMemoryAccessor(0x7A00);
            memory.SetContents(0x78F9, new byte[] { 0x40, 0x78 });
            memory.SetContents(0x78FD, new byte[] { 0x40, 0x78 });

            Assert.Empty(BasicVariableTable.Collect(memory));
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

        //---- array entries, laid out as the stock ROM probes showed them ----

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Walk_RealArray_YieldsOneRowPerElement()
        {
            var memory = new FakeMemoryAccessor(0x100);
            //DIM D(2) - the probe's exact header for a 3-element real array, elements
            //1.5, 2 and 3.
            memory.SetContents(Area, new byte[]
            {
                0x04, 0x00, (byte)'D', 0x0F, 0x00, 0x01, 0x03, 0x00,
                0x00, 0x00, 0x40, 0x81, //1.5
                0x00, 0x00, 0x00, 0x82, //2
                0x00, 0x00, 0x40, 0x82  //3
            });

            var variables = BasicVariableTable.Walk(memory, Area, Area + 20);

            Assert.Equal(3, variables.Count);
            Assert.Equal("D(0)", variables[0].DisplayName);
            Assert.Equal("1.5", variables[0].Value);
            Assert.Equal((ushort)(Area + 8), variables[0].Address);
            //Element rows: the value bytes are the element itself, and the header this
            //element belongs to is the entry start.
            Assert.Equal(variables[0].Address, variables[0].ValueAddress);
            Assert.Equal((ushort)Area, variables[0].EntryAddress);
            Assert.Equal("D(1)", variables[1].DisplayName);
            Assert.Equal("2", variables[1].Value);
            Assert.Equal("D(2)", variables[2].DisplayName);
            Assert.Equal("3", variables[2].Value);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Walk_ArrayFollowedByAScalar_ChainsToTheNextEntry()
        {
            var memory = new FakeMemoryAccessor(0x100);
            //The same D(2) array, then a plain integer Z=300 right after its last element.
            memory.SetContents(Area, new byte[]
            {
                0x04, 0x00, (byte)'D', 0x0F, 0x00, 0x01, 0x03, 0x00,
                0x00, 0x00, 0x40, 0x81,
                0x00, 0x00, 0x00, 0x82,
                0x00, 0x00, 0x40, 0x82,
                0x02, 0x00, (byte)'Z', 0x2C, 0x01
            });

            var variables = BasicVariableTable.Walk(memory, Area, Area + 25);

            Assert.Equal(4, variables.Count);
            Assert.Equal("D(2)", variables[2].DisplayName);
            Assert.Equal("Z", variables[3].Name);
            Assert.Equal("300", variables[3].Value);
            Assert.Equal((ushort)(Area + 20), variables[3].Address);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Walk_IntegerArray_DecodesTwoByteElements()
        {
            var memory = new FakeMemoryAccessor(0x100);
            //DIM I%(3) - header 02 00 49, W=0x0B=11, one dimension of size 4; elements
            //11, 222, 3333, 0.
            memory.SetContents(Area, new byte[]
            {
                0x02, 0x00, (byte)'I', 0x0B, 0x00, 0x01, 0x04, 0x00,
                0x0B, 0x00, 0xDE, 0x00, 0x05, 0x0D, 0x00, 0x00
            });

            var variables = BasicVariableTable.Walk(memory, Area, Area + 16);

            Assert.Equal(4, variables.Count);
            Assert.Equal("I%(0)", variables[0].DisplayName);
            Assert.Equal("11", variables[0].Value);
            Assert.Equal("I%(2)", variables[2].DisplayName);
            Assert.Equal("3333", variables[2].Value);
            Assert.Equal((ushort)(Area + 14), variables[3].Address);
            Assert.Equal("0", variables[3].Value);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Walk_StringArray_DecodesDescriptorsIntoProgramText()
        {
            var memory = new FakeMemoryAccessor(0x7B20);
            //DIM A$(2) with the probe's descriptors: the first two point straight into the
            //tokenised program text (0x7B00 and 0x7B0F), the third is unset.
            memory.SetContents(Area, new byte[]
            {
                0x03, 0x00, (byte)'A', 0x0C, 0x00, 0x01, 0x03, 0x00,
                0x02, 0x00, 0x7B,
                0x05, 0x0F, 0x7B,
                0x00, 0x00, 0x00
            });
            memory.SetContents(0x7B00, new byte[] { (byte)'A', (byte)'B', (byte)'C', (byte)'D', (byte)'E' });
            memory.SetContents(0x7B0F, new byte[] { (byte)'C', (byte)'D', (byte)'E', (byte)'F', (byte)'G' });

            var variables = BasicVariableTable.Walk(memory, Area, Area + 17);

            Assert.Equal(3, variables.Count);
            Assert.Equal("A$(0)", variables[0].DisplayName);
            Assert.Equal("AB", variables[0].Value);
            Assert.Equal("A$(1)", variables[1].DisplayName);
            Assert.Equal("CDEFG", variables[1].Value);
            Assert.Equal("A$(2)", variables[2].DisplayName);
            Assert.Equal("", variables[2].Value);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Walk_TwoDimensionalArray_SubscriptsFirstIndexFastest()
        {
            var memory = new FakeMemoryAccessor(0x100);
            //DIM D(2,2) - the probe's 3x3 header (W=0x29=41), elements are powers of two
            //so the slot mapping is legible: element i has b3 = 0x81+i.
            var bytes = new List<byte> { 0x04, 0x00, (byte)'D', 0x29, 0x00, 0x02, 0x03, 0x00, 0x03, 0x00 };
            for (var i = 0; i < 9; i++)
            {
                bytes.Add(0x00);
                bytes.Add(0x00);
                bytes.Add(0x00);
                bytes.Add((byte)(0x81 + i));
            }
            memory.SetContents(Area, bytes.ToArray());

            var variables = BasicVariableTable.Walk(memory, Area, Area + 47);

            Assert.Equal(9, variables.Count);
            Assert.Equal("D(0,0)", variables[0].DisplayName);
            Assert.Equal("1", variables[0].Value);
            Assert.Equal("D(1,0)", variables[1].DisplayName); //first index fastest
            Assert.Equal("2", variables[1].Value);
            Assert.Equal("D(0,1)", variables[3].DisplayName);
            Assert.Equal("8", variables[3].Value); //slot 3 of the first-index-fastest layout
            Assert.Equal("D(2,2)", variables[8].DisplayName);
            Assert.Equal("256", variables[8].Value);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Walk_IntegerScalarWhoseNeighbourLooksLikeAHeader_StaysAScalar()
        {
            var memory = new FakeMemoryAccessor(0x100);
            //A=50 (integer) immediately followed by B=0 (real). Read as an array header,
            //A's dimension count would be B's type byte (4) - the W check and the size
            //words must reject it so A decodes as the scalar it is.
            memory.SetContents(Area, new byte[]
            {
                0x02, 0x00, (byte)'A', 0x32, 0x00,
                0x04, 0x00, (byte)'B', 0x00, 0x00, 0x00, 0x00
            });

            var variables = BasicVariableTable.Walk(memory, Area, Area + 12);

            Assert.Equal(2, variables.Count);
            Assert.Equal("A%", variables[0].DisplayName);
            Assert.Equal("50", variables[0].Value);
            Assert.Equal("B", variables[1].Name);
            Assert.Equal("0", variables[1].Value);
        }

        //---- the edit writers ----

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TrySetReal_RoundTripsThroughTheEncoder()
        {
            foreach (var value in new[] { 1.5, -1.5, 2.0, 11.0, 22.0, 33.0, 0.001, 100.0, -0.5, 65535.0 })
            {
                var memory = new FakeMemoryAccessor(0x100);
                Assert.True(BasicVariableTable.TrySetReal(memory, Area, value), value.ToString());
                Assert.Equal(value, BasicVariableTable.DecodeReal(memory, Area), 9);
            }
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TrySetReal_EncodesTheProbeValuesByteForByte()
        {
            var memory = new FakeMemoryAccessor(0x100);
            Assert.True(BasicVariableTable.TrySetReal(memory, Area, 1.5));
            Assert.Equal(0x40, memory[Area + 2]); //fraction half
            Assert.Equal(0x81, memory[Area + 3]); //2^0

            Assert.True(BasicVariableTable.TrySetReal(memory, Area + 4, -1.5));
            Assert.Equal(0xC0, memory[Area + 6]); //sign bit set

            Assert.True(BasicVariableTable.TrySetReal(memory, Area + 8, 0));
            Assert.Equal(0, memory[Area + 8]);
            Assert.Equal(0, memory[Area + 11]); //zero is the all-zero special case

            //256 = 2^8: the fraction rolls to zero and the exponent carries up.
            Assert.True(BasicVariableTable.TrySetReal(memory, Area + 12, 256));
            Assert.Equal(0x89, memory[Area + 15]);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TrySetReal_RejectsValuesWithoutAnExponent()
        {
            var memory = new FakeMemoryAccessor(0x100);
            Assert.False(BasicVariableTable.TrySetReal(memory, Area, 1e300)); //past 2^127
            Assert.False(BasicVariableTable.TrySetReal(memory, Area, 1e-40));  //below 2^-126
            Assert.False(BasicVariableTable.TrySetReal(memory, Area, double.NaN));
            Assert.False(BasicVariableTable.TrySetReal(memory, Area, double.PositiveInfinity));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TrySetInteger_WritesLittleEndianBytes()
        {
            var memory = new FakeMemoryAccessor(0x100);
            Assert.True(BasicVariableTable.TrySetInteger(memory, Area, 300));
            Assert.Equal(0x2C, memory[Area]);
            Assert.Equal(0x01, memory[Area + 1]);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TrySetString_WritesFreeMemoryAndUpdatesTheLength()
        {
            var memory = new FakeMemoryAccessor(0x100);
            //Descriptor at Area: length 5, data pointer 0x0080 - free RAM, room for 5.
            memory.SetContents(Area, new byte[] { 0x05, 0x80, 0x00 });
            memory.SetContents(0x80, new byte[] { 0x41, 0x42, 0x43, 0x44, 0x45 });

            Assert.True(BasicVariableTable.TrySetString(memory, Area, 0x78A4, 0x78F9, "XYZ"));

            Assert.Equal(3, memory[Area]); //the length byte governs
            Assert.Equal((byte)'X', memory[0x80]);
            Assert.Equal((byte)'Y', memory[0x81]);
            Assert.Equal((byte)'Z', memory[0x82]);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TrySetString_RefusesProgramTextAndOversizedWrites()
        {
            var memory = new FakeMemoryAccessor(0x100);
            //Program text spans 0x10..0x7F in this test; a literal in it is shared with
            //the program and must not be edited.
            memory.SetContents(Area, new byte[] { 0x05, 0x20, 0x00 }); //pointer 0x20, inside the text
            Assert.False(BasicVariableTable.TrySetString(memory, Area, 0x10, 0x7F, "abc"));

            //Free memory, but longer than the old string had room for.
            memory.SetContents(Area, new byte[] { 0x02, 0x80, 0x00 });
            Assert.False(BasicVariableTable.TrySetString(memory, Area, 0x10, 0x7F, "abcdef"));

            //Unset descriptor: no data area at all.
            memory.SetContents(Area + 8, new byte[] { 0x00, 0x00, 0x00 });
            Assert.False(BasicVariableTable.TrySetString(memory, Area + 8, 0x10, 0x7F, "x"));
        }
    }
}