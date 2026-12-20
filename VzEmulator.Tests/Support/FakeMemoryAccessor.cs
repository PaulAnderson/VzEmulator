using System;

namespace VzEmulator.Tests.Support
{
    //A plain byte-array memory implementing the same indexer contract the real
    //memory stack presents to peripherals and the debugger - for tests that only
    //need addressable bytes and no bus behaviour.
    internal sealed class FakeMemoryAccessor : IMemoryAccessor
    {
        private readonly byte[] _contents;

        public FakeMemoryAccessor(int size)
        {
            _contents = new byte[size];
        }

        public FakeMemoryAccessor(byte[] contents)
        {
            if (contents == null)
                throw new ArgumentNullException(nameof(contents));
            _contents = (byte[])contents.Clone();
        }

        public int Size => _contents.Length;

        public byte this[int address]
        {
            get { return _contents[address]; }
            set { _contents[address] = value; }
        }

        public byte[] GetContents(int startAddress, int length)
        {
            var result = new byte[length];
            for (int i = 0; i < length; i++)
                result[i] = _contents[startAddress + i];
            return result;
        }

        public void SetContents(int startAddress, byte[] contents, int startIndex = 0, int? length = null)
        {
            int count = length ?? contents.Length - startIndex;
            for (int i = 0; i < count; i++)
                _contents[startAddress + i] = contents[startIndex + i];
        }
    }
}