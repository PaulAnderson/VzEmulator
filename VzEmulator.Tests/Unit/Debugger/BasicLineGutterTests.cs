using System;
using VzEmulator.Debug;
using VzEmulator.Tests.Support;
using Xunit;

namespace VzEmulator.Tests.Unit.Debugger
{
    //The gutter's y <-> row arithmetic. The plan left this untested on the grounds that it
    //was subtraction and would need a Win32 window to exercise, but once the view gained a
    //sub-row offset it stopped being subtraction: the sign of the offset and the
    //"one row more than fits" term both encode a scrolling rule that a wrong edit breaks
    //silently and that a screenshot only shows as "alignment is a bit off".
    //
    //A Panel can be built and sized without ever being shown, so these need no window.
    public class BasicLineGutterTests
    {
        private const int Pitch = 15;

        private static BasicLineGutter MakeGutter(int rows, int clientHeight,
                                                  int firstVisibleLine, int offset)
        {
            var model = new BasicListingModel();
            var text = string.Join("\r\n", Repeat(rows, i => (10 + i * 10).ToString("D2") + " X"));
            model.Rebuild(text);

            var gutter = new BasicLineGutter
            {
                Model = model,
                LinePitch = Pitch,
                FirstVisibleLine = firstVisibleLine,
                FirstVisibleLineOffset = offset
            };

            //A borderless Panel's client area is its size, and sizing it is all RowAtY needs.
            gutter.Size = new System.Drawing.Size(72, clientHeight);
            return gutter;
        }

        private static string[] Repeat(int count, Func<int, string> item)
        {
            var result = new string[count];
            for (var i = 0; i < count; i++)
                result[i] = item(i);
            return result;
        }

        [Fact]
        [Trait("Category", Categories.Unit)]
        public void RowAtY_Unscrolled_MapsEachRowToItsBand()
        {
            //A view snapped to a row boundary: offset 0, so row N occupies [N*pitch, (N+1)*pitch).
            var gutter = MakeGutter(100, 300, 0, 0);

            Assert.Equal(0, gutter.RowAtY(0));
            Assert.Equal(0, gutter.RowAtY(Pitch - 1));
            Assert.Equal(1, gutter.RowAtY(Pitch));
            Assert.Equal(19, gutter.RowAtY(299));
        }

        [Fact]
        [Trait("Category", Categories.Unit)]
        public void RowAtY_ScrolledBetweenRows_SubtractsTheOffset()
        {
            //The measured case that motivated this: scrolled so far that row 113 is only 2px
            //into view, so the first *visible* row is 113 but the view is 13px down it.
            //The offset is negative, and RowAtY has to subtract it - adding would shift every
            //number up a row and drop the straddling one.
            var gutter = MakeGutter(200, 300, 113, -(Pitch - 2));

            //Row 113's top is at y=-13, so it spans [-13, 2), row 114 spans [2, 17) and row 115
            //starts at 17. Everything below the top edge is shifted down by 13.
            Assert.Equal(113, gutter.RowAtY(0));
            Assert.Equal(113, gutter.RowAtY(1));
            Assert.Equal(114, gutter.RowAtY(Pitch - 2));
            Assert.Equal(114, gutter.RowAtY(Pitch));
            Assert.Equal(115, gutter.RowAtY(Pitch + 2));
        }

        [Fact]
        [Trait("Category", Categories.Unit)]
        public void RowAtY_OffsetOfExactlyAPitch_IsTheSameViewAsUnscrolled()
        {
            //Offset -15 on row N is indistinguishable from offset 0 on row N+1. The form only
            //ever produces one of the two, but the arithmetic must not care which.
            var scrolled = MakeGutter(200, 300, 113, -Pitch);
            var snapped = MakeGutter(200, 300, 114, 0);

            for (var y = 0; y < 150; y++)
                Assert.Equal(snapped.RowAtY(y), scrolled.RowAtY(y));
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(300)]
        [InlineData(4000)]
        [Trait("Category", Categories.Unit)]
        public void RowAtY_OutsideTheClientArea_ReturnsMinusOne(int y)
        {
            //The gutter maps clicks, and a click outside it must not toggle a breakpoint
            //on a row the user could not see.
            var gutter = MakeGutter(100, 300, 10, 0);

            Assert.Equal(-1, gutter.RowAtY(y));
        }

        [Fact]
        [Trait("Category", Categories.Unit)]
        public void RowAtY_PastTheLastRow_ReturnsMinusOneRatherThanWrapping()
        {
            var gutter = MakeGutter(20, 300, 0, 0);

            Assert.Equal(19, gutter.RowAtY(299));
            Assert.Equal(-1, gutter.RowAtY(300));
        }

        [Fact]
        [Trait("Category", Categories.Unit)]
        public void RowAtY_DocumentShorterThanTheViewport_MapsOnlyTheRowsThatExist()
        {
            //Twenty rows in a 300px gutter leaves blank space under the last one. A click in
            //that blank space must not land on a row, and row 19 is still reachable.
            var gutter = MakeGutter(20, 300, 0, -3);

            Assert.Equal(19, gutter.RowAtY(296));
            Assert.Equal(-1, gutter.RowAtY(298));
        }

        [Fact]
        [Trait("Category", Categories.Unit)]
        public void LinePitch_DefaultsToZero_SoAnUnwiredGutterCannotSmear()
        {
            //Regression guard for the bug where the form never handed the text box's pitch to
            //the gutter. The field defaulted to 1, and a one-pixel pitch lays every number out
            //on the one above it: the gutter looked busy rather than broken, and the only way
            //to notice was that the numbers were illegible. Zero makes the same mistake show
            //up as an empty gutter.
            var unwired = new BasicLineGutter();
            Assert.Equal(0, unwired.LinePitch);

            //At one pixel a pitch maps each pixel to its own row, which is how a click used to
            //toggle a row nowhere near where it was clicked.
            var modelled = MakeGutter(100, 300, 0, 0);
            modelled.LinePitch = 1;
            Assert.NotEqual(modelled.RowAtY(0), modelled.RowAtY(1));
        }

        [Fact]
        [Trait("Category", Categories.Unit)]
        public void RowAtY_NoModelOrNoPitch_ReturnsMinusOne()
        {
            //Neither is a state the form can leave a gutter in, but a click arriving before the
            //first SyncGutter is close enough, and silently toggling row 0 would be worse.
            var empty = new BasicLineGutter { LinePitch = Pitch, FirstVisibleLine = 0 };
            Assert.Equal(-1, empty.RowAtY(10));

            var noPitch = MakeGutter(100, 300, 0, 0);
            noPitch.LinePitch = 0;
            Assert.Equal(-1, noPitch.RowAtY(10));
        }
    }
}