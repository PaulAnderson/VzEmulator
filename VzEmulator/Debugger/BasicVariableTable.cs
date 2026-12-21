using System;
using System.Collections.Generic;
using System.Globalization;

namespace VzEmulator.Debug
{
    //One variable as the watch window shows it: bare name (no $ or %), type character
    //'R' real, 'I' integer, 'S' string, the decoded value, and the entry's address. An
    //array contributes one info per element, distinguished by Subscript - "" for scalars,
    //"(1)" or "(1,2)" for elements, so the display name reads D(1), A$(2), ...
    public class BasicVariableInfo
    {
        public string Name;
        public char Type;
        public string Value;
        public ushort Address;       //the entry header's address (what the Addr column shows)
        public ushort ValueAddress;  //where the value bytes live - the writers' target.
                                     //Equals Address for array elements; for scalars the
                                     //value starts at entry+3, after type, 00 and name.
        public ushort EntryAddress;  //the array header this element belongs to; for scalars, Address
        public string Subscript;

        //The name the way BASIC writes it, for pin lists and the like.
        public string DisplayName
        {
            get { return Name + (Type == 'S' ? "$" : Type == 'I' ? "%" : "") + (Subscript ?? ""); }
        }
    }

    //Reads the BASIC variable area of the stock ROM. There is no linked chain: entries live
    //in a flat area starting at the address *pointed to* by BasicSysVars.VariableAreaStart
    //(the pointer word stored at 0x78F9), scanned linearly up to the creation watermark
    //(the word stored at 0x78FD).
    //Scalar entries are [type][00][name char] with the value immediately after at entry+3;
    //stride = type + 3 = 7 on the stock ROM.
    //Array entries (probed on the stock ROM) share the first three bytes and continue
    //[size word][dimension count][size words, one per dimension], with the elements at
    //entry+6+2*dims: [size word] = elemBytes*total + 1 + 2*dims where total is the product
    //of the dimension sizes and elemBytes is 2 (integer), 3 (string descriptor) or 4 (real);
    //the first index varies fastest (D(2,2) stores (0,0),(1,0),(2,0),(0,1),... in that
    //order). Element strings are {length}{pointer word} descriptors that - like scalar
    //strings - may point straight into the tokenised program text when assigned from a
    //literal, so reading them never writes.
    //Evidence: "Tech Info\BASIC Variables and Line Tracking.md".
    public static class BasicVariableTable
    {
        //Collect every variable from the live machine. The area start and the creation
        //watermark are pointer *words*: resolve them through the slots at 0x78F9/0x78FD
        //the way FileHandler and the ROM itself use them - walking the pointer slots
        //instead would read the pointer's low byte as an entry's type byte and stop at
        //once, showing no variables at all.
        public static List<BasicVariableInfo> Collect(IIndexer memory)
        {
            var areaStart = MemUtils.WordAt(memory, BasicSysVars.VariableAreaStart);
            var watermark = MemUtils.WordAt(memory, BasicSysVars.CreationWatermark);
            if (watermark <= areaStart)
                return new List<BasicVariableInfo>();
            return Walk(memory, areaStart, watermark);
        }
        //Hard caps so a corrupt or misjudged area can't hang the UI refresh timer: the walk
        //stops and returns what it collected so far.
        public const int MaxEntries = 512;

        //A string descriptor's length byte is one byte anyway; this is the same bound made
        //explicit for the copy loop.
        public const int MaxStringLength = 255;

        //The most dimensions a BASIC array can have that we will accept; more would mean
        //we have misread an entry header.
        public const int MaxDimensions = 8;

        //Walk the variable area and decode every entry found. Arrays contribute one row per
        //element (subscript "(0)", "(1)", ...). Returns an empty list when the area looks
        //empty; returns what it has when the area stops making sense (unknown type byte,
        //stride runs off the end, entry-count cap) rather than throwing or looping forever.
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

                var name = ((char)nameChar).ToString();
                var next = TryWalkArray(memory, pointer, end, name, type, variables);
                if (next != pointer) //an array decoded: continue from where its elements end
                {
                    pointer = next;
                    continue;
                }

                var valueAt = pointer + 3;
                var info = new BasicVariableInfo
                {
                    Name = name,
                    Address = (ushort)pointer,
                    ValueAddress = (ushort)valueAt,
                    EntryAddress = (ushort)pointer,
                    Subscript = ""
                };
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

