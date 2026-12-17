using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static VzEmulator.Peripherals.FluxDisk;

namespace VzEmulator.Peripherals
{
    public class FluxDrive : IDrive
    {
        //A disk drive that reads a flux medium (FluxDisk) instead of a sector-level .dsk.
        //The port contract is the same as Drive.cs so the VZ ROM sees the same hardware;
        //what differs is that the medium holds magnetic flux and decodes it to cells.

        const ushort DosInitRoutineAddress = 0x4b08;
        byte lastVal;
        int diskCurrentTrack = 5;
        int diskLocationOntrack = 0;
        //The head is held in steps, not tracks: the ROM writes the stepper several times to
        //move one track, so a step is a fraction of a track and the track is derived from it.
        int diskPosition = 10;
        int lastStepIndex = -1;
        int? prevFileIndex = null;
        int diskReadsDebugged = 0;
        bool inDosInitRoutine = false;
        //Set once a write burst's own sector header has pinned the burst to the slot it
        //names; see the header check in the per-byte write below.
        bool idamAnchoredThisBurst = false;
        bool writeProtect = false;
        bool prevWriteEnable = false;
        byte writeBitNo = 0;
        byte firstHalfBit = 0;
        byte currentWritingByte = 0;
        int bytesWritten = 0;
        List<byte> writeLog = new List<byte>();
        byte activeDrive;
        string currentImageFileName;
        //The sector slot the read head has most recently passed over, so a read is logged
        //once per sector rather than once per byte.
        int lastReadSlot = -1;
        //When the last data byte was clocked out, so a read counts as under way for a
        //short while after its last byte rather than only during the byte itself.
        int lastReadTicks = Environment.TickCount - ReadActiveTimeoutMs;

        FluxDisk[] diskContent = { new FluxDisk(), new FluxDisk() };
        public IMemoryAccessor Disk0 => diskContent[0];
        public IMemoryAccessor Disk1 => diskContent[1];

        //A flux medium persists only through an explicit save - the capture it was
        //mounted from is a read-only witness of the original disk - so a mounted medium
        //counts as unsaved from the moment it goes in.
        bool[] mediaLoaded = { false, false };

        public bool HasUnsavedChanges()
        {
            return HasUnsavedChanges(0) || HasUnsavedChanges(1);
        }
        public bool HasUnsavedChanges(int driveIndex)
        {
            return mediaLoaded[driveIndex];
        }
        public string ImageFileName(int driveIndex)
        {
            //The flux drive keeps one image name for the drive as a whole, so a name is
            //only reported for a drive that has a medium in.
            return mediaLoaded[driveIndex] ? currentImageFileName : null;
        }

        //The live state of the drive for watchers to display.
        public string CurrentImageFileName => currentImageFileName;
        public int CurrentHeadTrack => diskCurrentTrack;
        public int HeadBytePosition => diskLocationOntrack / 8;
        public byte ActiveDriveNumber => activeDrive;
        //Whether the drive is reading with its head between two tracks: the head is held
        //in steps short of a whole track, so a read while the position is not a whole
        //number of steps is a read of the flux straddling two of them.
        public bool IsReadingBetweenTracks
        {
            get { return diskPosition % StepsPerTrack != 0 && Environment.TickCount - lastReadTicks <= ReadActiveTimeoutMs; }
        }
        //How far into the gap between two tracks the head sits, zero when it is over
        //one: a quarter of the way for one step short of a track.
        public double HeadTrackFraction
        {
            get { return (double)(diskPosition % StepsPerTrack) / StepsPerTrack; }
        }

        //One sector of the .dsk layout: inter-record gap and header, 128 data bytes, checksum.
        private const int SectorSlotLength = 154;

        public Tuple<ushort, ushort> PortRange { get; set; }

        public Tuple<ushort, ushort> MemoryRange { get; set; }

        public bool DebugEnabled { get; set; } = false;

        decimal IClockSynced.ClockFrequency { get; set; }
        bool IClockSynced.ClockSyncEnabled { get; set; }
        int currentClockCycles;
        int lastRead12ClockCycles;

        public FluxDrive()
        {
            PortRange = new Tuple<ushort, ushort>(0x10, 0x1f);
            MemoryRange = new Tuple<ushort, ushort>(DosInitRoutineAddress, DosInitRoutineAddress);
        }

        public byte? HandleMemoryRead(ushort address)
        {
            if (address == DosInitRoutineAddress)
            {
                inDosInitRoutine = true;
            }
            return null;
        }

