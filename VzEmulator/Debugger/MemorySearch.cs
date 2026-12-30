using System;
using System.Collections.Generic;
using System.Text;

namespace VzEmulator.Debug
{
    public sealed class MemorySearch
    {
        public const int ContextBytes = 8;
        public const int ScanChunkSize = 64 * 1024;

        //Turns what is typed, into the bytes to look for.
        //  1. a 0x / 0X prefix means a hex series (ignores hex checkbox
        //  2. if hex checkbox checked - hex, otherwise ascii
        public static bool TryParseTerm(string term, bool hexMode, out byte[] pattern, out string error)
        {
            pattern = null;
            error = null;

            if (term == null)
            {
                error = "Nothing to search for.";
                return false;
            }

            string text = term.Trim();
            if (text.Length == 0)
            {
                error = "Nothing to search for.";
                return false;
            }

            if (text.Length > 1 && (text[0] == '0' && (text[1] == 'x' || text[1] == 'X')))
                return TryParseHexTerm(text.Substring(2), out pattern, out error);

            if (hexMode)
                return TryParseHexTerm(text, out pattern, out error);

            return TryParseAsciiTerm(text, out pattern, out error);
        }

        private static bool TryParseAsciiTerm(string text, out byte[] pattern, out string error)
        {
            pattern = null;
            error = null;

            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] > 0x7F)
                {
                    error = string.Format("'{0}' is not a searchable character (the search is over raw bytes, so anything above 0x7F is refused).",
                        text[i]);
                    return false;
                }
            }

            pattern = Encoding.ASCII.GetBytes(text);
            return true;
        }

        private static bool TryParseHexTerm(string text, out byte[] pattern, out string error)
        {
            pattern = null;
            error = null;

            var digits = new StringBuilder(text.Length);
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (c == ' ' || c == '\t')
                    continue;
                if (!IsHexDigit(c))
                {
                    error = string.Format("'{0}' is not a hex digit. In hex mode type only 0-9 and A-F, with spaces to separate the bytes.", c);
                    return false;
                }
                digits.Append(c);
            }

            if (digits.Length == 0)
            {
                error = "No hex digits after 0x.";
                return false;
            }

            if (digits.Length % 2 != 0)
                digits.Insert(digits.Length - 1, '0');

            var result = new byte[digits.Length / 2];
            for (var i = 0; i < result.Length; i++)
            {
                var hex = digits.ToString(i * 2, 2);
                result[i] = (byte)Convert.ToByte(hex, 16);
            }

            pattern = result;
            return true;
        }

        private static bool IsHexDigit(char c)
        {
            return (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
        }

        //Every place the pattern occurs, ascending by address.
    
        public static IList<int> FindMatches(IMemoryAccessor memory, byte[] pattern)
        {
            var hits = new List<int>();
            if (memory == null || pattern == null || pattern.Length == 0)
                return hits;

            var size = memory.Size;
            var length = pattern.Length;
            var windowStart = 0;

            while (windowStart < size)
            {
                var windowEnd = Math.Min(windowStart + ScanChunkSize, size);

                var overlap = Math.Min(length - 1, size - windowEnd);
                var read = memory.GetContents(windowStart, windowEnd - windowStart + overlap);

                for (var i = 0; i + length <= read.Length; i++)
                {
                    var address = windowStart + i;

                    if (address >= windowEnd)
                        break;

                    if (!MatchesAt(read, i, pattern))
                        continue;

                    hits.Add(address);
                }

                windowStart = windowEnd;
            }

            return hits;
        }

        private static bool MatchesAt(byte[] buffer, int offset, byte[] pattern)
        {
            for (var i = 0; i < pattern.Length; i++)
            {
                if (buffer[offset + i] != pattern[i])
                    return false;
            }
            return true;
        }

        public static int FirstHitAtOrAfter(IList<int> hits, int address)
        {
            if (hits == null)
                return -1;

            for (var i = 0; i < hits.Count; i++)
            {
                if (hits[i] > address)
                    return hits[i];
            }
            return -1;
        }

        public static int LastHitAtOrBefore(IList<int> hits, int address)
        {
            if (hits == null)
                return -1;

            for (var i = hits.Count - 1; i >= 0; i--)
            {
                if (hits[i] < address)
                    return hits[i];
            }
            return -1;
        }

        //One row of the results list 
        public static string DescribeHit(IMemoryAccessor memory, int address, byte[] pattern)
        {
            if (memory == null || pattern == null || pattern.Length == 0)
                return string.Empty;

            var size = memory.Size;
            var width = address > 0xFFFF ? 5 : 4;

            var from = Math.Max(0, address - ContextBytes);
            var to = Math.Min(size, address + pattern.Length + ContextBytes);
            var window = from < to ? memory.GetContents(from, to - from) : new byte[0];

            //Where the pattern starts inside the window, which is not 0 once 'from' has clamped.
            var matchStart = address - from;
            var matchEnd = matchStart + pattern.Length;

            var line = new StringBuilder();
            line.Append(address.ToString(width < 5 ? "X4" : "X5"));
            line.Append("  ");

            for (var i = 0; i < window.Length; i++)
            {
                if (i == matchStart)
                    line.Append('[');
                line.Append(window[i].ToString("X2"));
                if (i == matchEnd - 1)
                    line.Append(']');
                line.Append(' ');
            }

            return line.ToString().TrimEnd();
        }
    }
}