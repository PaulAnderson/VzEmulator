namespace VzEmulator.Debug
{
    //Where the BASIC program sits in memory and what its bytes look like, so the merged
    //window can tell whether memory changed without re-reading the whole program.
    //
    //The window polls this rather than re-reading the listing every tick: ReadBasicProgramText
    //builds a keyword table from the ROM image and detokenises the payload, which is far too
    //heavy at 10 Hz. The fingerprint is a couple of word reads plus one pass over the bytes.
    public struct BasicProgramSnapshot
    {
        //Where the tokenised payload starts and ends. Inclusive of End, the way
        //MachinePresenter.ReadBasicProgramLines reads the range.
        public ushort Start;
        public ushort End;

        //FNV-1a over the payload bytes (see BasicProgramFingerprint).
        public int Hash;

        //The snapshot for "no program loaded". Start == 0, matching the presenter's own
        //guard, so a fresh window and a cleared machine compare equal.
        public static BasicProgramSnapshot Empty
        {
            get { return new BasicProgramSnapshot(); }
        }

        //Field-wise. Deliberately *not* a reference-equality shortcut: the point is that two
        //snapshots of different payloads differ even when they sit at the same addresses.
        public bool Equals(BasicProgramSnapshot other)
        {
            return Start == other.Start && End == other.End && Hash == other.Hash;
        }

        public override bool Equals(object obj)
        {
            return obj is BasicProgramSnapshot && Equals((BasicProgramSnapshot)obj);
        }

        public override int GetHashCode()
        {
            return Start ^ ((int)End << 5) ^ Hash;
        }
    }

    //The fingerprint itself: FNV-1a, 32-bit. Chosen for being a dozen lines with no
    //dependencies rather than for its distribution - it only has to answer "did these bytes
    //change", and it is compared against a stored value, never used as a lookup key.
    public static class BasicProgramFingerprint
    {
        private const uint OffsetBasis = 2166136261;
        private const uint Prime = 16777619;

        public static int Of(byte[] payload)
        {
            if (payload == null)
                return unchecked((int)OffsetBasis);

            var hash = OffsetBasis;
            for (var i = 0; i < payload.Length; i++)
            {
                hash ^= payload[i];
                hash *= Prime;
            }
            return (int)hash;
        }
    }
}