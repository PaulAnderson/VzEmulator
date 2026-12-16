using System.Collections.Generic;
using System.Text;

namespace VzEmulator.Debugger
{
    //The reading of a Basic file's bytes in the words the machine would have made of
    //them, one rendered line per line of the file: the address of the next line's
    //header in italics as hex (the machine never shows it, but seeing it says how the
    //lines link), then the line's number in decimal, then its body in words. The
    //sector card and the program listing window both come through here, so the two
    //views can never disagree about a line's reading; what differs between them is
    //only how much they show - the card's slice of one sector stops at its line cap,
    //the window walks the file's whole chain image without one.
    internal static class BasicListing
    {
        //Render what a buffer of Basic bytes holds as listing lines.
        //
        //data is the file's bytes and length how many of them are file - a sector's 126
        //payload bytes, or a whole chain image. midChain says the buffer starts
        //mid-line: the fragment before the first whole line break is not a line at all,
        //so the detokeniser skips to the first break and the listing says it did.
        //continuesInChain says the buffer does not hold the file's end: an unterminated
        //last line then continues in the next sector rather than being truncated.
        //lineCap is how many lines before the listing says it stopped - zero or less
        //for no cap at all - and the notes name the scope ("this sector" or "this
        //file") the buffer holds.
        public static List<CardLine> Render(VzBasicDetokenizer detokenizer, byte[] data,
            int length, bool midChain, bool continuesInChain, int lineCap,
            string scope, string truncatedNote)
        {
            var lines = new List<CardLine>();
            if (detokenizer == null)
            {
                lines.Add(CardLine.Note("(no keyword table - raw bytes above)"));
                return lines;
            }
            if (midChain)
                lines.Add(CardLine.Note("... (middle of chain, resynced at the first line break)"));
            bool lastLineUnterminated;
            var parsed = detokenizer.ParseLines(data, length, midChain, out lastLineUnterminated);
            if (parsed.Count == 0)
            {
                lines.Add(CardLine.Note("(no whole BASIC line in " + scope + ")"));
                return lines;
            }
            int shown = 0;
            for (; shown < parsed.Count && (lineCap <= 0 || shown < lineCap); shown++)
            {
                var address = "$" + parsed[shown].NextAddress.ToString("X4");
                var text = new StringBuilder(address);
                text.Append(" ").Append(parsed[shown].LineNumber)
                    .Append(" ").Append(parsed[shown].Body);
                lines.Add(new CardLine
                {
                    Text = text.ToString(),
                    ItalicStart = 0,
                    ItalicLength = address.Length,
                    HighlightStart = -1,
                    HighlightLength = 0,
                });
            }
            if (shown < parsed.Count)
                lines.Add(CardLine.Note(truncatedNote));
            else if (lastLineUnterminated)
                lines.Add(continuesInChain
                    ? CardLine.Note("... (the last line continues in the next sector)")
                    : CardLine.Note("... (the last line has no closing zero - the file is truncated)"));
            return lines;
        }
    }
}