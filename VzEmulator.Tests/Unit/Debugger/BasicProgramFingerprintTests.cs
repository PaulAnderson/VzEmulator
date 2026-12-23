using Xunit;
using VzEmulator.Debug;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Debugger
{
    //The merged window polls a snapshot of the program in memory to decide whether to refresh
    //its text. The fingerprint is what makes that possible without re-reading and
    //detokenising the whole payload every tick.
    public class BasicProgramFingerprintTests
    {
        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Of_SameBytes_SameHash()
        {
            Assert.Equal(BasicProgramFingerprint.Of(new byte[] { 1, 2, 3 }),
                         BasicProgramFingerprint.Of(new byte[] { 1, 2, 3 }));
            Assert.Equal(BasicProgramFingerprint.Of(new byte[] { 0x10, 0x20 }),
                         BasicProgramFingerprint.Of(new byte[] { 0x10, 0x20 }));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Of_DifferentBytes_DifferentHash()
        {
            Assert.NotEqual(BasicProgramFingerprint.Of(new byte[] { 1, 2, 3 }),
                            BasicProgramFingerprint.Of(new byte[] { 1, 2, 4 }));
            Assert.NotEqual(BasicProgramFingerprint.Of(new byte[] { 1, 2, 3 }),
                            BasicProgramFingerprint.Of(new byte[] { 1, 2, 3, 0 }));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Of_EmptyPayload_HashesToTheBasis()
        {
            Assert.Equal(unchecked((int)2166136261), BasicProgramFingerprint.Of(new byte[0]));
            Assert.Equal(BasicProgramFingerprint.Of(new byte[0]), BasicProgramFingerprint.Of(null));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Snapshot_DiffersWhenHashDiffersAtSameAddresses()
        {
            //The bug the old start-word-only check had: Tokenise & Load always writes at the
            //same address, so retokenising the same program in place left the start word
            //untouched and the window silently stale. Same addresses, different bytes must
            //not compare equal.
            var a = new BasicProgramSnapshot { Start = 0x4000, End = 0x40FF, Hash = 111 };
            var b = new BasicProgramSnapshot { Start = 0x4000, End = 0x40FF, Hash = 222 };

            Assert.False(a.Equals(b));
            Assert.NotEqual(a.GetHashCode(), b.GetHashCode());
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Snapshot_DiffersWhenTheRangeMoves()
        {
            var a = new BasicProgramSnapshot { Start = 0x4000, End = 0x40FF, Hash = 111 };
            Assert.False(a.Equals(new BasicProgramSnapshot { Start = 0x4100, End = 0x40FF, Hash = 111 }));
            Assert.False(a.Equals(new BasicProgramSnapshot { Start = 0x4000, End = 0x41FF, Hash = 111 }));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Snapshot_EmptyComparesToEmpty()
        {
            Assert.Equal(0, BasicProgramSnapshot.Empty.Start);
            Assert.True(BasicProgramSnapshot.Empty.Equals(new BasicProgramSnapshot()));
            Assert.True(BasicProgramSnapshot.Empty.Equals(BasicProgramSnapshot.Empty));
        }
    }
}