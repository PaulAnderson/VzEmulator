using System;
using System.Collections.Generic;
using System.Text;

namespace VzEmulator
{
    //The reverse of VzBasicDetokenizer: plain-text BASIC lines come in, and out go the
    //tokenised bytes a VZ holds in memory for them - each line the address of the next
    //line's header, the line number, the body, and the zero that closes it. The keyword
    //map is built from the same ROM table parse the detokeniser uses, so what this
    //direction writes and that direction reads can never disagree about the vocabulary.
    //
    //The scan follows what real programs in the wild contain: words of letters, digits
    //and '$' match the longest keyword in the table (TAB( included, bracket and all),
    //operators + - * / ^ > = < become tokens, everything else - spaces, commas, colons,
    //semicolons and the like - passes through as the character it is. Double quotes open
    //a string literal whose contents are copied verbatim, quote and all, to the closing
    //quote or the end of the line. After the REM token - wherever the REM token appears,
    //not just at the head of the line - the rest of the line is verbatim, because a
    //remark is prose the kernel never looks at. The one exception is the apostrophe,
    //which the machine stores as the quote token even inside a remark: real programs
    //hold the remark's quotes that way, so they go back out as the token.
    public class VzBasicTokenizer
    {
        //Keyword text to its token byte. Built longest-keyword-first so a scan at a
        //position always tries the longest word the table holds there.
        private readonly List<string> keywordsByLength;
        private readonly Dictionary<string, byte> keywordTokens;

        //REM's own token, looked up from the table rather than assumed: an unusual ROM
        //could in principle hold REM elsewhere, and the verbatim tail after REM is keyed
        //to whatever token this table gives it.
        private readonly byte remToken;

        //The arithmetic and comparison operators, which are tokens in the table too but
        //are never words - they sit on their own in the keyword list and are matched
        //before the word scan looks at a position.
        private static readonly Dictionary<char, byte> Operators = new Dictionary<char, byte>
        {
            { '+', 0xCD },
            { '-', 0xCE },
            { '*', 0xCF },
            { '/', 0xD0 },
            { '^', 0xD1 },
            { '>', 0xD4 },
            { '=', 0xD5 },
            { '<', 0xD6 },
        };

        private VzBasicTokenizer(List<string> keywordsByLength, Dictionary<string, byte> keywordTokens)
        {
            this.keywordsByLength = keywordsByLength;
            this.keywordTokens = keywordTokens;
            byte rem;
            this.remToken = keywordTokens.TryGetValue("REM", out rem) ? rem : (byte)0x93;
        }

        //The tokenizer for a ROM image's keyword table, or null when the table does not
        //parse to something recognisable - the caller then declines to tokenize rather
        //than write bytes in a vocabulary the machine does not know.
        public static VzBasicTokenizer BuildFromRomImage(byte[] romImage)
        {
            var detokenizer = VzBasicDetokenizer.BuildFromRomImage(romImage);
            return detokenizer == null ? null : BuildFromKeywords(detokenizer.KeywordTable);
        }

        //The inverse of a parsed keyword table: every slot whose first character is a
        //printable character contributes keyword-to-token, so a slot the kernel left
        //unused (its header's low bits are not even a letter) is left out. A keyword the
        //table holds twice keeps its first - the lowest - slot, the one the detokeniser's
        //rendering agrees with.
        internal static VzBasicTokenizer BuildFromKeywords(string[] keywords)
        {
            var tokenByKeyword = new Dictionary<string, byte>(StringComparer.Ordinal);
            var byLength = new List<string>();
            for (int slot = 0; slot < keywords.Length; slot++)
            {
                var keyword = keywords[slot];
                if (keyword == null || keyword.Length == 0
                    || keyword[0] < 0x20 || keyword[0] > 0x7E)
                    continue;
                byte token = (byte)(0x80 + slot);
                if (!tokenByKeyword.ContainsKey(keyword))
                {
                    tokenByKeyword[keyword] = token;
                    byLength.Add(keyword);
                }
            }
            //Longest first, so the scan at each position tries the longest candidate word.
            byLength.Sort((a, b) => b.Length.CompareTo(a.Length));
            return new VzBasicTokenizer(byLength, tokenByKeyword);
        }

