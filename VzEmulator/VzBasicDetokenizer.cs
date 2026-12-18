using System;
using System.Collections.Generic;
using System.Text;

namespace VzEmulator
{
    //Renders the tokenised BASIC of a VZ300 program back into something a person can read:
    //bytes below 0x80 are characters as they sit, tokens above 0x80 become the keywords the
    //kernel itself would expand them to. The token table it reads is the kernel's own - the
    //string table at 0x1650 of the main ROM, walked exactly the way PaulDos walks it in
    //S_PARSE_PATH: a slot opens with a header byte of 0x80 or above whose low seven bits are
    //the keyword's first character, followed by the run of bytes below 0x80 that spell the
    //rest of it. A slot's place in that walk is its number, so token 0x80 is the first
    //keyword's, and the table runs to 124 slots ending in the quote at 0xFB; slots the
    //kernel never fills carry the header 0x81 and render as unknown tokens.
    //
    //The table is normally read from the ROM the machine is running, so an unusual ROM's
    //keywords come out right; a copy of the stock table's bytes is embedded here as a
    //fallback, parsed by the same code. Validation against the keywords every program uses
    //decides between them, and a viewer that ends up with neither simply shows the raw hex.
    public class VzBasicDetokenizer
    {
        //Where the keyword string table sits in the main ROM image.
        private const int KeywordTableAt = 0x1650;

        //The keywords by slot number, index = token - 0x80. An entry whose first character
        //is not printable is a slot the kernel left unused.
        private readonly string[] keywords;

        private VzBasicDetokenizer(string[] keywords)
        {
            this.keywords = keywords;
        }

        //The keyword table by slot number, index = token - 0x80. The tokeniser builds its
        //keyword-to-token map from the same parse, so the two directions can never disagree
        //about a ROM's vocabulary.
        public string[] KeywordTable { get { return keywords; } }

        //The detokeniser for a ROM image's keyword table, or null when neither the image's
        //table nor the embedded fallback parses to something recognisable - the caller then
        //falls back to showing the bytes as they are.
        public static VzBasicDetokenizer BuildFromRomImage(byte[] romImage)
        {
            if (romImage != null)
            {
                var fromRom = ParseTable(romImage, KeywordTableAt, romImage.Length);
                if (IsSane(fromRom))
                    return fromRom;
            }
            var fallback = ParseTable(FallbackKeywordTable, 0, FallbackKeywordTable.Length);
            return IsSane(fallback) ? fallback : null;
        }

        //True when a parsed table holds what every BASIC program needs it to: the keywords
        //in their stock places, and enough of them to be a table rather than a coincidence.
        private static bool IsSane(VzBasicDetokenizer detokenizer)
        {
            if (detokenizer == null || detokenizer.keywords.Length < 96)
                return false;
            return detokenizer.keywords[0] == "END"
                && detokenizer.keywords[1] == "FOR"
                && detokenizer.keywords[0x0C] == "LET"
                && detokenizer.keywords[0x0D] == "GOTO"
                && detokenizer.keywords[0x32] == "PRINT";
        }

        //The table's slots, walked from the given offset: each slot is a header byte of
        //0x80 or above, its low seven bits the keyword's first character, then the bytes
        //below 0x80 that follow spell the rest. A byte below 0x80 where a header belongs
        //ends the walk - the table is over - as does a header whose low seven bits are
        //zero: a NUL first character is no keyword, it marks the table's end, and the
        //bytes past it are whatever the ROM holds next. Reading on into that would put
        //random ROM data into the vocabulary, and a token's slot number wraps past 128,
        //so a garbage "keyword" of one character would tokenise as some other character.
        //A bound on the slots ends the walk too, so a table that runs into whatever
        //follows it in memory stops rather than wandering.
        private static VzBasicDetokenizer ParseTable(byte[] bytes, int start, int end)
        {
            var entries = new List<string>();
            int at = start;
            while (at < end && entries.Count < 256)
            {
                byte header = bytes[at];
                if (header < 0x80 || (header & 0x7F) == 0)
                    break;
                var entry = new StringBuilder();
                entry.Append((char)(header & 0x7F));
                at++;
                while (at < end && bytes[at] < 0x80)
                {
                    entry.Append((char)bytes[at]);
                    at++;
                }
                entries.Add(entry.ToString());
            }
            if (entries.Count < 96)
                return null;
            return new VzBasicDetokenizer(entries.ToArray());
        }

