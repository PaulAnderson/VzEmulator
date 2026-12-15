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
        //Bytes plus the name the image should report, for an image the caller built or
        //repaired from bytes it read - the drive reports the name even though no file
        //holds the mounted contents.
        void LoadDiskImage(byte[] contents, string fileName);
        void LoadFluxImage(ScpImage image);
        void SaveDiskImage(string fileName, bool reFormat = false);
        void AttachDriveWatcher(IDriveWatcher watcher);

        //The live state of the drive, so a watcher can show what the machine is doing now
        //rather than only what it has just done. These are read from the emulator's threads
        //and only ever used for display.
        string CurrentImageFileName { get; }
        int CurrentHeadTrack { get; }
        int HeadBytePosition { get; }
        byte ActiveDriveNumber { get; }
        //Whether the drive is reading with its head between two tracks rather than over
        //one - a seek that stopped a step short, which some programs do on purpose to
        //read the flux that straddles two tracks.
        bool IsReadingBetweenTracks { get; }
        //How far the head sits into the gap between two tracks, from zero when it is
        //over one to one when it is a whole step short of the next. Display only.
        double HeadTrackFraction { get; }
    }
}
