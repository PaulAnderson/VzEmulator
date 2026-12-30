using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Xunit;
using VzEmulator;
using VzEmulator.Tests.Support;
using VzEmulator.Debug;

namespace VzEmulator.Tests.Unit.Debugger
{
    /// <summary>
    /// Unit tests for the MemorySearch utility class, verifying parsing, scanning,
    /// context generation, and navigation logic using a FakeMemoryAccessor.
    /// </summary>
    public class MemorySearchTests
    {
        private FakeMemoryAccessor _memory;

        public MemorySearchTests()
        {
            // Create a fresh, mutable memory accessor for each test. The default size is large
            // enough that the context-width tests are not themselves the thing being clamped.
            _memory = new FakeMemoryAccessor(1024 * 1024);
        }

        // =========================================================================
        // PARSING TESTS
        // =========================================================================

        [Theory]
        [Trait("Category", Categories.Unit)]
        [InlineData("hello", false)]
        [InlineData("HELLO", false)]
        [InlineData("hello world", false)]
        public void Parsing_ValidAsciiTerm_ReturnsCorrectPattern(string term, bool hexMode)
        {
            bool success;
            byte[] pattern;
            string error;

            success = MemorySearch.TryParseTerm(term, hexMode, out pattern, out error);
            Assert.True(success);
            Assert.Equal(Encoding.ASCII.GetBytes(term), pattern);
            Assert.Null(error);
        }

        [Fact]
        [Trait("Category", Categories.Unit)]
        public void Parsing_TextMode_RejectsNonAsciiCharacters()
        {
            bool success;
            byte[] pattern;
            string error;

            // Search for 'café' (é > 0x7F)
            success = MemorySearch.TryParseTerm("café", false, out pattern, out error);
            Assert.False(success);
            Assert.NotNull(error);
            Assert.Contains("not a searchable character", error);
        }

        [Theory]
        [Trait("Category", Categories.Unit)]
        [InlineData("00 11 22", new byte[] { 0x00, 0x11, 0x22 })]  // Spaces are separators
        [InlineData("001122", new byte[] { 0x00, 0x11, 0x22 })]    // Same series without spaces
        [InlineData("F", new byte[] { 0x0F })]                     // Single digit pads to 0F
        [InlineData("123", new byte[] { 0x12, 0x03 })]             // Odd count: 12, then 3 padded to 03
        [InlineData("0A0F", new byte[] { 0x0A, 0x0F })]
        [InlineData("A B C", new byte[] { 0xAB, 0x0C })]             // Spaces are dropped first, so ABC is odd and pads to AB 0C
        public void Parsing_ValidHexSeries_ReturnsCorrectPattern(string term, byte[] expected)
        {
            bool success;
            byte[] pattern;
            string error;

            success = MemorySearch.TryParseTerm(term, true, out pattern, out error);
            Assert.True(success);
            Assert.Equal(expected, pattern);
        }

        [Fact]
        [Trait("Category", Categories.Unit)]
        public void Parsing_InvalidHexCharacters_Fails()
        {
            bool success;
            byte[] pattern;
            string error;

            // 'G' is not hex
            success = MemorySearch.TryParseTerm("00 G0", true, out pattern, out error);
            Assert.False(success);
            Assert.NotNull(error);
            Assert.Contains("not a hex digit", error);
            Assert.Null(pattern);
        }

        [Fact]
        [Trait("Category", Categories.Unit)]
        public void Parsing_MissingHexValue_Fails()
        {
            bool success;
            byte[] pattern;
            string error;

            // "0x" without content
            success = MemorySearch.TryParseTerm("0x", true, out pattern, out error);
            Assert.False(success);
            Assert.NotNull(error);
            Assert.Contains("No hex digits", error);
        }

        [Theory]
        [Trait("Category", Categories.Unit)]
        [InlineData("0x4142", false)] // Prefix wins
        [InlineData("4142", true)]
        public void Parsing_HexPrefixWins_RegardlessOfHexMode(string term, bool hexMode)
        {
            bool success;
            byte[] pattern;
            string error;

            success = MemorySearch.TryParseTerm(term, hexMode, out pattern, out error);
            Assert.True(success);
            Assert.Equal(new byte[] { 0x41, 0x42 }, pattern);
        }


        // =========================================================================
        // SCANNING TESTS
        // =========================================================================

        [Fact]
        [Trait("Category", Categories.Unit)]
        public void Scanning_SingleBytePattern_FindsEveryOccurrence()
        {
            // Fill memory with 'A' (0x41)
            byte[] content = new byte[50];
            Array.Fill(content, (byte)0x41);
            _memory = new FakeMemoryAccessor(content);

            byte[] pattern = Encoding.ASCII.GetBytes("A");
            var hits = MemorySearch.FindMatches(_memory, pattern);

            Assert.Equal(50, hits.Count);
        }