        //The file's lines as the machine holds them in memory, each line's body already in
        //words. A line is the address of the next line's header (two bytes, little endian),
        //the line's own number (two bytes, little endian), its body, and the zero byte that
        //closes it - so the walk reads that header, keeps it only when the number is a real
        //line number, takes the body up to the closing zero, and steps past it. The unused
        //space after a file's last line therefore ends the listing rather than rendering as
        //a run of blank lines. When the bytes are the middle of a file's chain rather than
        //its start, the fragment before the first whole line is skipped - the caller says so
        //with midChain and marks the result itself. The last line comes back unterminated
        //when the bytes run out mid-line, which is how a file continues into the next
        //sector.
        public List<BasicLine> ParseLines(byte[] data, int length, bool midChain, out bool lastLineUnterminated)
        {
            lastLineUnterminated = false;
            var lines = new List<BasicLine>();
            if (data == null || length <= 0)
                return lines;
            int at = 0;
            int end = Math.Min(length, data.Length);
            if (midChain)
            {
                while (at < end && data[at] != 0)
                    at++;
                if (at < end)
                    at++;    // past the terminator: the fragment before it is not a line
                else
                    return lines;   // no whole line in sight
            }
            while (at + 4 <= end)
            {
                int lineNumber = data[at + 2] | (data[at + 3] << 8);
                if (lineNumber > 63999)
                    break;          // not a line header: unused space or a broken record.
                                    // Line 0 is legal - programs sometimes use it for a
                                    // header or comment line.
                int terminator = IndexOf(data, at + 4, end, 0);
                lines.Add(new BasicLine
                {
                    NextAddress = data[at] | (data[at + 1] << 8),
                    LineNumber = lineNumber,
                    Body = RenderRange(data, at + 4, terminator >= 0 ? terminator : end),
                });
                if (terminator < 0)
                    lastLineUnterminated = true;
                at = terminator >= 0 ? terminator + 1 : end;
            }
            return lines;
        }

        //A run of a line's body bytes in words: bytes below 0x80 are characters as they
        //sit, tokens above 0x80 become the keywords the kernel itself would expand them
        //to, and a token the table has no word for renders as [nn]. A double quote opens
        //a string literal whose contents are data, not code: inside one, every byte
        //renders as the character it is, so a string holding binary bytes comes back
        //with those very bytes rather than as a run of keywords.
        private string RenderRange(byte[] data, int from, int to)
        {
            var text = new StringBuilder();
            bool inString = false;
            for (int at = from; at < to; at++)
            {
                byte b = data[at];
                if (inString)
                {
                    if (b == '"') inString = false;
                    text.Append((char)b);
                    continue;
                }
                if (b == '"')
                {
                    inString = true;
                    text.Append((char)b);
                    continue;
                }
                if (b < 0x80)
                {
                    text.Append((char)b);
                    continue;
                }
                int slot = b - 0x80;
                string keyword = slot >= 0 && slot < keywords.Length ? keywords[slot] : null;
                if (keyword != null && keyword.Length > 0 && keyword[0] >= 0x20)
                    text.Append(keyword);
                else
                    text.Append("[").Append(b.ToString("X2")).Append("]");
            }
            return text.ToString();
        }

        //The first index of a value within a slice of the bytes, or -1 when it is not there.
        private static int IndexOf(byte[] data, int from, int to, byte value)
        {
            for (int i = from; i < to; i++)
                if (data[i] == value)
                    return i;
            return -1;
        }

        //A copy of the stock ROM's keyword table bytes, 0x1650 to the quote token at its
        //end - 124 slots including the unused ones, exactly as the machine's ROM holds them.
        //Parsed by the same walk as a live ROM's table, so the fallback cannot drift from
        //the rule it stands in for.
        private static readonly byte[] FallbackKeywordTable = HexToBytes(
            "C54E44C64F52D245534554D34554C34C53810000810000000000CE455854C4415441C94E505554C4494DD2454144CC4554C74F544FD2554EC946D24553544F52"
            + "45C74F535542D2455455524ED2454DD3544F50C54C5345C34F5059C34F4C4F52D64552494659810000000000810000000000810000000000C352554ECD4F4445"
            + "D34F554E44810000000000CF55548100810000008100000000810000810000810000000081000000810000000081000000810000008100000081000000810000"
            + "00810000000000CC5052494E54810000D04F4B45D052494E54C34F4E54CC495354CC4C49535481000000000081000000C34C454152C34C4F4144C353415645CE"
            + "4557D4414228D44F8100D553494E47810000000000D55352810000810000810000000000008100000000D04F494E548100000000810000C94E4B455924D44845"
            + "4ECE4F54D3544550ABADAAAFDEC14E44CF52BEBDBCD3474EC94E54C14253810000C94E50810000D35152D24E44CC4F47C55850C34F53D3494ED4414EC1544ED0"
            + "45454B810000810000810000810000810000810000810000008100000081000000810000008100000081000000810000CC454ED3545224D6414CC15343C34852"
            + "24CC45465424D24947485424CD494424A7");

        //Hex bytes, two characters at a time: how the embedded table is written down.
        private static byte[] HexToBytes(string hex)
        {
            var bytes = new byte[hex.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return bytes;
        }
    }

    //One BASIC line as the machine holds it in memory: the address the next line's header
    //begins at - zero at the end of a file - the line's own number, and its body already
    //read back into words.
    public class BasicLine
    {
        public int NextAddress { get; set; }
        public int LineNumber { get; set; }
        public string Body { get; set; }
    }
}