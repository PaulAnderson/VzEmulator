using System;
using System.Collections.Generic;
using System.Globalization;

namespace VzEmulator.Debug
{
    //One variable as the watch window shows it: bare name (no $ or %), type character
    //'R' real, 'I' integer, 'S' string, the decoded value, and the entry's address.
    public class BasicVariableInfo
    {
        public string Name;
        public char Type;
        public string Value;
        public ushort Address;

        //The name the way BASIC writes it, for pin lists and the like.
        public string DisplayName
        {
            get { return Name + (Type == 'S' ? "$" : Type == 'I' ? "%" : ""); }
        }
    }

    //Reads the BASIC variable area of the stock ROM. There is no linked chain: entries live
    //in a flat area starting at BasicSysVars.VariableAreaStart (0x78F9), each one
    //[type][00][name char] with the value immediately after at entry+3, scanned linearly up
    //to the creation watermark (0x78FD). Stride = type + 3 = 7 on the stock ROM.
    //Evidence: "Tech Info\BASIC Variables and Line Tracking.md".
    public static class BasicVariableTable
    {
        //Hard caps so a corrupt or misjudged area can't hang the UI refresh timer: the walk
        //stops and returns what it collected so far.
        public const int MaxEntries = 512;

        //A string descriptor's length byte is one byte anyway; this is the same bound made
        //explicit for the copy loop.
        public const int MaxStringLength = 255;

        //Walk the variable area and decode every entry found. Returns an empty list when
        //the area looks empty; returns what it has when the area stops making sense
        //(unknown type byte, stride runs off the end, entry-count cap) rather than throwing
        //or looping forever.
        public static List<BasicVariableInfo> Walk(IIndexer memory, ushort areaStart, ushort watermark)
        {
            var variables = new List<BasicVariableInfo>();
            var pointer = (int)areaStart;
            var end = (int)watermark;

            while (pointer < end && variables.Count < MaxEntries)
            {
                var type = memory[pointer];
                if (type != BasicSysVars.TypeReal && type != BasicSysVars.TypeString && type != BasicSysVars.TypeInteger)
                    break; //not an entry we can decode; stop and keep what we have

                var entry1 = memory[pointer + 1];
                if (entry1 != 0)
                    break; //entry[1] is always 0; anything else means we've lost the entry boundaries

                var nameChar = memory[pointer + 2];
                if (nameChar < (byte)'A' || nameChar > (byte)'Z')
                    break;

                var info = new BasicVariableInfo
                {
                    Name = ((char)nameChar).ToString(),
                    Address = (ushort)pointer
                };
                var valueAt = pointer + 3;

                if (type == BasicSysVars.TypeReal)
                {
                    info.Type = 'R';
                    info.Value = FormatReal(memory, valueAt);
                }
                else if (type == BasicSysVars.TypeInteger)
                {
                    info.Type = 'I';
                    info.Value = ((short)(memory[valueAt] | (memory[valueAt + 1] << 8))).ToString(CultureInfo.InvariantCulture);
                }
                else
                {
                    info.Type = 'S';
                    info.Value = ReadString(memory, valueAt);
                }

                variables.Add(info);
                pointer += type + 3;
            }

            return variables;
        }

        //The string value behind a descriptor: {length byte}{pointer word, little endian},
        //the pointer at the first content character of the tokenised payload.
        private static string ReadString(IIndexer memory, int valueAt)
        {
            var length = memory[valueAt];
            if (length > MaxStringLength)
                length = MaxStringLength;
            var pointer = memory[valueAt + 1] | (memory[valueAt + 2] << 8);
            if (length == 0 || pointer == 0)
                return "";

            var chars = new char[length];
            for (var i = 0; i < length; i++)
                chars[i] = (char)memory[pointer + i];
            return new string(chars);
        }

        //The stock ROM's real number: 4 bytes [b0][b1][b2][b3]. All-zero is 0. Otherwise
        //E = b3 - 0x81, sign = bit 7 of b2, and the 23-bit fraction is split 7/8/8 across
        //the bytes: F = (b2 & 0x7F)/2^7 + b1/2^15 + b0/2^23, value = +/- (1 + F) * 2^E.
        //Verified against 15 probe values, 0.001 to 65535; see the evidence note.
        public static double DecodeReal(IIndexer memory, int valueAt)
        {
            return DecodeRealBytes(memory[valueAt], memory[valueAt + 1], memory[valueAt + 2], memory[valueAt + 3]);
        }

        public static double DecodeRealBytes(byte b0, byte b1, byte b2, byte b3)
        {
            if (b0 == 0 && b1 == 0 && b2 == 0 && b3 == 0)
                return 0;

            var fraction = (b2 & 0x7F) / 128.0 + b1 / 32768.0 + b0 / 8388608.0;
            var exponent = b3 - 0x81;
            var magnitude = (1.0 + fraction) * Math.Pow(2.0, exponent);
            return (b2 & 0x80) != 0 ? -magnitude : magnitude;
        }

        //The decoded value as text: "0" for the all-zero special case, the shortest decimal
        //within storage precision otherwise; invariant culture so a decimal point is always
        //a dot.
        public static string FormatReal(IIndexer memory, int valueAt)
        {
            return FormatRealValue(DecodeReal(memory, valueAt));
        }

        //The 23-bit fraction truncates the decimals the user typed - 0.001 is stored as
        //0.0009999999310821295 - so the raw round-trip format would show that noise in the
        //watch window. Instead snap to the shortest decimal that is within one storage ULP
        //(2^-23 relative, doubled for margin): the stored value cannot distinguish it from
        //what was meant. Values with no such short decimal keep the 15-significant-digit
        //form.
        public static string FormatRealValue(double value)
        {
            if (value == 0)
                return "0";

            var ulpMargin = Math.Abs(value) * (2.0 / 4194304.0); // 2^-22, relative
            for (var digits = 1; digits <= 12; digits++)
            {
                var rounded = Math.Round(value, digits, MidpointRounding.AwayFromZero);
                if (Math.Abs(rounded - value) <= ulpMargin)
                    return rounded.ToString("R", CultureInfo.InvariantCulture);
            }
            return value.ToString("G15", CultureInfo.InvariantCulture);
        }
    }
}