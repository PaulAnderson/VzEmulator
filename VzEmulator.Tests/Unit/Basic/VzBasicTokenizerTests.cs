using System.Collections.Generic;
using System.Linq;
using System.Text;
using Xunit;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Basic
{
    //The tokenizer's contract is the byte layout the VZ kernel itself holds: a
    //chained absolute pointer to the next record, a little-endian line number,
    //keyword tokens, and the zero that closes each line. These tests pin that
    //layout byte for byte using a small hand-made keyword table, so they need
    //no ROM.
    public class VzBasicTokenizerTests
    {
        private const ushort LoadAddress = 0x7AE9;

        private static VzBasicTokenizer TokenizerWith(params (int slot, string word)[] keywords)
        {
            var table = new string[128];
            foreach (var (slot, word) in keywords)
                table[slot] = word;
            return VzBasicTokenizer.BuildFromKeywords(table);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TokenizeLines_SingleLine_WritesTheKernelLineFormat()
        {
            var tokenizer = TokenizerWith((0x22, "PRINT"));   // PRINT -> token 0xA2

            List<string> errors;
            byte[] payload = tokenizer.TokenizeLines(new[] { "10 PRINT 5" }, LoadAddress, out errors);

            Assert.Empty(errors);
            //One record: [next -> the two trailing zeros][10][PRINT][" "]["5"][0]
            Assert.Equal(new byte[]
            {
                0xF1, 0x7A,       // next record at 0x7AE9 + 8
                0x0A, 0x00,       // line number 10, little-endian
                0xA2,             // PRINT
                0x20, 0x35,       // the space and the 5, verbatim
                0x00,             // closes the line
                0x00, 0x00,       // end of program
            }, payload);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TokenizeLines_TwoLines_ChainAbsolutePointers()
        {
            var tokenizer = TokenizerWith((0x22, "PRINT"), (0x0D, "GOTO"));

            List<string> errors;
            byte[] payload = tokenizer.TokenizeLines(
                new[] { "10 PRINT 5", "20 GOTO 10" }, LoadAddress, out errors);

            Assert.Empty(errors);
            Assert.Equal(new byte[]
            {
                0xF1, 0x7A, 0x0A, 0x00, 0xA2, 0x20, 0x35, 0x00,        // 10 PRINT 5, next 0x7AF1
                0xFA, 0x7A, 0x14, 0x00, 0x8D, 0x20, 0x31, 0x30, 0x00,  // 20 GOTO 10, next 0x7AFA
                0x00, 0x00,
            }, payload);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TokenizeLines_Operators_BecomeTheirTokenBytes()
        {
            var tokenizer = TokenizerWith((0x22, "PRINT"));

            List<string> errors;
            byte[] payload = tokenizer.TokenizeLines(
                new[] { "10 PRINT 1+2-3*4/5^6>7=8<9" }, LoadAddress, out errors);

            Assert.Empty(errors);
            var body = payload.Skip(4).Take(19).ToArray();   // 10 operands + 9 operators
            Assert.Equal(new byte[]
            {
                0xA2, 0x20,                       // PRINT, the separating space
                0x31, 0xCD, 0x32,                 // 1 + 2
                0xCE, 0x33,                       // - 3
                0xCF, 0x34,                       // * 4
                0xD0, 0x35,                       // / 5
                0xD1, 0x36,                       // ^ 6
                0xD4, 0x37,                       // > 7
                0xD5, 0x38,                       // = 8
                0xD6, 0x39,                       // < 9
            }, body);
            Assert.Equal(0, payload[payload.Length - 3]);   // line closer
            Assert.Equal(0, payload[payload.Length - 2]);   // end-of-program zeros
            Assert.Equal(0, payload[payload.Length - 1]);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TokenizeLines_LongestKeywordWins()
        {
            var tokenizer = TokenizerWith((0x10, "GO"), (0x11, "GOTO"));

            List<string> errors;
            byte[] payload = tokenizer.TokenizeLines(new[] { "10 GOTO 5" }, LoadAddress, out errors);

            Assert.Empty(errors);
            var body = payload.Skip(4).Take(3).ToArray();
            //One GOTO token (slot 0x11 -> 0x91), not GO plus a leftover "TO".
            Assert.Equal(new byte[] { 0x91, 0x20, 0x35 }, body);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TokenizeLines_AfterRemEverythingIsVerbatim()
        {
            var tokenizer = TokenizerWith((0x13, "REM"), (0x40, "'"));

            List<string> errors;
            byte[] payload = tokenizer.TokenizeLines(new[] { "10 REM don't panic" }, LoadAddress, out errors);

            Assert.Empty(errors);
            var body = payload.Skip(4).Take(13).ToArray();
            Assert.Equal(new byte[]
            {
                0x93,                     // REM (the line was folded to upper case first)
                0x20, 0x44, 0x4F, 0x4E,   // " DON"
                0xC0,                     // the apostrophe, as the table's quote token
                0x54, 0x20, 0x50, 0x41, 0x4E, 0x49, 0x43,  // "T PANIC"
            }, body);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TokenizeLines_StringLiteralIsCopiedVerbatim()
        {
            var tokenizer = TokenizerWith((0x22, "PRINT"));

            List<string> errors;
            byte[] payload = tokenizer.TokenizeLines(
                new[] { "10 PRINT \"HELLO, WORLD\"" }, LoadAddress, out errors);

            Assert.Empty(errors);
            var literal = Encoding.ASCII.GetBytes("\"HELLO, WORLD\"");
            var body = payload.Skip(4).Take(2 + literal.Length).ToArray();
            Assert.Equal(0xA2, body[0]);   // PRINT
            Assert.Equal(0x20, body[1]);   // the separating space
            Assert.Equal(literal, body.Skip(2).ToArray());
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TokenizeLines_ExactlyOneSpaceAfterTheLineNumberIsConsumed()
        {
            var tokenizer = TokenizerWith((0x22, "PRINT"));

            List<string> errors;
            byte[] payload = tokenizer.TokenizeLines(new[] { "10   PRINT" }, LoadAddress, out errors);

            Assert.Empty(errors);
            var body = payload.Skip(4).Take(3).ToArray();
            //Only the first space is the display separator; the other two survive.
            Assert.Equal(new byte[] { 0x20, 0x20, 0xA2 }, body);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TokenizeLines_LeadingSpacesBeforeTheLineNumberAreAllowed()
        {
            var tokenizer = TokenizerWith((0x22, "PRINT"));

            List<string> errors;
            byte[] payload = tokenizer.TokenizeLines(new[] { "   10 PRINT" }, LoadAddress, out errors);

            Assert.Empty(errors);
            Assert.Equal(0x0A, payload[2]);
            Assert.Equal(0xA2, payload[4]);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TokenizeLines_LowercaseIsFoldedToUppercase()
        {
            var tokenizer = TokenizerWith((0x22, "PRINT"));

            List<string> errorsFolded;
            byte[] upper = tokenizer.TokenizeLines(new[] { "10 PRINT 5" }, LoadAddress, out errorsFolded);
            List<string> errorsPlain;
            byte[] lower = tokenizer.TokenizeLines(new[] { "10 print 5" }, LoadAddress, out errorsPlain);

            Assert.Empty(errorsPlain);
            Assert.Equal(upper, lower);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TokenizeLines_LineWithoutANumber_IsSkippedWithAnError()
        {
            var tokenizer = TokenizerWith((0x22, "PRINT"));

            List<string> errors;
            byte[] payload = tokenizer.TokenizeLines(new[] { "PRINT 5" }, LoadAddress, out errors);

            Assert.Single(errors);
            Assert.Equal("Line 1: no line number - skipped: PRINT 5", errors[0]);
            //A program that is nothing but errors is still the two end-of-program
            //bytes, not an empty array the caller might mistake for "no program".
            Assert.Equal(new byte[] { 0x00, 0x00 }, payload);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TokenizeLines_LineNumberAboveTheCeiling_IsSkippedWithAnError()
        {
            var tokenizer = TokenizerWith((0x22, "PRINT"));

            List<string> errors;
            byte[] payload = tokenizer.TokenizeLines(new[] { "64000 PRINT" }, LoadAddress, out errors);

            Assert.Single(errors);
            Assert.Equal("Line 1: line number above 63999 - skipped: 64000 PRINT", errors[0]);
            Assert.Equal(new byte[] { 0x00, 0x00 }, payload);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TokenizeLines_LargestLegalLineNumber_IsAccepted()
        {
            var tokenizer = TokenizerWith((0x22, "PRINT"));

            List<string> errors;
            byte[] payload = tokenizer.TokenizeLines(new[] { "63999 PRINT" }, LoadAddress, out errors);

            Assert.Empty(errors);
            Assert.Equal(0xFF, payload[2]);   // 63999 = 0xF9FF, little-endian
            Assert.Equal(0xF9, payload[3]);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TokenizeLines_ErrorNumbersCountBlankLines()
        {
            var tokenizer = TokenizerWith((0x22, "PRINT"));

            List<string> errors;
            tokenizer.TokenizeLines(new[] { "", "PRINT", "" }, LoadAddress, out errors);

            Assert.Single(errors);
            Assert.StartsWith("Line 2:", errors[0]);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TokenizeLines_BlankLinesAreSkippedQuietly()
        {
            var tokenizer = TokenizerWith((0x22, "PRINT"), (0x0D, "GOTO"));

            List<string> errors;
            byte[] payload = tokenizer.TokenizeLines(
                new[] { "", "10 PRINT 5", "   ", "20 GOTO 10", "" }, LoadAddress, out errors);

            Assert.Empty(errors);
            //Blank lines contribute nothing: the payload is exactly what the same
            //two lines produce with no blanks at all.
            Assert.Equal(new byte[]
            {
                0xF1, 0x7A, 0x0A, 0x00, 0xA2, 0x20, 0x35, 0x00,
                0xFA, 0x7A, 0x14, 0x00, 0x8D, 0x20, 0x31, 0x30, 0x00,
                0x00, 0x00,
            }, payload);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TokenizeLines_NoLinesAtAll_IsAnEmptyProgram()
        {
            var tokenizer = TokenizerWith((0x22, "PRINT"));

            List<string> errors;
            Assert.Empty(tokenizer.TokenizeLines(new string[0], LoadAddress, out errors));
            Assert.Empty(errors);
            Assert.Empty(tokenizer.TokenizeLines(new[] { "", "  " }, LoadAddress, out errors));
            Assert.Empty(errors);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TokenizeLines_LongOffendingTextIsTruncatedInTheError()
        {
            var tokenizer = TokenizerWith((0x22, "PRINT"));

            List<string> errors;
            tokenizer.TokenizeLines(new[] { "X" + new string('Y', 80) }, LoadAddress, out errors);

            Assert.Single(errors);
            Assert.Equal("Line 1: no line number - skipped: X" + new string('Y', 59) + "...", errors[0]);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void BuildFromRomImage_NullRom_UsesTheEmbeddedFallbackVocabulary()
        {
            var tokenizer = VzBasicTokenizer.BuildFromRomImage(null);

            Assert.NotNull(tokenizer);
            List<string> errors;
            byte[] payload = tokenizer.TokenizeLines(new[] { "10 PRINT" }, LoadAddress, out errors);

            Assert.Empty(errors);
            Assert.Equal(0xB2, payload[4]);   // PRINT sits at fallback slot 0x32
        }
    }
}