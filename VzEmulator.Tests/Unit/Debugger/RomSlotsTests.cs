using System;
using System.Collections.Generic;
using Xunit;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Debugger
{
    //RomSlots decides what bytes land where in the 0x6800 image the machine boots
    //from: main ROM at 0, DOS at 0x4000, extra at 0x6000, with clamping and overlap
    //reporting. These tests use an injectable reader, so no disk is touched.
    public class RomSlotsTests
    {
        private static RomSlots Slots(params (string name, byte[] content)[] files)
        {
            var table = new Dictionary<string, byte[]>();
            foreach (var file in files)
                table[file.name] = file.content;
            return new RomSlots(path => table.TryGetValue(path, out var content) ? content : null);
        }

        private static byte[] Fill(int size, byte value)
        {
            var bytes = new byte[size];
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = value;
            return bytes;
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void SetMain_StoresWhatTheReaderReturns()
        {
            var slots = Slots(("main.rom", Fill(0x100, 0xAA)));

            slots.SetMain("main.rom");

            Assert.True(slots.MainLoaded);
            Assert.Equal(0x100, slots.MainLength);
            Assert.Equal("main.rom", slots.MainFileName);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void SetMain_NoFileName_LoadsNothing()
        {
            var slots = Slots();

            slots.SetMain(null);

            Assert.False(slots.MainLoaded);
            Assert.Equal(0, slots.MainLength);
            Assert.Null(slots.MainFileName);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void SetMain_MissingFile_IsRejected()
        {
            var slots = Slots();   // the reader returns null for everything

            var ex = Assert.Throws<ArgumentException>(() => slots.SetMain("nope.rom"));

            Assert.Contains("empty", ex.Message);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void SetMain_TooLargeForTheSocket_IsRejected()
        {
            var slots = Slots(("big.rom", Fill(0x6801, 0xAA)));

            var ex = Assert.Throws<ArgumentException>(() => slots.SetMain("big.rom"));

            Assert.Contains("too large", ex.Message);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void SetDos_TooLargeForTheSocket_IsRejected()
        {
            var slots = Slots(("dos.rom", Fill(0x2801, 0xBB)));

            var ex = Assert.Throws<ArgumentException>(() => slots.SetDos("dos.rom"));

            Assert.Contains("too large", ex.Message);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void SetExtra_TooLargeForTheSocket_IsRejected()
        {
            var slots = Slots(("extra.rom", Fill(0x801, 0xCC)));

            var ex = Assert.Throws<ArgumentException>(() => slots.SetExtra("extra.rom"));

            Assert.Contains("too large", ex.Message);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void BuildImage_DosOff_PacksMainAndZeroesTheRest()
        {
            var slots = Slots(("main.rom", Fill(0x2000, 0xAA)));
            slots.SetMain("main.rom");

            byte[] image = slots.BuildImage(false);

            Assert.Equal(0x6800, image.Length);
            Assert.Equal(0xAA, image[0]);
            Assert.Equal(0xAA, image[0x1FFF]);
            Assert.Equal(0x00, image[0x2000]);
            Assert.Equal(0x00, image[0x4000]);
            Assert.Equal(0x00, image[0x67FF]);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void BuildImage_DosOn_OverlaysDosAtItsSocket()
        {
            var slots = Slots(("main.rom", Fill(0x2000, 0xAA)), ("dos.rom", Fill(0x2000, 0xBB)));
            slots.SetMain("main.rom");
            slots.SetDos("dos.rom");

            byte[] image = slots.BuildImage(true);

            Assert.Equal(0xAA, image[0]);
            Assert.Equal(0xBB, image[0x4000]);
            Assert.Equal(0xBB, image[0x5FFF]);
            Assert.Equal(0x00, image[0x6000]);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void BuildImage_DosOff_ClearsTheDosAreaEvenWhenMainSpillsIntoIt()
        {
            var slots = Slots(("main.rom", Fill(0x6800, 0xCC)), ("dos.rom", Fill(0x2000, 0xBB)));
            slots.SetMain("main.rom");
            slots.SetDos("dos.rom");

            byte[] image = slots.BuildImage(false);

            Assert.Equal(0xCC, image[0x1000]);
            Assert.Equal(0xCC, image[0x3FFF]);
            Assert.Equal(0x00, image[0x4000]);   // cleared even though main covers it
            Assert.Equal(0x00, image[0x5FFF]);
            Assert.Equal(0xCC, image[0x6000]);
            Assert.Equal(0xCC, image[0x67FF]);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void BuildImage_PacksExtraAtItsSocket()
        {
            var slots = Slots(("extra.rom", Fill(0x800, 0xDD)));
            slots.SetExtra("extra.rom");

            byte[] image = slots.BuildImage(false);

            Assert.Equal(0x00, image[0x5FFF]);
            Assert.Equal(0xDD, image[0x6000]);
            Assert.Equal(0xDD, image[0x67FF]);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void DosOverwritesMainRom_DependsOnMainLengthAndDosPresence()
        {
            var withDos = Slots(("main.rom", Fill(0x6800, 0xAA)), ("dos.rom", Fill(0x100, 0xBB)));
            withDos.SetMain("main.rom");
            withDos.SetDos("dos.rom");
            Assert.True(withDos.DosOverwritesMainRom);

            var smallMain = Slots(("main.rom", Fill(0x1000, 0xAA)), ("dos.rom", Fill(0x100, 0xBB)));
            smallMain.SetMain("main.rom");
            smallMain.SetDos("dos.rom");
            Assert.False(smallMain.DosOverwritesMainRom);

            var noDos = Slots(("main.rom", Fill(0x6800, 0xAA)));
            noDos.SetMain("main.rom");
            Assert.False(noDos.DosOverwritesMainRom);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void MainBytesIntoDosArea_CountsTheOverlap()
        {
            var big = Slots(("main.rom", Fill(0x6800, 0xAA)));
            big.SetMain("main.rom");
            Assert.Equal(0x2000, big.MainBytesIntoDosArea(true));

            var medium = Slots(("main.rom", Fill(0x5000, 0xAA)));
            medium.SetMain("main.rom");
            Assert.Equal(0x1000, medium.MainBytesIntoDosArea(true));

            var small = Slots(("main.rom", Fill(0x1000, 0xAA)));
            small.SetMain("main.rom");
            Assert.Equal(0, small.MainBytesIntoDosArea(true));
            Assert.Equal(0, small.MainBytesIntoDosArea(false));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void MainBytesIntoExtraArea_CountsTheOverlap()
        {
            var big = Slots(("main.rom", Fill(0x6800, 0xAA)));
            big.SetMain("main.rom");
            Assert.Equal(0x800, big.MainBytesIntoExtraArea);

            var small = Slots(("main.rom", Fill(0x1000, 0xAA)));
            small.SetMain("main.rom");
            Assert.Equal(0, small.MainBytesIntoExtraArea);

            Assert.Equal(0, Slots().MainBytesIntoExtraArea);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void DosBytesIntoExtraArea_CountsTheOverlap()
        {
            var full = Slots(("dos.rom", Fill(0x2800, 0xBB)));
            full.SetDos("dos.rom");
            Assert.Equal(0x800, full.DosBytesIntoExtraArea(true));

            var exact = Slots(("dos.rom", Fill(0x2000, 0xBB)));
            exact.SetDos("dos.rom");
            Assert.Equal(0, exact.DosBytesIntoExtraArea(true));
            Assert.Equal(0, exact.DosBytesIntoExtraArea(false));
        }
    }
}