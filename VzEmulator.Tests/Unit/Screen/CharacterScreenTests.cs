using System.Collections.Generic;
using Xunit;
using VzEmulator.Screen;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Screen
{
    //The character buffer every view in the app is built on: geometry, the
    //screen-code encoding, and the clipping/marking rules that keep one long
    //line from eating the rows below it.
    public class CharacterScreenTests
    {
        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Constructor_GivesTheScreenItsGeometry()
        {
            var screen = new CharacterScreen(32, 16);

            Assert.Equal(32, screen.Columns);
            Assert.Equal(16, screen.Rows);
            Assert.Equal(32 * 16, screen.Cells.Length);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void OffsetAt_IsRowMajor()
        {
            var screen = new CharacterScreen(32, 16);

            Assert.Equal(0, screen.OffsetAt(0, 0));
            Assert.Equal(32, screen.OffsetAt(1, 0));
            Assert.Equal(101, screen.OffsetAt(3, 5));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Encode_SplitsTheScreenCodeAroundTheColourBoundary()
        {
            //Ink characters live above 0x40 and paper characters below it; which
            //side of the boundary a character lands on is what "colour" picks.
            Assert.Equal(0x01, CharacterScreen.Encode(0x41, false));   //0x41 - 0x40
            Assert.Equal(0x41, CharacterScreen.Encode(0x41, true));    //already ink
            Assert.Equal(0x60, CharacterScreen.Encode(0x20, true));    //0x20 + 0x40
            Assert.Equal(0x20, CharacterScreen.Encode(0x20, false));   //already paper
            //Exactly 0x40 is neither below nor above the boundary, so it is left alone.
            Assert.Equal(0x40, CharacterScreen.Encode(0x40, false));
            Assert.Equal(0x40, CharacterScreen.Encode(0x40, true));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Clear_FillsEveryCellWithTheEncodedSpace()
        {
            var screen = new CharacterScreen(4, 2);

            screen.Clear(true);
            Assert.All(screen.Cells, cell => Assert.Equal(0x60, cell));

            screen.Clear(false);
            Assert.All(screen.Cells, cell => Assert.Equal(0x20, cell));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void WriteString_WritesEncodedCharactersAtTheOffset()
        {
            var screen = new CharacterScreen(8, 2);

            screen.WriteString(0, 2, "AB", false);

            Assert.Equal(CharacterScreen.Encode('A', false), screen.Cells[screen.OffsetAt(0, 2)]);
            Assert.Equal(CharacterScreen.Encode('B', false), screen.Cells[screen.OffsetAt(0, 3)]);
            Assert.Equal(0, screen.Cells[0]);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void WriteString_ClipsAtTheRowEnd_InsteadOfWrapping()
        {
            var screen = new CharacterScreen(8, 2);

            screen.WriteString(0, 6, "CDEFG", false);   //only two cells left on the row

            Assert.Equal(CharacterScreen.Encode('C', false), screen.Cells[6]);
            Assert.Equal(CharacterScreen.Encode('D', false), screen.Cells[7]);
            Assert.Equal(0, screen.Cells[8]);           //the row below is untouched
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void WriteString_OffTheEdgeOrNullText_DoesNothing()
        {
            var screen = new CharacterScreen(8, 2);

            screen.WriteString(-1, 0, "X", false);
            screen.WriteString(2, 0, "X", false);
            screen.WriteString(0, -1, "X", false);
            screen.WriteString(0, 8, "X", false);
            screen.WriteString(0, 0, null, false);

            Assert.All(screen.Cells, cell => Assert.Equal(0, cell));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void WriteString_WithMark_MarksTheCellsItCovers()
        {
            var screen = new CharacterScreen(8, 2);

            screen.WriteString(1, 2, "AB", false, true);

            Assert.Equal(CharacterScreen.Encode('A', false), screen.Cells[screen.OffsetAt(1, 2)]);
            Assert.Contains(screen.OffsetAt(1, 2), screen.Marks);
            Assert.Contains(screen.OffsetAt(1, 3), screen.Marks);
            Assert.Equal(2, screen.Marks.Count);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void WriteCell_WritesTheRawByte_WithoutEncoding()
        {
            var screen = new CharacterScreen(8, 2);

            screen.WriteCell(1, 3, 0xC3);
            Assert.Equal(0xC3, screen.Cells[screen.OffsetAt(1, 3)]);

            //Off the edge in any direction is ignored, not wrapped or thrown at.
            screen.WriteCell(-1, 0, 0xFF);
            screen.WriteCell(2, 0, 0xFF);
            screen.WriteCell(0, 8, 0xFF);
            Assert.Equal(0, screen.Cells[0]);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Mark_AddsCellOffsets_AndSkipsWhatIsOffTheEdge()
        {
            var screen = new CharacterScreen(8, 2);

            screen.Mark(0, 6, 4);   //runs off the end of the row
            Assert.Contains(screen.OffsetAt(0, 6), screen.Marks);
            Assert.Contains(screen.OffsetAt(0, 7), screen.Marks);
            Assert.Equal(2, screen.Marks.Count);

            screen.Mark(-1, 0, 2);  //a row that does not exist marks nothing
            Assert.Equal(2, screen.Marks.Count);

            screen.MarkCell(1, 1);
            Assert.Contains(screen.OffsetAt(1, 1), screen.Marks);

            screen.ClearMarks();
            Assert.Empty(screen.Marks);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Mark_IntoACallerOwnedSet_LeavesTheScreensOwnMarksAlone()
        {
            var screen = new CharacterScreen(8, 2);
            var owned = new HashSet<int>();

            screen.Mark(0, 0, 2, owned);

            Assert.Contains(screen.OffsetAt(0, 0), owned);
            Assert.Empty(screen.Marks);
        }
    }
}