        [Fact]
        [Trait("Category", Categories.Unit)]
        public void Scanning_OverlappingPattern_ReportsAllHits()
        {
            // Create a pattern "AAA" (3 bytes)
            byte[] pattern = { 0x41, 0x41, 0x41 };
            // Fill memory with "AAAAA" (5 bytes)
            byte[] contents = { 0x41, 0x41, 0x41, 0x41, 0x41 };
            _memory = new FakeMemoryAccessor(contents);

            var hits = MemorySearch.FindMatches(_memory, pattern);

            // "AAA" starts at address 0, 1, and 2.
            Assert.Equal(3, hits.Count);
            Assert.Contains(0, hits);
            Assert.Contains(1, hits);
            Assert.Contains(2, hits);
        }

        [Fact]
        [Trait("Category", Categories.Unit)]
        public void Scanning_PatternStraddlingChunkBoundary_FindsOnce()
        {
            // Simulate the chunk boundary seam at 65535 (0xFFFF)
            int chunkStart = MemorySearch.ScanChunkSize - 1;
            byte[] pattern = { 0xDE, 0xAD, 0xBE, 0xEF }; // 4 bytes
            int patternLength = pattern.Length;

            // Total memory size: 65536 + 4 = 65540
            byte[] content = new byte[65540];

            // Setup before boundary: all AA
            for (int i = 0; i < chunkStart; i++)
            {
                content[i] = 0xAA;
            }
            // Setup across boundary: ...EF | DE AD BE EF...
            content[chunkStart] = 0xEF; // End of Chunk 1
            content[chunkStart + 1] = 0xDE;
            content[chunkStart + 2] = 0xAD;
            content[chunkStart + 3] = 0xBE;
            content[chunkStart + 4] = 0xEF; // End of match in Chunk 2

            _memory = new FakeMemoryAccessor(content);

            var hits = MemorySearch.FindMatches(_memory, pattern);

            // Expect exactly one hit starting at address chunkStart + 1
            Assert.Single(hits);
            Assert.Equal(chunkStart + 1, hits[0]);
        }

        [Fact]
        [Trait("Category", Categories.Unit)]
        public void Scanning_PatternLargerThanMemory_ReturnsEmptyList()
        {
            // Memory size 100, pattern length 101
            _memory = new FakeMemoryAccessor(100);
            byte[] pattern = new byte[101];

            var hits = MemorySearch.FindMatches(_memory, pattern);
            Assert.Empty(hits);
        }

        // =========================================================================
        // CONTEXT & NAVIGATION TESTS
        // =========================================================================

        [Fact]
        [Trait("Category", Categories.Unit)]
        public void DescribeHit_AtAddressZero_HandlesClamping()
        {
            byte[] pattern = Encoding.ASCII.GetBytes("A");
            int address = 0;
            // Set minimal data so context bytes aren't all 0x00
            _memory[0] = 0xAA;
            _memory[1] = 0xBB;
            _memory[2] = 0xCC;

            string result = MemorySearch.DescribeHit(_memory, address, pattern);

            // Address width 4 (0000). Context size 8 bytes. Match length 1.
            // 0x0000  [AA] BB CC 00 00 00 00 00
            Assert.StartsWith("0000  [AA] ", result);
            Assert.Contains("BB CC 00 00 00 00 00", result);
        }

        [Fact]
        [Trait("Category", Categories.Unit)]
        public void DescribeHit_AtEndofMemory_HandlesClamping()
        {
            // Memory that ends four bytes after the hit: the context after the match is truncated
            // at the end of memory, and nothing is invented past it.
            _memory = new FakeMemoryAccessor(16);
            int address = 11;
            byte[] pattern = Encoding.ASCII.GetBytes("A"); // length 1

            _memory[address] = 0xCC; // The hit byte

            string result = MemorySearch.DescribeHit(_memory, address, pattern);

            // Address width 4 (000B). from = 3, to = min(16, 11 + 1 + 8) = 16: eight bytes before,
            // the match, four after - not the full eight the context width would otherwise give.
            Assert.Equal("000B  00 00 00 00 00 00 00 00 [CC] 00 00 00 00", result);
        }

        [Fact]
        [Trait("Category", Categories.Unit)]
        public void Navigation_FirstHitAtOrAfter_Works()
        {
            // Set hits at 10, 20, 30
            var hits = new List<int> { 10, 20, 30 };

            // Test finding the first hit > 20
            Assert.Equal(30, MemorySearch.FirstHitAtOrAfter(hits, 20));
            // Test finding the first hit > 30
            Assert.Equal(-1, MemorySearch.FirstHitAtOrAfter(hits, 30));
        }

        [Fact]
        [Trait("Category", Categories.Unit)]
        public void Navigation_LastHitAtOrBefore_Works()
        {
            // Set hits at 10, 20, 30
            var hits = new List<int> { 10, 20, 30 };

            // Test finding the last hit strictly before 20 (the mirror of FirstHitAtOrAfter)
            Assert.Equal(10, MemorySearch.LastHitAtOrBefore(hits, 20));
            // Test finding nothing before 10
            Assert.Equal(-1, MemorySearch.LastHitAtOrBefore(hits, 9));
        }
    }
}