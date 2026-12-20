using System.IO;
using Xunit;
using VzEmulator.Screen;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Screen
{
    //The renderer's text readback is how the headless runner and the debugger
    //see what the machine drew, so its screen-code to character mapping is
    //worth pinning down. The constructor loads the real font, so every test
    //skip-guards when Fonts\font.png is not reachable from the working
    //directory (TestPaths points it at the app assets when it can).
    public class TextModeRendererTests
    {
        private const ushort VideoStart = 0x7000;

        private static TextModeRenderer RendererOrSkip(byte[] memory)
        {
            TestPaths.EnsureWorkingDirectory();
            if (!File.Exists(Path.Combine(Directory.GetCurrentDirectory(), "Fonts", "font.png")))
                return null;
            return new TextModeRenderer(memory, VideoStart);
        }

        private static string FirstRow(string text)
        {
            return text.Split('\n')[0].TrimEnd('\r');
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void GetText_MapsDisplayCodesToPrintableCharacters()
        {
            var memory = new byte[0x8000];
            memory[VideoStart + 0] = 0x41;   //ink 0x41 stays 0x41 'A'
            memory[VideoStart + 1] = 0x61;   //paper 0x61 -> 0x21 '!'
            memory[VideoStart + 2] = 0x00;   //0x00 -> 0x40 '@'
            memory[VideoStart + 3] = 0x1F;   //0x1F -> 0x5F '_'

            var renderer = RendererOrSkip(memory);
            if (renderer == null) return;

            Assert.StartsWith("A!@_", FirstRow(renderer.GetText()));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void GetText_AnInvertedSpaceReadsBackAsAHash()
        {
            var memory = new byte[0x8000];
            memory[VideoStart] = 0x20;   //a raw 0x20 is the cursor cell

            var renderer = RendererOrSkip(memory);
            if (renderer == null) return;

            Assert.StartsWith("#", FirstRow(renderer.GetText()));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void GetText_UnprintableCodesReadBackAsSpaces_SoRowsKeepTheirWidth()
        {
            var memory = new byte[0x8000];
            memory[VideoStart + 0] = 0xFF;   //above every printable range
            memory[VideoStart + 1] = 0x60;   //maps to a plain 0x20, not the cursor

            var renderer = RendererOrSkip(memory);
            if (renderer == null) return;

            //The two odd cells are spaces; the zeroed cell after them still
            //reads back as '@', proving the row did not lose its width.
            Assert.Equal("  @", FirstRow(renderer.GetText()).Substring(0, 3));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void GetText_KeepsTheWholeGrid_RowsAreNeverDroppedOrTrimmed()
        {
            //Zeroed memory: every 0x00 cell reads back as '@', so the shape of
            //the grid is what the assertion sees, not the content.
            var renderer = RendererOrSkip(new byte[0x8000]);
            if (renderer == null) return;

            var rows = renderer.GetText().Split('\n');
            //Each row ends with an appended line break, so a 16-row screen
            //leaves a 17th empty piece after the last break.
            Assert.Equal(17, rows.Length);
            for (var row = 0; row < 16; row++)
                Assert.Equal(new string('@', 32), rows[row].TrimEnd('\r'));
        }
    }
}