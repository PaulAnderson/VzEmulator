using Xunit;
using VzEmulator.Debug;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Debugger
{
    //The listing model is the mapping between "a row of text" and "a BASIC line number" for
    //the merged BASIC window. What it gets right matters more than usual in one place:
    //TryParseLeadingNumber has to agree with VzBasicTokenizer, or the gutter would number a
    //line the tokenizer throws away.
    public class BasicListingModelTests
    {
        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TryParseLeadingNumber_LeadingSpacesAreSkipped()
        {
            int number;
            Assert.True(BasicListingModel.TryParseLeadingNumber("   10 REM", out number));
            Assert.Equal(10, number);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TryParseLeadingNumber_NoDigitsReturnsFalse()
        {
            int number;
            Assert.False(BasicListingModel.TryParseLeadingNumber("PRINT \"A\"", out number));
            Assert.False(BasicListingModel.TryParseLeadingNumber("", out number));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TryParseLeadingNumber_LeadingTabIsStillANumber()
        {
            //Not the tokenizer's rule in isolation - the tokenizer advances past spaces only
            //(VzBasicTokenizer.cs:164) - but the *load path's* rule: the editor trims with
            //TrimStart() first, so a tab-led line does load. The gutter has to say what the
            //window will actually do, or it calls a working line unnumbered.
            int number;
            Assert.True(BasicListingModel.TryParseLeadingNumber("\t10 REM", out number));
            Assert.Equal(10, number);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TryParseLeadingNumber_AboveCeilingReturnsFalse()
        {
            int number;
            Assert.True(BasicListingModel.TryParseLeadingNumber("63999 X", out number));
            Assert.Equal(63999, number);
            Assert.Equal(63999, BasicListingModel.MaxLineNumber);

            Assert.False(BasicListingModel.TryParseLeadingNumber("64000 X", out number));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Rebuild_IndexesEveryRowWithItsLineNumber()
        {
            var model = new BasicListingModel();
            model.Rebuild("10 A\r\n20 B\r\nPRINT");

            Assert.Equal(3, model.LineCount);
            Assert.Equal(10, model.RowAt(0).LineNumber);
            Assert.Equal(20, model.RowAt(1).LineNumber);
            Assert.Equal(0, model.RowAt(2).LineNumber); //no leading number: blank gutter slot
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Rebuild_RowPositionsPointAtTheirOwnText()
        {
            var model = new BasicListingModel();
            const string text = "10 A\r\n20 B\r\nPRINT";
            model.Rebuild(text);

            //StartChar is what GetFirstCharIndexFromLine would report, and what a scroll to
            //a row selects - so it has to skip the \r\n, not count it.
            Assert.Equal(0, model.RowAt(0).StartChar);
            Assert.Equal(6, model.RowAt(1).StartChar);
            Assert.Equal(12, model.RowAt(2).StartChar);
            Assert.Equal(5, model.RowAt(2).Length);
            Assert.Equal("20 B", text.Substring(model.RowAt(1).StartChar, model.RowAt(1).Length));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Rebuild_CrLfIsOneBreakNotTwo()
        {
            var model = new BasicListingModel();
            model.Rebuild("10 A\r\n20 B\r\n\r\n40 C\r\n");

            Assert.Equal(4, model.LineCount);
            Assert.Equal(40, model.RowAt(3).LineNumber);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Rebuild_TrailingBreakDoesNotAddAnEmptyRow()
        {
            var model = new BasicListingModel();
            model.Rebuild("10 A\r\n");

            Assert.Equal(1, model.LineCount);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Rebuild_EmptyText_HasNoRows()
        {
            var model = new BasicListingModel();
            model.Rebuild("");
            Assert.Equal(0, model.LineCount);
            model.Rebuild(null);
            Assert.Equal(0, model.LineCount);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void RowIndexOfLine_DuplicateNumbers_FirstRowWins()
        {
            var model = new BasicListingModel();
            model.Rebuild("10 A\r\n10 B");

            Assert.Equal(0, model.RowIndexOfLine(10));
            Assert.True(model.ContainsLine(10));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void RowIndexOfLine_ReturnsMinusOneWhenAbsent()
        {
            var model = new BasicListingModel();
            model.Rebuild("10 A\r\n20 B");

            Assert.Equal(-1, model.RowIndexOfLine(15));
            Assert.Equal(-1, model.RowIndexOfLine(0)); //0 is "no number", never a match
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void CharIndexOfRow_MatchesTheRowsOwnStart()
        {
            var model = new BasicListingModel();
            model.Rebuild("10 A\r\n20 B");

            Assert.Equal(0, model.CharIndexOfRow(0));
            Assert.Equal(6, model.CharIndexOfRow(1));
            Assert.Equal(-1, model.CharIndexOfRow(2));
            Assert.Equal(-1, model.CharIndexOfRow(-1));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Rebuild_ChangesVersion()
        {
            var model = new BasicListingModel();
            model.Rebuild("10 A");
            var before = model.Version;
            model.Rebuild("10 A\r\n20 B");

            Assert.True(model.Version > before);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void RowAt_OutOfRange_IsNull()
        {
            var model = new BasicListingModel();
            model.Rebuild("10 A");

            Assert.Null(model.RowAt(-1));
            Assert.Null(model.RowAt(1));
        }
    }
}