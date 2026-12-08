using System;
using VzEmulator.Peripherals;

namespace VzEmulator
{
    //The contract the Machine and the presenters need from a disk drive, so the machine
    //can hold either a sector-level Drive or a flux-level FluxDrive behind it.
    public interface IDrive : IPeripheral, IClockSynced
    {
        IMemoryAccessor Disk0 { get; }
        IMemoryAccessor Disk1 { get; }
        void LoadDiskImage(string fileName);
        void LoadDiskImage(byte[] contents);
        void LoadFluxImage(ScpImage image);
        void SaveDiskImage(string fileName, bool reFormat = false);
        void AttachDriveWatcher(IDriveWatcher watcher);
    }
}
