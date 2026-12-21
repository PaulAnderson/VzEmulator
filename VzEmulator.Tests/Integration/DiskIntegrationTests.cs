using System.IO;
using Xunit;
using VzEmulator;
using VzEmulator.Peripherals;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Integration
{
    //Mounting through the runner's disk path - what the GUI's Open Disk does to a
    //real Machine - checked against the bytes of the fixture that was mounted.
    //Mounting needs no ROM, so unlike the boot tests these run on machines
    //without ROMs too.
    public class DiskIntegrationTests
    {
        [Trait("Category", Categories.Integration)]
        [Fact]
        public void LoadDiskImage_TheDriveHoldsTheFixtureBytes()
        {
            TestPaths.EnsureWorkingDirectory();
            var machine = new Machine();
            var runner = new MachineRunner(machine);

            var fixture = TestPaths.Fixture("disk3test.dsk");
            var expected = File.ReadAllBytes(fixture);

            runner.LoadDiskImage(fixture);

            //A slot-framed image stays on the sector-level drive.
            Assert.False(machine.FluxDrivesSelected);
            Assert.IsType<Drive>(machine.Drive);

            //The image the drive reports and the bytes it holds are the fixture's -
            //at the stock 99,200-byte size nothing is padded or rewritten.
            Assert.Equal(fixture, machine.Drive.CurrentImageFileName);
            Assert.Equal(expected, machine.Drive.Disk0.GetContents(0, expected.Length));
        }

        [Trait("Category", Categories.Integration)]
        [Fact]
        public void LoadAnScpCapture_SwapsInAFluxDrive()
        {
            TestPaths.EnsureWorkingDirectory();
            var machine = new Machine();
            var runner = new MachineRunner(machine);

            runner.LoadDiskImage(TestPaths.Fixture("test.scp"));

            //An SCP is a flux-level capture: the machine replaces its sector drive
            //with the flux one rather than trying to decode sectors into it.
            Assert.True(machine.FluxDrivesSelected);
            Assert.IsType<FluxDrive>(machine.Drive);
        }
    }
}