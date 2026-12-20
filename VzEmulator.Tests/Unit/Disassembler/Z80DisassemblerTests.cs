using System.Linq;
using Xunit;
using VzEmulator.Debug;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Disassembler
{
    public class Z80DisassemblerTests
    {
        private static FakeMemoryAccessor MemoryWith(int size, params (int address, byte[] bytes)[] patches)
        {
            var memory = new FakeMemoryAccessor(size);
            foreach (var (address, bytes) in patches)
                memory.SetContents(address, bytes);
            return memory;
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Decode_KnownOpcodes_DecodeWithTheRightMnemonicAndLength()
        {
            var memory = MemoryWith(0x100,
                (0x00, new byte[] { 0x00 }),                 // NOP
                (0x01, new byte[] { 0x76 }),                 // HALT
                (0x02, new byte[] { 0x3E, 0x2A }),           // LD A,2AH
                (0x04, new byte[] { 0xED, 0x4D }),           // RETI
                (0x06, new byte[] { 0xC3, 0x00, 0x81 }),     // JP 8100H
                (0x09, new byte[] { 0xCD, 0x00, 0x81 }));    // CALL 8100H

            var disassembler = new Z80Disassembler(memory);

            var nop = disassembler.Decode(0x00);
            Assert.Equal("NOP", nop.Mnemonic);
            Assert.Equal(1, nop.Length);
            Assert.Equal(DecodedKind.Code, nop.Kind);

            Assert.Equal("HALT", disassembler.Decode(0x01).Mnemonic);
            Assert.Equal("LD", disassembler.Decode(0x02).Mnemonic);
            Assert.Equal(2, disassembler.Decode(0x02).Length);
            Assert.Equal("RETI", disassembler.Decode(0x04).Mnemonic);
            Assert.Equal(2, disassembler.Decode(0x04).Length);
            Assert.Equal("JP", disassembler.Decode(0x06).Mnemonic);
            Assert.Equal("CALL", disassembler.Decode(0x09).Mnemonic);
            Assert.Equal(3, disassembler.Decode(0x09).Length);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Decode_BranchesAndCalls_CarryTheirTarget()
        {
            var memory = MemoryWith(0x100,
                (0x10, new byte[] { 0xCD, 0x00, 0x81 }),   // CALL 8100H
                (0x20, new byte[] { 0xC3, 0x00, 0x81 }),   // JP 8100H
                (0x30, new byte[] { 0x00 }));              // NOP

            var disassembler = new Z80Disassembler(memory);

            var call = disassembler.Decode(0x10);
            Assert.True(call.HasTarget);
            Assert.Equal(0x8100, call.Target);

            var jp = disassembler.Decode(0x20);
            Assert.True(jp.HasTarget);
            Assert.Equal(0x8100, jp.Target);

            Assert.False(disassembler.Decode(0x30).HasTarget);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Text_OfAnInstructionWithoutAnOperand_IsJustTheMnemonic()
        {
            var memory = MemoryWith(0x100, (0x40, new byte[] { 0x00 }));
            var disassembler = new Z80Disassembler(memory);

            Assert.Equal("NOP", disassembler.Text(disassembler.Decode(0x40)));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TargetText_WithoutALabel_ShowsHex_WithALabel_ShowsTheLabel()
        {
            var labels = new AddressLabels();
            var memory = MemoryWith(0x100, (0x10, new byte[] { 0xCD, 0x00, 0x81 }));
            var disassembler = new Z80Disassembler(memory);
            disassembler.UseLabels(labels);

            var line = disassembler.Decode(0x10);
            Assert.Equal("0X8100", disassembler.TargetText(line));
            Assert.Contains("0X8100", disassembler.Text(line));

            labels.SetName(0x8100, "BUFFER");
            Assert.Equal("BUFFER", disassembler.TargetText(line));
            Assert.Contains("BUFFER", disassembler.Text(line));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void NameTarget_GivesACallTargetAGeneratedName()
        {
            var labels = new AddressLabels();
            var memory = MemoryWith(0x100, (0x10, new byte[] { 0xCD, 0x00, 0x81 }));
            var disassembler = new Z80Disassembler(memory);
            disassembler.UseLabels(labels);

            disassembler.NameTarget(disassembler.Decode(0x10));

            Assert.Equal("S8100", labels.NameAt(0x8100));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Disassemble_ContiguousRange_DecodesEveryByte()
        {
            var memory = new FakeMemoryAccessor(0x100);   // all NOPs
            var disassembler = new Z80Disassembler(memory);

            var lines = disassembler.Disassemble(0, 16, 100);   // end is inclusive: 0..16

            Assert.Equal(17, lines.Count);
            Assert.All(lines, line => Assert.Equal("NOP", line.Mnemonic));
            Assert.False(disassembler.StoppedEarly);
            Assert.Equal(0, disassembler.TruncatedAt);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Disassemble_StopsAtTheRowLimit()
        {
            var memory = new FakeMemoryAccessor(0x100);
            var disassembler = new Z80Disassembler(memory);

            var lines = disassembler.Disassemble(0, 64, 4);

            Assert.Equal(4, lines.Count);
            Assert.True(disassembler.StoppedEarly);
            Assert.Equal(4, disassembler.TruncatedAt);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Disassemble_StopsAtTheEndOfMemory()
        {
            var memory = new FakeMemoryAccessor(8);
            var disassembler = new Z80Disassembler(memory);

            var lines = disassembler.Disassemble(0, 64, 100);

            Assert.Equal(8, lines.Count);
            Assert.True(disassembler.StoppedEarly);
            Assert.Equal(8, disassembler.TruncatedAt);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void FindReferences_FindsEveryBranchToTheTarget()
        {
            var memory = MemoryWith(0x100,
                (0x10, new byte[] { 0xCD, 0x00, 0x81 }),   // CALL 8100H
                (0x20, new byte[] { 0xC3, 0x00, 0x81 }),   // JP 8100H
                (0x30, new byte[] { 0x00 }));              // NOP

            var disassembler = new Z80Disassembler(memory);

            var references = disassembler.FindReferences(0x8100);

            Assert.Equal(2, references.Count);
            Assert.Contains(references, reference => reference.Address == 0x10);
            Assert.Contains(references, reference => reference.Address == 0x20);
        }
    }
}