using System;
using VzEmulator;

namespace VzDisasm
{
    // An IMemoryAccessor over a plain byte array: the offline disassembler's view of
    // memory, and the sidecar's embedded image once decoded. Reads outside the array
    // give zero, the same answer Z80Disassembler itself gives, so a walk stops where
    // the memory stops instead of throwing.
    public class ByteArrayMemoryAccessor : IMemoryAccessor
    {
        private readonly byte[] data;

        public ByteArrayMemoryAccessor(byte[] data)
        {
            this.data = data;
        }

        public int Size
        {
            get { return data.Length; }
        }

        public byte this[int address]
        {
            get
            {
                if (address < 0 || address >= data.Length)
                    return 0;
                return data[address];
            }
            set
            {
                if (address < 0 || address >= data.Length)
                    return;
                data[address] = value;
            }
        }

        public byte[] GetContents(int startAddress, int length)
        {
            var contents = new byte[length];
            var available = Math.Min(length, data.Length - startAddress);
            if (available > 0)
                Array.Copy(data, startAddress, contents, 0, available);
            return contents;
        }

        public void SetContents(int startAddress, byte[] contents, int startIndex = 0, int? length = null)
        {
            var count = length ?? contents.Length - startIndex;
            Array.Copy(contents, startIndex, data, startAddress, count);
        }
    }
}