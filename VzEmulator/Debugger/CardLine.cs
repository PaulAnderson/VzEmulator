using System.Drawing;

namespace VzEmulator.Debugger
{
    //One rendered line of a viewer card: the text, the colour it reads in,
    //and within it where if anywhere a run of characters is washed in the link
    //highlight or set in italics - the Basic pane sets italics under each line's
    //address of the next line's header. The sector card and the program listing
    //both build their content as lists of these, and CardTextView renders them.
    internal struct CardLine
    {
        public string Text;
        public Color Colour;
        public int HighlightStart;
        public int HighlightLength;
        public int ItalicStart;
        public int ItalicLength;

        //A note in the card's own dim grey: the parenthesised asides - truncated,
        //continues in the next sector, no keyword table - that stand apart from
        //what the bytes themselves say.
        public static CardLine Note(string text)
        {
            return new CardLine
            {
                Text = text,
                Colour = Color.DimGray,
                HighlightStart = -1,
                HighlightLength = 0,
            };
        }
    }
}