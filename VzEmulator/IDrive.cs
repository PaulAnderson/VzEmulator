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
        //The same operations aimed at a chosen drive rather than the drive the guest
        //software last selected. The guest's own drive latch is not something the host
        //should have to guess at: every operation the interface offers has a drive-
        //numbered form, and the unnumbered ones act on the guest's current selection.
        void LoadDiskImage(string fileName, int driveIndex);
        void LoadDiskImage(byte[] contents, int driveIndex);
        void LoadDiskImage(byte[] contents, string fileName, int driveIndex);
        void SaveDiskImage(string fileName, int driveIndex, bool reFormat = false);
        //Per-sector persistence: with autosave armed, every completed sector write is
        //written back to the named file as it happens. A flux drive has no sector file
        //to write back to, so the same call is a documented no-op there.
        void EnableAutosave(string fileName, int driveIndex);
        void DisableAutosave(int driveIndex);
        //Whether per-sector persistence is armed for a drive - completed sector writes
        //are being written back to a file as they happen. Only a sector drive can be;
        //a flux drive always reports false.
        bool IsAutosaveArmed(int driveIndex);
        void AttachDriveWatcher(IDriveWatcher watcher);

        //Whether a loaded medium differs from the file it was mounted from - the exit
        //prompt and the disk badge's question. Flux-level media, which persist only via
        //an explicit save, always report true once mounted.
        bool HasUnsavedChanges();
        bool HasUnsavedChanges(int driveIndex);
        //The file a drive's medium was mounted from, or null for a medium with no file.
        string ImageFileName(int driveIndex);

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
