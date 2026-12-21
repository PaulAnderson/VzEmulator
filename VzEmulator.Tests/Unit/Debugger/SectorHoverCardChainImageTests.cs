using Xunit;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Debugger
{
    using VzEmulator.Debugger;

    //The hover card's window onto a file's chain image. The image sits at a load
    //address, so the accessor speaks absolute addresses - and Size has to be the top
    //of that space, not the image's length, or callers that read to Size (the
    //disassembler, for one) stop before the image has even begun.
    public class SectorHoverCardChainImageTests
    {
        private static SectorHoverCard.ChainImageAccessor Accessor(int baseAddress)
        {
            var image = new byte[4];
            image[0] = 0xDE; image[1] = 0xAD; image[2] = 0xBE; image[3] = 0xEF;
            return new SectorHoverCard.ChainImageAccessor(image, baseAddress);
        }

        [Fact]
        [Trait("Category", Categories.Unit)]
        public void Size_SpansFromTheBaseAddressToTheTopOfTheImage()
        {
            //A file loaded at $C600 with a 126-byte chain: the mapped space runs
            //from $C600 to $C67E. Reporting the image's length instead put the
            //top of the space at $007E - inside nothing - and the disassembler
            //stopped with no rows when asked to start at $C666.
            var accessor = new SectorHoverCard.ChainImageAccessor(new byte[126], 0xC600);
            Assert.Equal(0xC600 + 126, accessor.Size);
        }

        [Fact]
        [Trait("Category", Categories.Unit)]
        public void Indexer_MapsAbsoluteAddressesOntoTheImage()
        {
            var accessor = Accessor(0xC600);

            Assert.Equal(0xDE, accessor[0xC600]);
            Assert.Equal(0xEF, accessor[0xC603]);
        }

        [Fact]
        [Trait("Category", Categories.Unit)]
        public void GetContents_SlicesFromTheBaseAddress()
        {
            var accessor = Accessor(0xC600);

            Assert.Equal(new byte[] { 0xAD, 0xBE }, accessor.GetContents(0xC601, 2));
        }
    }
}