        //Plain-text lines to the tokenised payload, in the machine's own line format.
        //Each line is checked for its line number and scanned for keywords; a line the
        //scan cannot make sense of - no line number, an impossible one - comes back as
        //an error and is left out of the payload rather than written wrong. What remains
        //chains itself: every line's first two bytes are the absolute address the next
        //line's header will hold once the payload sits at loadAddress - the machine's
        //line pointers are absolute, not offsets into the payload. The last line points
        //at the program's two trailing zero bytes, exactly as every program the machine
        //itself has ever written does - a zero pointer there instead stops the machine
        //from seeing the last line at all.
        public byte[] TokenizeLines(IEnumerable<string> textLines, ushort loadAddress, out List<string> errors)
        {
            errors = new List<string>();
            var lines = new List<TokenizedLine>();
            int lineIndex = 0;
            foreach (var text in textLines)
            {
                lineIndex++;
                var line = (text ?? "").TrimEnd('\r', '\n');
                if (line.Trim().Length == 0) 
                    continue;       // ignore blank lines - if a blank line is wanted in a basic program,the REM keyword is used.
                var result = TokenizeLine(line, lineIndex, errors);
                if (result == null)
                    continue;       // the error is already in the list
                lines.Add(result);
            }

            if (lines.Count == 0 && errors.Count == 0)
                return new byte[0]; // nothing to load is an empty program, not a failure

            //The absolute address each line's header lands at, counted from the load
            //address the caller will place the payload at. The last line points at the
            //two zero bytes that follow the program, not at zero itself: the machine's
            //own programs all chain that way, and a zero there makes it miss the last
            //line.
            var payload = new List<byte>();
            for (int i = 0; i < lines.Count; i++)
            {
                int nextAddress = loadAddress + payload.Count + lines[i].Length;
                payload.Add((byte)(nextAddress & 0xFF));
                payload.Add((byte)((nextAddress >> 8) & 0xFF));
                payload.Add((byte)(lines[i].LineNumber & 0xFF));
                payload.Add((byte)((lines[i].LineNumber >> 8) & 0xFF));
                payload.AddRange(lines[i].Body);
                payload.Add(0);
            }
            payload.Add(0);
            payload.Add(0);
            return payload.ToArray();
        }

        //One line's tokenised body, kept with its number until the chain is built.
        private class TokenizedLine
        {
            public int LineNumber;
            public byte[] Body;
            public int Length { get { return 4 + Body.Length + 1; } }
        }