        public bool HandleMemoryWrite(ushort address, byte value)
        {
            return false;
        }

        public byte? HandlePortRead(ushort address)
        {
            byte value = 0;

            if (address == 0x11)
            {
                inDosInitRoutine = false;
                lastReadTicks = Environment.TickCount;

                int fileIndex = (diskCurrentTrack * diskContent[activeDrive].TrackLength) + (diskLocationOntrack / 8);
                if (fileIndex < 0) fileIndex = 0;
                if (fileIndex > diskContent[activeDrive].Length - 1) fileIndex = diskContent[activeDrive].Length - 1;

                value = diskContent[activeDrive][fileIndex];

                if (!prevFileIndex.HasValue || prevFileIndex != fileIndex)
                {
                    if (diskReadsDebugged >= 15)
                    {
                        diskReadsDebugged = 0;
                        if (DebugEnabled) Console.WriteLine();
                    }
                    if (DebugEnabled) Console.Write("Flux Read : {0:X4}: {1:X2} ", fileIndex, value);
                }
                prevFileIndex = fileIndex;
                return value;
            }
            if (address == 0x12)
            {
                value = lastVal;
                if (currentClockCycles - lastRead12ClockCycles > 35 | currentClockCycles - lastRead12ClockCycles < 0)
                {
                    lastRead12ClockCycles = currentClockCycles;

                    value ^= 0x80;
                    lastVal = value;
                    if (value == 0x80)
                    {
                        if (!prevWriteEnable)
                        {
                            diskLocationOntrack++;
                            if (diskLocationOntrack >= (diskContent[activeDrive].TrackLength * 8))
                                diskLocationOntrack = 0;
                            NotifySectorRead();
                        }
                    }
                }
                return value;
            }
            if (address == 0x13)
            {
                if (writeProtect)
                    return 0x80;
                else
                    return 0x00;
            }

            return null;
        }

        public void HandlePortWrite(ushort address, byte value)
        {
            if (address == 0x10)
            {
                var previousActiveDrive = activeDrive;
                if ((value & 0x10) == 0x10) activeDrive = 0;
                else if ((value & 0x80) == 0x80) activeDrive = 1;
                if (previousActiveDrive != activeDrive)
                {
                    OnActiveDriveChanged(activeDrive);
                }

                byte stepNo = (byte)(value & 0x0F);
                Step(stepNo);

                byte writeControl = (byte)(value & 0xF0);
                Write(writeControl);
            }
        }

