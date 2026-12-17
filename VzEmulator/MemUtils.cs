using System;

namespace VzEmulator
{
    internal class MemUtils
    {
        //The smallest word the decoded byte view will call a pointer candidate. Below it a word
        //is far more likely to be two unrelated bytes than an address. Tunable by eye: the view
        //highlights whatever passes, so this is the dial for how noisy the highlighting is.
        internal const int MinPointerValue = 0x0100;

        //A word within this many bytes of the row's own start address is excluded: a table that
        //points at itself or its own neighbourhood is data about the table, not a pointer, and
        //excluding it removes the commonest false positive.
        internal const int PointerSelfExclusion = 16;

        //A run shorter than this is noise in binary data. Four is where "this is a string"
        //starts being obvious.
        internal const int MinStringRun = 4;

        public IIndexer Memory;

        public MemUtils(IIndexer memory)
        {
            Memory = memory;
        }

        public byte GetByteAtAddress(ushort address)
        {
            return Memory[address];
        }
        public void SetByteAtAddress(ushort address,byte value)
        {
            Memory[address]=value;
        }
        public ushort GetWordAtAddress(ushort address)
        {
            var result = (ushort)(Memory[address+1] << 8 | Memory[address]);
            return result;
        }
        public void SetWordAtAddress(ushort address,ushort value)
        {
            Memory[address] = (byte)(value & 0xFF);
            Memory[address+1] = (byte)((value & 0xFF00) >> 8);
        }

        public void SetSWordAtAddress(ushort address, short value)
        {
            byte[] bytes = BitConverter.GetBytes(value);
            Memory[address] = bytes[0];
            Memory[address + 1] = bytes[1];
        }
 
        public  short GetSWordAtAddress(ushort address)
        {
            byte[] bytes = new byte[2] { Memory[address], Memory[address + 1] };
            return BitConverter.ToInt16(bytes, 0);
        }

        //A 16-bit word the way the Z80 reads one: little endian, low byte first. Static rather
        //than a method on MemUtils because the byte view redraws a hundred times a second and
        //should not allocate an accessor to do it. IIndexer is indexed by int, which is what
        //the render loop's address already is.
        public static ushort WordAt(IIndexer memory, int address)
        {
            return (ushort)(memory[address] | (memory[address + 1] << 8));
        }

        //Whether a byte is a printable ASCII character. The column in the decoded view is a
        //memory dump, so the point is to see the bytes a program actually stored, deliberately
        //not char classification.
        //
        //Note this reads raw memory: video RAM (0x7000-0x77FF) holds the VZ's display codes,
        //not ASCII, so over that range the column will show noise. The display-code inverse
        //used elsewhere must not be applied here - it would corrupt genuine ASCII bytes in
        //the 0x60-0x7E range in ordinary memory.
        public static bool IsPrintable(byte value)
        {
            return value >= 0x20 && value <= 0x7E;
        }

        //Whether a word could be an address. Deliberately weak, and a code comment is the right
        //place to say so: in a 64 KB space almost every nonzero word "could be" an address, so
        //the highlight is a salience aid - on disk images and large-memory views, where the
        //size filter actually bites - rather than a proven pointer. The real fix, counting how
        //many other words point at each candidate, is feature F57's territory and out of scope.
        public static bool IsPointerCandidate(ushort word, int memorySize, int ownAddress)
        {
            if (word == 0) return false;
            if (word < MinPointerValue) return false;
            if (word >= memorySize) return false;
            if (System.Math.Abs(word - ownAddress) <= PointerSelfExclusion) return false;
            return true;
        }