        //One text line to its number and tokenised body, or null when the line has no
        //usable number - the error for that goes to the errors list.
        private TokenizedLine TokenizeLine(string line, int lineIndex, List<string> errors)
        {
            var text = ToUpperVz(line);

            //The line number is the run of digits at the front, past any leading spaces
            //a paste brought along. The editor shows a line as its number and body with
            //one space between, so exactly one space after the digits belongs to the
            //display and is not part of the body.
            int at = 0;
            while (at < text.Length && text[at] == ' ')
                at++;
            //Where the digits begin: the number is the run from here, not from the
            //start of the line - leading spaces are not part of it.
            int numberStart = at;
            while (at < text.Length && text[at] >= '0' && text[at] <= '9')
                at++;
            if (at == numberStart)
            {
                errors.Add(string.Format("Line {0}: no line number - skipped: {1}", lineIndex, Trim(text)));
                return null;
            }
            int lineNumber = 0;
            bool overflow = false;
            for (int i = numberStart; i < at; i++)
            {
                //BasicListingModel.MaxLineNumber is the machine's own ceiling on a line
                //number, and the BASIC window's gutter reads the same constant so the two
                //cannot disagree about which lines are numbered at all.
                unchecked { lineNumber = lineNumber * 10 + (text[i] - '0'); }
                if (lineNumber > Debug.BasicListingModel.MaxLineNumber) overflow = true;
            }
            if (overflow)
            {
                errors.Add(string.Format("Line {0}: line number above {1} - skipped: {2}",
                    lineIndex, Debug.BasicListingModel.MaxLineNumber, Trim(text)));
                return null;
            }
            if (at < text.Length && text[at] == ' ')
                at++;

            var body = new List<byte>();
            bool sawRem = false;
            while (at < text.Length)
            {
                char c = text[at];

                //After the REM token the rest of the line is prose: verbatim, exactly as
                //the kernel stores a remark. The apostrophe is the one character the
                //machine stores as a token even in a remark - real programs hold the
                //quote that way - so it goes back out as the table's quote token.
                if (sawRem)
                {
                    byte quoteToken;
                    bool hasQuoteToken = keywordTokens.TryGetValue("'", out quoteToken);
                    for (int i = at; i < text.Length; i++)
                    {
                        if (hasQuoteToken && text[i] == '\'')
                            body.Add(quoteToken);
                        else
                            body.Add((byte)text[i]);
                    }
                    at = text.Length;
                    continue;
                }

                //A double quote opens a string literal: verbatim to the closing quote or
                //the end of the line, quotes and all.
                if (c == '"')
                {
                    int closing = text.IndexOf('"', at + 1);
                    int end = closing < 0 ? text.Length : closing + 1;
                    for (int i = at; i < end; i++)
                        body.Add((byte)text[i]);
                    at = end;
                    continue;
                }

                //The longest keyword starting here, if any - which at a word start is
                //whatever the table holds there, and at other positions is only the
                //keywords that begin with punctuation, TAB( among them.
                byte token;
                int matched;
                if (TryMatchKeyword(text, at, out token, out matched))
                {
                    body.Add(token);
                    if (token == remToken)
                        sawRem = true;    // whatever follows is remark prose
                    at += matched;
                    continue;
                }

                if (Operators.TryGetValue(c, out token))
                {
                    body.Add(token);
                    at++;
                    continue;
                }

                body.Add((byte)c);
                at++;
            }
            return new TokenizedLine
            {
                LineNumber = lineNumber,
                Body = body.ToArray(),
            };
        }

        //True when a keyword starts at the position, with its token and length. The
        //list is ordered longest first, so the first match found is the longest.
        private bool TryMatchKeyword(string text, int at, out byte token, out int matched)
        {
            foreach (var keyword in keywordsByLength)
            {
                if (at + keyword.Length > text.Length)
                    continue;
                if (string.CompareOrdinal(text, at, keyword, 0, keyword.Length) == 0)
                {
                    token = keywordTokens[keyword];
                    matched = keyword.Length;
                    return true;
                }
            }
            token = 0;
            matched = 0;
            return false;
        }

        //Folds a line to the machine's vocabulary: ASCII lowercase becomes uppercase,
        //because the VZ's font has no lowercase of its own. Only ASCII folds - the
        //character set stops at 0xFF, and string literals can hold binary bytes whose
        //accents a culture-aware ToUpper would rewrite, changing the data the machine
        //would see.
        private static string ToUpperVz(string text)
        {
            var chars = text.ToCharArray();
            bool changed = false;
            for (int i = 0; i < chars.Length; i++)
            {
                if (chars[i] >= 'a' && chars[i] <= 'z')
                {
                    chars[i] = (char)(chars[i] - 'a' + 'A');
                    changed = true;
                }
            }
            return changed ? new string(chars) : text;
        }

        //The text with its leading and trailing spaces folded away, for an error message.
        private static string Trim(string text)
        {
            var trimmed = text.Trim();
            return trimmed.Length > 60 ? trimmed.Substring(0, 60) + "..." : trimmed;
        }
    }
}