using Xunit;
using VzEmulator;
using VzEmulator.Assembler;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Assembler
{
    //The built-in assembler's byte emitter: the verified instruction set, plus the
    //abort paths a bad source line must hit instead of emitting garbage.
    public class OpcodeEncoderTests
    {
        private static byte[] Encode(string mnemonic, params string[] operands)
        {
            return OpcodeEncoder.Encode(mnemonic, operands, 0x100, _ => 0, 1, mnemonic);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Encode_SingleByteMnemonics_EmitTheirOpCodes()
        {
            Assert.Equal(new byte[] { 0x00 }, Encode("NOP"));
            Assert.Equal(new byte[] { 0x76 }, Encode("HALT"));
            Assert.Equal(new byte[] { 0xFB }, Encode("EI"));
            Assert.Equal(new byte[] { 0xF3 }, Encode("DI"));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Encode_PrefixMnemonics_EmitTheirOpCodes()
        {
            Assert.Equal(new byte[] { 0xED, 0x4D }, Encode("RETI"));
            Assert.Equal(new byte[] { 0xED, 0x45 }, Encode("RETN"));
            Assert.Equal(new byte[] { 0xD9 }, Encode("EXX"));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Encode_Rst_AcceptsOnlyTheLegalVectors()
        {
            Assert.Equal(new byte[] { 0xC7 }, Encode("RST", "8"));

            var ex = Assert.Throws<FallbackAssembler.AssemblyAbort>(() => Encode("RST", "4"));
            Assert.Contains("RST", ex.Error.Message);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Encode_UnknownMnemonic_Aborts()
        {
            var ex = Assert.Throws<FallbackAssembler.AssemblyAbort>(() => Encode("BOGUS"));
            Assert.Contains("BOGUS", ex.Error.Message);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Encode_MissingOperand_Aborts()
        {
            var ex = Assert.Throws<FallbackAssembler.AssemblyAbort>(() => Encode("PUSH"));
            Assert.Contains("operand", ex.Error.Message);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Encode_JpToImmediateLiteral_WritesALittleEndianAddress()
        {
            Assert.Equal(new byte[] { 0xC3, 0x00, 0x81 }, Encode("JP", "0x8100"));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Encode_JpToSymbol_UsesTheLookup()
        {
            byte[] bytes = OpcodeEncoder.Encode("JP", new[] { "BUF" }, 0x100,
                name => name == "BUF" ? (ushort)0x8100 : (ushort)0, 1, "JP BUF");

            Assert.Equal(new byte[] { 0xC3, 0x00, 0x81 }, bytes);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Encode_RegisterIncDec_UsesTheRegisterTable()
        {
            Assert.Equal(new byte[] { 0x3C }, Encode("INC", "A"));
            Assert.Equal(new byte[] { 0x05 }, Encode("DEC", "B"));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Encode_ExAfAfPrime_EmitsTheSwapPair()
        {
            Assert.Equal(new byte[] { 0x08 }, Encode("EX", "AF", "AF'"));
        }
    }
}