        private void Write(byte value)
        {
            bool isWriteEnable = !((value & 0x40) == 0x40);

            if (isWriteEnable)
            {
                if (!prevWriteEnable)
                {
                    currentWritingByte = 0;
                    writeBitNo = 0;
                    firstHalfBit = 0;

                    if (inDosInitRoutine)
                    {
                        diskLocationOntrack = 0;
                    }
                    else
                    {
                        int writeOffset = 2;
                        diskLocationOntrack = ((int)(Math.Ceiling(diskLocationOntrack / 8.0) + writeOffset) * 8);
                    }

                    bytesWritten = 0;
                    writeLog.Clear();
                    idamAnchoredThisBurst = false;
                }
                else
                {
                    if ((writeBitNo & 1) == 0)
                    {
                        firstHalfBit = (byte)((value & 0x20) >> 5);
                    }
                    else
                    {
                        byte thisHalfBit = (byte)((value & 0x20) >> 5);
                        byte xorResult = (byte)(firstHalfBit ^ thisHalfBit);
                        byte shiftedResult = (byte)(xorResult << 7 - (writeBitNo / 2));
                        currentWritingByte |= shiftedResult;
                    }
                    if (writeBitNo == 15)
                    {
                        int fileIndex = (diskCurrentTrack * diskContent[activeDrive].TrackLength) + (diskLocationOntrack / 8);
                        if (fileIndex < 0) fileIndex = 0;
                        if (fileIndex > diskContent[activeDrive].Length - 1)
                            fileIndex = diskContent[activeDrive].Length - 1;

                        //The medium holds flux, so a written byte replaces the flux under the head.
                        diskContent[activeDrive][fileIndex] = currentWritingByte;
                        writeLog.Add(currentWritingByte);
                        if (DebugEnabled)
                        {
                            if ((bytesWritten & 0x0F) == 0x0)
                            {
                                Console.WriteLine();
                                Console.Write("Flux Write: {0:X4}: ", fileIndex);
                            }
                            Console.Write("{0:X2} ", currentWritingByte);
                        }

                        diskLocationOntrack += 8;
                        bytesWritten++;
                        writeBitNo = 0;
                        currentWritingByte = 0;
                        firstHalfBit = 0;

                        if (diskLocationOntrack >= (diskContent[activeDrive].TrackLength * 8))
                            diskLocationOntrack = 0;

                        //A formatter burst carries a sector's own header, gap and all. The
                        //moment the header completes, pin the burst to the slot that header
                        //names: gap-then-header is what a formatter writes, and the record
                        //belongs where its header sits, whatever the read-to-write turnaround
                        //at the burst's start guessed. A burst that carries no header - a
                        //file save's read-modify-write, say - keeps the turnaround's placement.
                        if (!idamAnchoredThisBurst && writeLog.Count >= 6)
                        {
                            int idamOffset = writeLog.Count - 6;
                            if (idamOffset <= 32 &&
                                writeLog[idamOffset] == 0xFE && writeLog[idamOffset + 1] == 0xE7 &&
                                writeLog[idamOffset + 2] == 0x18 && writeLog[idamOffset + 3] == 0xC3 &&
                                writeLog[idamOffset + 4] == (byte)diskCurrentTrack &&
                                writeLog[idamOffset + 5] < diskContent[activeDrive].SectorsPerTrack)
                            {
                                bool gapOnly = true;
                                for (int j = 0; j < idamOffset; j++)
                                    if (writeLog[j] != 0x80 && writeLog[j] != 0x00) { gapOnly = false; break; }
                                if (gapOnly)
                                {
                                    int slot = diskContent[activeDrive].SlotOfSector(writeLog[idamOffset + 5]);
                                    int burstStart = slot * SectorSlotLength + 7 - idamOffset;
                                    int trackBase = diskCurrentTrack * diskContent[activeDrive].TrackLength;
                                    if (slot >= 0 && burstStart >= 0 &&
                                        trackBase + burstStart + writeLog.Count <= diskContent[activeDrive].Length)
                                    {
                                        //Re-place the whole burst at the header's true position;
                                        //the bytes already written at the guessed position are
                                        //overwritten record by record as the burst continues.
                                        for (int j = 0; j < writeLog.Count; j++)
                                            diskContent[activeDrive][trackBase + burstStart + j] = writeLog[j];
                                        diskLocationOntrack = (burstStart + writeLog.Count) * 8;
                                        idamAnchoredThisBurst = true;
                                    }
                                }
                            }
                        }
                    }
                    else
                    {
                        writeBitNo++;
                    }
                }
            }
            else
            {
                if (prevWriteEnable)
                {
                    Console.WriteLine($"Flux Write {bytesWritten} to Track {diskCurrentTrack} end at byte {diskLocationOntrack / 8}");
                    ReportWriteEnd(diskCurrentTrack, diskLocationOntrack / 8, writeLog);
                }
            }
            prevWriteEnable = isWriteEnable;
        }

        //A write burst that has just ended, reported to anyone watching the drive. The burst
        //carries the sector's own header, so the track and sector are read back out of what
        //was written; where it does not - a partial burst, say - the slot the burst started
        //in is the best guess the position gives. A burst spanning more than one sector is
        //reported as its first, the same unfinished business it always was.
        private void ReportWriteEnd(int track, int endPosition, List<byte> writeLog)
        {
            if (writeLog.Count == 0)
                return;

            var sectorTrack = track;
            var sectorNo = 0;
            var headerFound = false;
            for (int i = 0; i + 5 < writeLog.Count; i++)
            {
                if (writeLog[i] == 0xFE & writeLog[i + 1] == 0xE7 & writeLog[i + 2] == 0x18 & writeLog[i + 3] == 0xC3)
                {
                    sectorTrack = writeLog[i + 4];
                    sectorNo = writeLog[i + 5];
                    headerFound = true;
                    break;
                }
            }
            if (!headerFound)
            {
                //A sector's slot is a hundred and fifty-four bytes of the track image.
                var slot = (endPosition - writeLog.Count) / 154;
                if (slot < 0 | slot >= diskContent[activeDrive].SectorsPerTrack) slot = 0;
                sectorNo = diskContent[activeDrive].SectorOfSlot(slot);
            }
            Console.WriteLine($"Track {sectorTrack} Sector {sectorNo}");

            //log write event
            OnWrite(sectorTrack, sectorNo, writeLog.ToArray(), endPosition - writeLog.Count);

            //No per-sector persistence here, unlike the sector-level drive: a FluxDisk
            //is a bit-level medium with no file behind it to write sectors back to, and
            //the capture the medium was mounted from is never touched. Flux writes
            //survive only through an explicit Save Disk Image, which refuses to drop
            //anything. Flux autosave exists only after an .scp is converted to .dsk and
            //remounted on the sector drive.
        }

