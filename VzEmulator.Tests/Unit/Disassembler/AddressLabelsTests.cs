using Xunit;
using VzEmulator.Debug;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Unit.Disassembler
{
    public class AddressLabelsTests
    {
        [Trait("Category", Categories.Unit)]
        [Fact]
        public void FreshLabels_HoldNothing()
        {
            var labels = new AddressLabels();

            Assert.False(labels.AnyLabels);
            Assert.Null(labels.NameAt(0x1234));
            Assert.False(labels.HasLabelAt(0x1234));
            Assert.False(labels.IsRenamed(0x1234));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void SetName_MakesALabelVisibleAtTheAddress()
        {
            var labels = new AddressLabels();

            labels.SetName(0x8100, "BUFFER");

            Assert.Equal("BUFFER", labels.NameAt(0x8100));
            Assert.True(labels.HasLabelAt(0x8100));
            Assert.True(labels.IsRenamed(0x8100));
            Assert.True(labels.AnyLabels);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void SetName_EmptyStringClearsTheGivenName()
        {
            var labels = new AddressLabels();
            labels.SetName(0x8100, "BUFFER");

            labels.SetName(0x8100, "");

            Assert.Null(labels.NameAt(0x8100));
            Assert.False(labels.HasLabelAt(0x8100));
            Assert.False(labels.IsRenamed(0x8100));
            Assert.False(labels.AnyLabels);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void AssignGenerated_AddsANameOnceAndKeepsIt()
        {
            var labels = new AddressLabels();

            labels.AssignGenerated(0x0200, "L0200");

            Assert.Equal("L0200", labels.NameAt(0x0200));
            //A target is never given two names: a second suggestion is ignored.
            labels.AssignGenerated(0x0200, "OTHER");
            Assert.Equal("L0200", labels.NameAt(0x0200));
            Assert.True(labels.AnyLabels);
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void GivenName_WinsOverGeneratedName()
        {
            var labels = new AddressLabels();
            labels.AssignGenerated(0x0200, "GEN");
            labels.SetName(0x0200, "REAL");

            Assert.Equal("REAL", labels.NameAt(0x0200));
            Assert.True(labels.IsRenamed(0x0200));
            //Clearing the given name lets the generated placeholder show again.
            labels.SetName(0x0200, "");
            Assert.Equal("GEN", labels.NameAt(0x0200));
            Assert.False(labels.IsRenamed(0x0200));
        }

        [Trait("Category", Categories.Unit)]
        [Fact]
        public void Clear_ForgetsEverything()
        {
            var labels = new AddressLabels();
            labels.SetName(0x8100, "BUFFER");
            labels.AssignGenerated(0x0200, "L0200");

            labels.Clear();

            Assert.False(labels.AnyLabels);
            Assert.Null(labels.NameAt(0x8100));
            Assert.Null(labels.NameAt(0x0200));
        }
    }
}