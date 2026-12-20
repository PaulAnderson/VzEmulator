using Xunit;
using VzEmulator.Peripherals;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Peripherals
{
    //The video RAM device: one 0x800-byte page per bank switch bank, addressed
    //through a latch, plus the copy that brings the machine's main memory view
    //of the screen up to date.
    public class VideoMemoryTests
    {
        private const ushort First = 0x7000;
        private const ushort Last = 0x77FF;
        private const int BankSize = 0x800;

        private readonly FakeMemoryAccessor _memory = new FakeMemoryAccessor(0x10000);
        private readonly FakeLatchValue _latch = new FakeLatchValue();
        private readonly VideoMemory _video;

        public VideoMemoryTests()
        {
            _video = new VideoMemory(_memory, _latch);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void TheDevice_OwnsOnePagePerBank_AndClaimsTheVideoRange()
        {
            Assert.Equal(First, _video.MemoryRange.Item1);
            Assert.Equal(Last, _video.MemoryRange.Item2);
            Assert.Null(_video.PortRange);
            //Two bits of bank select -> four pages.
            Assert.Equal(BankSize * 4, _video.Content.Length);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void BankSelectFollowsTheLatchMaskedToTwoBits()
        {
            _latch.Value = 0x02;
            Assert.Equal(2, _video.BankSelect);

            //The extra bits of the latch are not bank select at all.
            _latch.Value = 0xFE;
            Assert.Equal(2, _video.BankSelect);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void WriteAndRead_InBankZero_UseTheFirstPage()
        {
            Assert.False(_video.HandleMemoryWrite(First, 0xAA));   //writes always report "not mine"

            Assert.Equal(0xAA, _video.Content[0]);
            Assert.Equal((byte)0xAA, _video.HandleMemoryRead(First));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void ReadsOutsideTheVideoRange_AnswerNull()
        {
            Assert.Null(_video.HandleMemoryRead(First - 1));
            Assert.Null(_video.HandleMemoryRead(Last + 1));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void WritesOutsideTheVideoRange_AreIgnored()
        {
            _video.HandleMemoryWrite(First, 0xAA);

            _video.HandleMemoryWrite(First - 1, 0x55);
            _video.HandleMemoryWrite(Last + 1, 0x55);

            Assert.Equal(0xAA, _video.Content[0]);
            Assert.Equal(0, _video.Content[BankSize]);   //bank one stayed clean
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void WithExtendedGraphics_On_EachBankIsItsOwnPage()
        {
            _latch.Value = 1;
            _video.HandleMemoryWrite(First, 0xBB);

            Assert.Equal(0xBB, _video.Content[BankSize]);
            Assert.Equal((byte)0xBB, _video.HandleMemoryRead(First));
            Assert.Equal(0, _video.Content[0]);   //bank zero is untouched

            _latch.Value = 2;
            _video.HandleMemoryWrite(First, 0xCC);
            Assert.Equal(0xCC, _video.Content[BankSize * 2]);

            //Switching back shows the pages kept their own contents.
            _latch.Value = 0;
            Assert.Equal((byte)0, _video.HandleMemoryRead(First));
            _latch.Value = 1;
            Assert.Equal((byte)0xBB, _video.HandleMemoryRead(First));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void WithExtendedGraphics_Off_EveryBankAliasesTheFirstPage()
        {
            _video.ExtendedGraphicsEnabled = false;
            _latch.Value = 2;

            _video.HandleMemoryWrite(First, 0xDD);

            Assert.Equal(0xDD, _video.Content[0]);
            Assert.Equal((byte)0xDD, _video.HandleMemoryRead(First));
            Assert.Equal(0, _video.Content[BankSize * 2]);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void UpdateVideoMemoryFromMainMemory_CopiesTheScreenPage()
        {
            for (var i = 0; i <= 0x1FF; i++)
                _memory[First + i] = (byte)(i + 1);

            _video.UpdateVideoMemoryFromMainMemory();

            for (var i = 0; i <= 0x1FF; i++)
                Assert.Equal((byte)(i + 1), _video.Content[i]);
            //The copy stops at the video page; the rest of bank zero is left alone.
            Assert.Equal(0, _video.Content[0x200]);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Reset_LeavesTheContentsAlone()
        {
            _video.HandleMemoryWrite(First, 0x7E);

            _video.Reset();

            Assert.Equal((byte)0x7E, _video.HandleMemoryRead(First));
        }
    }
}