        //The stepper nibble the ROM writes to port 0x10 walks a Gray-code cycle. The ROM's own
        //homing walk is recorded in Tech Info\Disk Drive.txt as 71,79,78,7C,74,76,72,73 - low
        //nibbles 1,9,8,C,4,6,2,3 - so a change to the next state in that cycle is one step of
        //the head. Recognising the cycle rather than fixed three-value sequences is what lets a
        //continuous walk be counted, and how many steps make a track is one constant here.
        //Four steps per track assumes the stock 48 TPI head regime of the standard ROM and of
        //PaulDos up to 50 tracks (its S_STEP_MUL only doubles the step command beyond that).
        //A disk above ~50 tracks (96 TPI, no doubling) would need StepsPerTrack = 2 instead -
        //out of scope here, which tops out at 43 tracks.
        private const int StepsPerTrack = 4;
        //A read stands "under way" for this long after its last byte - longer than the
        //watcher's poll interval, shorter than the pause between commands.
        private const int ReadActiveTimeoutMs = 250;
        private int[] stepCycle = new int[] { 1, 9, 8, 12, 4, 6, 2, 3 };

        private void Step(byte stepNo)
        {
            var stateIndex = StepCycleIndexOf(stepNo);
            if (stateIndex < 0)
                return;
            if (lastStepIndex >= 0 && stateIndex != lastStepIndex)
            {
                var delta = lastStepIndex - stateIndex;

                //handle wrap around
                var maxStepIndex = stepCycle.GetUpperBound(0);
                if (delta == -maxStepIndex) delta = 1;
                if (delta == maxStepIndex) delta = -1;

                if (delta != 0)
                {
                    diskPosition += delta;
                    ClampHeadPosition();
                    OnTrackUpdated();
                }
            }
            lastStepIndex = stateIndex;
        }

        private int StepCycleIndexOf(byte stepNo)
        {
            var state = stepNo & 0x0F;
            for (int at = 0; at < stepCycle.Length; at++)
            {
                if (stepCycle[at] == state)
                    return at;
            }
            return -1;
        }

        private void ClampHeadPosition()
        {
            var lastPosition = (diskContent[activeDrive].Tracks * StepsPerTrack) - 1;
            if (diskPosition < 0) diskPosition = 0;
            if (diskPosition > lastPosition) diskPosition = lastPosition;
            diskCurrentTrack = diskPosition / StepsPerTrack;
        }

        //A read is logged once per sector: while reading, the head walks the track a bit cell
        //at a time, so crossing into a new sector slot raises one read event for the sector
        //just passed.
        private void NotifySectorRead()
        {
            lastReadTicks = Environment.TickCount;
            int slot = (diskLocationOntrack / 8) / SectorSlotLength;
            if (slot == lastReadSlot)
                return;
            lastReadSlot = slot;
            OnDriveStatusChangeEvent(new DriveStatusChange
            {
                ChangeType = DriveStatusChangeType.DataRead,
                CurrentTrack = diskCurrentTrack,
                CurrentSector = diskContent[activeDrive].SectorOfSlot(slot),
                DataLocation = slot * SectorSlotLength,
                DriveNumber = activeDrive,
                HeadBetweenTracks = diskPosition % StepsPerTrack != 0
            });
        }

        public void LoadFluxImage(ScpImage image)
        {
            LoadFluxImage(image, activeDrive);
        }
        internal void LoadFluxImage(ScpImage image, int driveIndex)
        {
            diskContent[driveIndex] = new FluxDisk(image);
            mediaLoaded[driveIndex] = true;
            diskPosition = 0;
            ClampHeadPosition();
            diskLocationOntrack = 0;
            prevFileIndex = null;
            lastReadSlot = -1;
            if (DebugEnabled)
                Console.WriteLine($"Flux image loaded: {image.PositionsPresent} half-step positions, {image.SidesPresent} side(s) present");
        }