        //Try to read an entry at pointer as an array and add one row per element to
        //variables. Returns the address of the next entry when it decoded, or pointer
        //unchanged when it is not an array - in which case the caller falls back to the
        //scalar decode, whose 7-byte stride would have run into the array's body anyway.
        //The validation is strict (size word, dimension count, dimension sizes, the W
        //check, the watermark bound) so a scalar whose following bytes happen to look
        //like a header cannot pass.
        private static int TryWalkArray(IIndexer memory, int pointer, int end, string name, int type, List<BasicVariableInfo> variables)
        {
            //The header is [type][00][name][W word][dims][size words ×dims], so the W word
            //and dims byte must be inside the walk bound before we can trust them.
            if (pointer + 6 > end)
                return pointer;

            var size = memory[pointer + 3] | (memory[pointer + 4] << 8);
            var dims = memory[pointer + 5];
            if (dims < 1 || dims > MaxDimensions)
                return pointer;

            var elemBytes = type == BasicSysVars.TypeInteger ? 2 : type == BasicSysVars.TypeString ? 3 : 4;

            //The size words: one per dimension, all >= 1.
            var sizes = new int[dims];
            var total = 1L;
            for (var d = 0; d < dims; d++)
            {
                var at = pointer + 6 + 2 * d;
                if (at + 1 >= end)
                    return pointer;
                var s = memory[at] | (memory[at + 1] << 8);
                if (s < 1)
                    return pointer;
                sizes[d] = s;
                total *= s;
                if (total > 262144)
                    return pointer; //absurd product: not an array we can walk
            }

            //The entry's declared size word must match the element block exactly:
            //W = elemBytes*total + 1 + 2*dims.
            if (size != elemBytes * (int)total + 1 + 2 * dims)
                return pointer;

            var dataStart = pointer + 6 + 2 * dims;
            if (dataStart + (long)elemBytes * total > end)
                return pointer; //elements would run past the walk bound

            //Slot = d0 + s0*d1 + s0*s1*d2 + ...: the first index varies fastest, so
            //dimension d's divisor is the product of the sizes to its LEFT.
            var strides = new int[dims];
            var strideProduct = 1L;
            for (var d = 0; d < dims; d++)
            {
                strides[d] = (int)strideProduct;
                strideProduct *= sizes[d];
            }

            for (var i = 0; i < total; i++)
            {
                var at = dataStart + (int)((long)i * elemBytes);
                var info = new BasicVariableInfo
                {
                    Name = name,
                    Address = (ushort)at,
                    ValueAddress = (ushort)at,
                    EntryAddress = (ushort)pointer,
                    Subscript = BuildSubscript(strides, sizes, i)
                };
                DecodeValue(info, memory, type, at);
                variables.Add(info);
            }

            return dataStart + (int)((long)elemBytes * total);
        }

        //The element's value text, given the entry's type byte.
        private static void DecodeValue(BasicVariableInfo info, IIndexer memory, int type, int valueAt)
        {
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
        }

        //"(1,2)" style subscript for element index i, or "" when the strides are bogus
        //(which validation should have already ruled out).
        private static string BuildSubscript(int[] strides, int[] sizes, int index)
        {
            if (strides.Length == 1)
                return "(" + (index / strides[0]) + ")";

            var parts = new string[strides.Length];
            for (var d = 0; d < strides.Length; d++)
                parts[d] = ((index / strides[d]) % sizes[d]).ToString(CultureInfo.InvariantCulture);
            return "(" + string.Join(",", parts) + ")";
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
        //EncodeReal is the inverse, for writing a value back from the debugger.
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

        //Write a value back into the variable area, for the debugger's edit cell. The
        //machine is stopped when these run, so nothing is racing; the checks are about not
        //writing something the ROM would trip over (an out-of-range real, a string longer
        //than the space the entry has, a string edit that would corrupt the program text).
        //False means "not applied, and here's why not" - the caller reports it to the user
        //and re-reads the value.

        //An integer: two bytes, little endian, any short is exactly representable.
        public static bool TrySetInteger(IIndexer memory, int address, short value)
        {
            memory[address] = (byte)(value & 0xFF);
            memory[address + 1] = (byte)(value >> 8);
            return true;
        }

        //A real, re-encoded into the stock exponent form. Returns false when the value
        //needs an exponent the 4-byte form cannot hold (|value| outside about 2^-126 .. 2^126).
        public static bool TrySetReal(IIndexer memory, int address, double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                return false;

            if (value == 0)
            {
                memory[address] = 0;
                memory[address + 1] = 0;
                memory[address + 2] = 0;
                memory[address + 3] = 0;
                return true;
            }

            var negative = value < 0;
            var magnitude = Math.Abs(value);

            //E = floor(log2 |value|), corrected for the log's rounding, and the fraction
            //F = |value|/2^E - 1 scaled to the 23 bits the format has. The rounding of F
            //can reach a full 2^23, which rolls into one more exponent.
            var exponent = (int)Math.Floor(Math.Log(magnitude, 2.0));
            var fraction = magnitude / Math.Pow(2.0, exponent) - 1.0;
            var fractionBits = (long)Math.Round(fraction * 8388608.0, MidpointRounding.ToEven);
            if (fractionBits == 8388608)
            {
                fractionBits = 0;
                exponent++;
            }

            var exponentByte = exponent + 0x81;
            if (exponentByte < 1 || exponentByte > 0xFF)
                return false;

            memory[address] = (byte)(fractionBits & 0xFF);
            memory[address + 1] = (byte)((fractionBits >> 8) & 0xFF);
            memory[address + 2] = (byte)(((int)fractionBits >> 16) & 0x7F | (negative ? 0x80 : 0));
            memory[address + 3] = (byte)exponentByte;
            return true;
        }

        //A string, overwritten in place. The edit must fit the space the current string
        //occupies (we only ever shrink or pad up to it), and the descriptor's pointer must
        //not land in the tokenised program text - the ROM shares literal strings between
        //the program text and every assignment of that literal, so writing there would
        //corrupt the program. programStart/programEnd are the text's word bounds (the
        //start word at 0x78A4 through the area start word at 0x78F9).
        public static bool TrySetString(IIndexer memory, int descriptorAt, int programStart, int programEnd, string text)
        {
            if (text == null)
                return false;
            if (text.Length > MaxStringLength)
                return false;

            var currentLength = memory[descriptorAt];
            var dataPointer = memory[descriptorAt + 1] | (memory[descriptorAt + 2] << 8);
            if (dataPointer == 0)
                return false; //an empty string descriptor has no data area to write into
            if (programStart <= dataPointer && dataPointer < programEnd)
                return false; //would edit the program's own text
            if (text.Length > currentLength)
                return false; //no room past the old string's end

            for (var i = 0; i < text.Length; i++)
                memory[dataPointer + i] = (byte)text[i];
            memory[descriptorAt] = (byte)text.Length;
            return true;
        }
    }
}