        //Marks which bytes of a window start or continue a printable run of at least
        //MinStringRun bytes. The scan runs over the whole window rather than each row's bytes,
        //because a string that straddles a row boundary is exactly the case a per-row scan
        //misses. The flags array is caller-owned and reused, so it is cleared here rather than
        //reallocating a hundred times a second.
        public static void MarkPrintableRuns(IIndexer memory, int startAddress, int length, bool[] flags)
        {
            for (var i = 0; i < length; i++)
                flags[i] = false;

            var run = 0;
            for (var i = 0; i <= length; i++)
            {
                //One past the end reads as "not printable" so a run that ends at the window's
                //edge is still marked at its start.
                var printable = i < length && IsPrintable(memory[startAddress + i]);
                if (printable)
                {
                    run++;
                    continue;
                }

                if (run >= MinStringRun)
                {
                    //Mark the whole run, not just its last byte, so the highlight covers the
                    //string in the ASCII column.
                    for (var j = i - run; j < i; j++)
                        flags[j] = true;
                }
                run = 0;
            }
        }

        public static ushort StringToByte(String str)
        {
            if (str.ToLower().StartsWith("0x"))
            {
                str = str.Substring(2);
                return ushort.Parse(str, System.Globalization.NumberStyles.HexNumber);
            }
            else
            {
                return ushort.Parse(str, System.Globalization.NumberStyles.AllowTrailingWhite | System.Globalization.NumberStyles.AllowLeadingWhite);
            }
        }
        public static ushort StringToUShort(String str)
        {
            if (str.ToLower().StartsWith("0x") ) {
                str = str.Substring(2);
                    return ushort.Parse(str, System.Globalization.NumberStyles.HexNumber);
            } else {
                try
                {
                    return ushort.Parse(str, System.Globalization.NumberStyles.AllowTrailingWhite | System.Globalization.NumberStyles.AllowLeadingWhite);
                } catch   
                {
                    return ushort.Parse(str, System.Globalization.NumberStyles.HexNumber);
                }
            }
        }
        public static short StringToShort(String str)
        {
            if (str.ToLower().StartsWith("0x"))
            {
                str = str.Substring(2);
                return short.Parse(str, System.Globalization.NumberStyles.HexNumber);
            }
            else
            {
                return short.Parse(str, System.Globalization.NumberStyles.AllowTrailingWhite | System.Globalization.NumberStyles.AllowLeadingWhite);
            }
        }

        public ushort SaveRegistersToMemory(IRegisters registers, ushort startAddress)
        {
            ushort address = startAddress;
            SetSWordAtAddress(address, registers.AF);
            address += 2;
            SetSWordAtAddress(address, registers.BC);
            address += 2;
            SetSWordAtAddress(address, registers.DE);
            address += 2;
            SetSWordAtAddress(address, registers.HL);
            address += 2;
            SetSWordAtAddress(address, registers.IX);
            address += 2;
            SetSWordAtAddress(address, registers.IY);
            address += 2;
            SetSWordAtAddress(address, registers.SP);
            address += 2;
            SetWordAtAddress(address, registers.PC);
            address += 2;
            SetSWordAtAddress(address, registers.AltAF);
            address += 2;
            SetSWordAtAddress(address, registers.AltBC);
            address += 2;
            SetSWordAtAddress(address, registers.AltDE);
            address += 2;
            SetSWordAtAddress(address, registers.AltHL);
            return address;
        }

        public ushort LoadRegistersFromMemory(IRegisters registers, ushort startAddress)
        {
            ushort address = startAddress;
            registers.AF = GetSWordAtAddress(address);
            address += 2;
            registers.BC = GetSWordAtAddress(address);
            address += 2;
            registers.DE = GetSWordAtAddress(address);
            address += 2;
            registers.HL = GetSWordAtAddress(address);
            address += 2;
            registers.IX = GetSWordAtAddress(address);
            address += 2;
            registers.IY = GetSWordAtAddress(address);
            address += 2;
            registers.SP = GetSWordAtAddress(address);
            address += 2;
            registers.PC = GetWordAtAddress(address);
            address += 2;
            registers.AltAF = GetSWordAtAddress(address);
            address += 2;
            registers.AltBC = GetSWordAtAddress(address);
            address += 2;
            registers.AltDE = GetSWordAtAddress(address);
            address += 2;
            registers.AltHL = GetSWordAtAddress(address);
            return address;
        }
    }
}