        public void LoadDiskImage(string fileName)
        {
            LoadDiskImage(fileName, activeDrive);
        }
        public void LoadDiskImage(string fileName, int driveIndex)
        {
            currentImageFileName = fileName;
            LoadFluxImage(new ScpImage(File.ReadAllBytes(fileName)), driveIndex);
            OnDriveStatusChangeEvent(new DriveStatusChange
            {
                ChangeType = DriveStatusChangeType.MediaChanged,
                DriveNumber = driveIndex,
                ImageFileName = currentImageFileName
            });
        }
        public void LoadDiskImage(byte[] contents)
        {
            //A sector-level image mounted as a folder disk has no flux counterpart;
            //the presenter swaps in the sector drive before mounting.
            throw new Exception($"Cannot mount a sector-level disk image on a flux drive.");
        }
        public void LoadDiskImage(byte[] contents, int driveIndex)
        {
            //The same refusal, aimed at a chosen drive.
            throw new Exception($"Cannot mount a sector-level disk image on a flux drive.");
        }
        public void LoadDiskImage(byte[] contents, string fileName)
        {
            //The same, whatever name comes with the bytes.
            throw new Exception($"Cannot mount a sector-level disk image on a flux drive.");
        }
        public void LoadDiskImage(byte[] contents, string fileName, int driveIndex)
        {
            //The same, whatever name comes with the bytes, aimed at a chosen drive.
            throw new Exception($"Cannot mount a sector-level disk image on a flux drive.");
        }

        public void SaveDiskImage(string fileName, bool reFormat = false)
        {
            SaveDiskImage(fileName, activeDrive, reFormat);
        }
        public void SaveDiskImage(string fileName, int driveIndex, bool reFormat = false)
        {
            //A flux medium can only be written back as a sector image if nothing is dropped.
            //The same analysis the conversion menu item uses, so the two cannot disagree.
            //The reFormat flag has no meaning here: a capture is written back as it stands
            //or not at all.
            var medium = diskContent[driveIndex];
            var report = DiskConverter.Analyse(medium);
            if (!report.Writable)
                throw new Exception(report.Summary);

            DiskConverter.WriteDiskImage(medium, fileName);
        }

        public void EnableAutosave(string fileName, int driveIndex)
        {
            //A no-op by design: a FluxDisk is a bit-level medium with no sector file to
            //write back to. Flux autosave exists only after an .scp is converted to .dsk
            //and remounted on the sector drive.
        }
        public void DisableAutosave(int driveIndex)
        {
            //As above: nothing to disarm.
        }
        public bool IsAutosaveArmed(int driveIndex)
        {
            //As above: nothing is armed - a capture persists only via an explicit save.
            return false;
        }

        public void AttachDriveWatcher(IDriveWatcher watcher)
        {
            DriveStatusChangeEvent += (object sender, DriveStatusChange e) => watcher.NotifyDriveStatusChange(e);
        }

        protected void OnTrackUpdated()
        {
            diskLocationOntrack = 0;
            lastReadSlot = -1;
            if (DebugEnabled) Console.WriteLine("Disk Track: {0}", diskCurrentTrack);

            OnDriveStatusChangeEvent(new DriveStatusChange
            {
                ChangeType = DriveStatusChangeType.Control,
                CurrentTrack = diskCurrentTrack
            });
        }
        protected void OnWrite(int track, int sector, byte[] data, int writeStartPosition)
        {
            OnDriveStatusChangeEvent(new DriveStatusChange
            {
                ChangeType = DriveStatusChangeType.DataWrite,
                CurrentTrack = track,
                CurrentSector = sector,
                bytesWritten = data,
                DriveNumber = activeDrive,
                DataLocation = writeStartPosition
            });
        }
        protected void OnActiveDriveChanged(byte activeDrive)
        {
            OnDriveStatusChangeEvent(new DriveStatusChange
            {
                ChangeType = DriveStatusChangeType.ActiveDriveChanged,
                DriveNumber = activeDrive
            });
        }
        internal event EventHandler<DriveStatusChange> DriveStatusChangeEvent;

        internal void OnDriveStatusChangeEvent(DriveStatusChange e)
        {
            DriveStatusChangeEvent?.Invoke(this, e);
        }

        public void Reset()
        {
            //do nothing
        }

        void IClockSynced.ProcessClockCycles(int periodLengthInCycles)
        {
            int maxClockCycles = (int)(((IClockSynced)this).ClockFrequency * 1000000);
            currentClockCycles += periodLengthInCycles;
            if (currentClockCycles > maxClockCycles)
            {
                currentClockCycles -= maxClockCycles;
            }
        }
    }
}
