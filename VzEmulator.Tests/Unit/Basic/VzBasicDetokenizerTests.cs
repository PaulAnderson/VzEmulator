using System.Collections.Generic;
using Xunit;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Basic
{
    //The detokenizer walks the same byte layout the tokenizer writes: chained
    //absolute pointers, little-endian line numbers, keyword tokens, zero-closed
    //lines. These tests pin the walk - including its edge cases - and the
    //tokenize/parse round trip, again with no ROM.
    public class VzBasicDetokenizerTests
    {
        [Trait("Category", Categories.Unit)]
        [Fact]
        public void BuildFromRomImage_NullRom_ParsesTheEmbeddedFallbackTable()
        {
            var detokenizer = VzBasicDetokenizer.BuildFromRomImage(null);

            Assert.NotNull(detokenizer);
            Assert.True(detokenizer.KeywordTable.Length >= 96);
            Assert.Equal("END", detokenizer.KeywordTable[0]);
            Assert.Equal("FOR", detokenizer.KeywordTable[1]);
            Assert.Equal("LET", detokenizer.KeywordTable[0x0C]);
            Assert.Equal("GOTO", detokenizer.KeywordTable[0x0D]);
            Assert.Equal("PRINT", detokenizer.KeywordTable[0x32]);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void BuildFromRomImage_UnparseableImage_FallsBackToTheEmbeddedTable()
        {
            var garbage = new byte[0x2000];   // all zeros: nothing sane at the table offset
            var detokenizer = VzBasicDetokenizer.BuildFromRomImage(garbage);

            Assert.NotNull(detokenizer);
            Assert.Equal("END", detokenizer.KeywordTable[0]);
            Assert.Equal("PRINT", detokenizer.KeywordTable[0x32]);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void BuildFromRomImage_SyntheticTable_IsUsedExactlyAsGiven()
        {
            var detokenizer = VzBasicDetokenizer.BuildFromRomImage(SyntheticRom());

            Assert.NotNull(detokenizer);
            Assert.Equal("END", detokenizer.KeywordTable[0]);
            Assert.Equal("FOR", detokenizer.KeywordTable[1]);
            Assert.Equal("LET", detokenizer.KeywordTable[0x0C]);
            Assert.Equal("GOTO", detokenizer.KeywordTable[0x0D]);
            Assert.Equal("PRINT", detokenizer.KeywordTable[0x32]);
            Assert.Equal("REM", detokenizer.KeywordTable[0x40]);
            //A stock "unused" slot parses to its one-character keyword - which is
            //not printable, so it can never masquerade as a real word.
            Assert.Equal("\u0001", detokenizer.KeywordTable[0x05]);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TokenizeThenParse_RoundTripsTheOriginalText()
        {
            var detokenizer = VzBasicDetokenizer.BuildFromRomImage(null);
            var tokenizer = VzBasicTokenizer.BuildFromKeywords(detokenizer.KeywordTable);

            List<string> errors;
            byte[] payload = tokenizer.TokenizeLines(
                new[] { "10 PRINT 5", "20 GOTO 10" }, 0x7AE9, out errors);
            Assert.Empty(errors);

            bool unterminated;
            List<BasicLine> lines = detokenizer.ParseLines(payload, payload.Length, false, out unterminated);

            Assert.False(unterminated);
            Assert.Equal(2, lines.Count);
            Assert.Equal(10, lines[0].LineNumber);
            Assert.Equal("PRINT 5", lines[0].Body);
            Assert.Equal(0x7AF1, lines[0].NextAddress);
            Assert.Equal(20, lines[1].LineNumber);
            Assert.Equal("GOTO 10", lines[1].Body);
            Assert.Equal(0x7AFA, lines[1].NextAddress);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void ParseLines_MidChainFragment_SkipsEverythingBeforeTheFirstWholeLine()
        {
            //Half a record from a previous sector, then a whole line.
            byte[] data = { 0xFF, 0x00, 0x0A, 0x00, 0x0A, 0x00, 0x41, 0x00 };

            bool unterminated;
            List<BasicLine> lines = VzBasicDetokenizer.BuildFromRomImage(null)
                .ParseLines(data, data.Length, true, out unterminated);

            Assert.False(unterminated);
            Assert.Single(lines);
            Assert.Equal(10, lines[0].LineNumber);
            Assert.Equal("A", lines[0].Body);
            Assert.Equal(0x000A, lines[0].NextAddress);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void ParseLines_RunningOutOfBytesMidLine_FlagsTheLastLineUnterminated()
        {
            byte[] data = { 0x0A, 0x00, 0x0A, 0x00, 0x41, 0x42 };   // no closing zero

            bool unterminated;
            List<BasicLine> lines = VzBasicDetokenizer.BuildFromRomImage(null)
                .ParseLines(data, data.Length, false, out unterminated);

            Assert.True(unterminated);
            Assert.Single(lines);
            Assert.Equal("AB", lines[0].Body);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void ParseLines_LineZeroIsALegalLine()
        {
            byte[] data = { 0x00, 0x00, 0x00, 0x00, 0x41, 0x00 };

            bool unterminated;
            List<BasicLine> lines = VzBasicDetokenizer.BuildFromRomImage(null)
                .ParseLines(data, data.Length, false, out unterminated);

            Assert.Single(lines);
            Assert.Equal(0, lines[0].LineNumber);
            Assert.Equal("A", lines[0].Body);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void ParseLines_HeaderPastTheLineCeiling_StopsTheWalk()
        {
            byte[] data = { 0x00, 0x00, 0x00, 0xFA, 0x41, 0x42, 0x00 };   // "line number" 64000

            bool unterminated;
            List<BasicLine> lines = VzBasicDetokenizer.BuildFromRomImage(null)
                .ParseLines(data, data.Length, false, out unterminated);

            Assert.Empty(lines);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void ParseLines_TokenWithoutAWord_RendersAsHex()
        {
            //The synthetic table's unused slots hold the stock 0x81 header, whose
            //one-character keyword is not printable - so token 0x85 (unused slot 5)
            //renders as its hex code instead of guessing a word.
            var detokenizer = VzBasicDetokenizer.BuildFromRomImage(SyntheticRom());
            byte[] data = { 0x00, 0x00, 0x0A, 0x00, 0x85, 0x00 };

            bool unterminated;
            List<BasicLine> lines = detokenizer.ParseLines(data, data.Length, false, out unterminated);

            Assert.Single(lines);
            Assert.Equal("[85]", lines[0].Body);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void ParseLines_StringLiteralRendersEveryByteAsTheCharacterItIs()
        {
            var detokenizer = VzBasicDetokenizer.BuildFromRomImage(null);
            //A string holding a PRINT token and the letter A: inside the quotes no
            //token expansion happens at all.
            byte[] data = { 0x00, 0x00, 0x0A, 0x00, 0x22, 0xB2, 0x41, 0x22, 0x00 };

            bool unterminated;
            List<BasicLine> lines = detokenizer.ParseLines(data, data.Length, false, out unterminated);

            Assert.Single(lines);
            Assert.Equal("\"" + (char)0xB2 + "A\"", lines[0].Body);
        }

        //A ROM-shaped image whose keyword table at 0x1650 holds the stock anchors,
        //REM at slot 0x40, and the stock unused header (0x81) everywhere else.
        private static byte[] SyntheticRom()
        {
            var table = new List<byte>();
            var words = new string[128];
            words[0] = "END";
            words[1] = "FOR";
            words[0x0C] = "LET";
            words[0x0D] = "GOTO";
            words[0x32] = "PRINT";
            words[0x40] = "REM";
            for (int slot = 0; slot < words.Length; slot++)
            {
                var word = words[slot];
                if (word == null)
                {
                    table.Add(0x81);   // the stock unused-slot header
                    continue;
                }
                table.Add((byte)(word[0] | 0x80));
                for (int i = 1; i < word.Length; i++)
                    table.Add((byte)word[i]);
            }
            table.Add(0x00);   // end-of-table marker

            var rom = new byte[0x1650 + table.Count];
            table.CopyTo(0, rom, 0x1650, table.Count);
            return rom;
        }
    }
}