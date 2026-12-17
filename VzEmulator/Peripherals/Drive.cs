using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Remoting;
using System.Windows.Forms;
using static System.Windows.Forms.VisualStyles.VisualStyleElement.TrackBar;

namespace VzEmulator.Peripherals
{
    public class Drive : IDrive
    {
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
        bool prevWriteEnable = false;
        byte writeBitNo = 0;
        byte firstHalfBit = 0;
        byte currentWritingByte = 0;
        int bytesWritten = 0;
        List<byte> writeLog = new List<byte>();
        bool inDosInitRoutine = false;
        //Set once a write burst's own sector header has pinned the burst to the slot it
        //names; see the header check in the per-byte write below.
        bool idamAnchoredThisBurst = false;
        bool writeProtect = false;
        //The sector slot the read head has most recently passed over, so a read is logged
        //once per sector rather than once per byte.
        int lastReadSlot = -1;
        //When the last data byte was clocked out, so a read counts as under way for a
        //short while after its last byte rather than only during the byte itself.
        int lastReadTicks = Environment.TickCount - ReadActiveTimeoutMs;
        Disk[] diskContent = { new Disk(), new Disk() };
        public IMemoryAccessor Disk0 => diskContent[0];
        public IMemoryAccessor Disk1 => diskContent[1];

        byte activeDrive;

        //The live state of the drive for watchers to display.
        public string CurrentImageFileName => diskContent[activeDrive].ImageFileName;

        //Whether either mounted medium differs from the file it came from.
        public bool HasUnsavedChanges()
        {
            return HasUnsavedChanges(0) || HasUnsavedChanges(1);
        }
        public bool HasUnsavedChanges(int driveIndex)
        {
            return diskContent[driveIndex].HasChanges;
        }
        public string ImageFileName(int driveIndex)
        {
            return diskContent[driveIndex].ImageFileName;
        }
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

        //timing data. Currently for debugging only
        decimal IClockSynced.ClockFrequency { get; set; }
        bool IClockSynced.ClockSyncEnabled { get; set; }
        int currentClockCycles; //Roll over every 3,5400,000 cycles
        int lastRead12ClockCycles;
        public Drive()
        {
            PortRange = new Tuple<ushort, ushort>(0x10, 0x1f);
            MemoryRange = new Tuple<ushort, ushort>(DosInitRoutineAddress, DosInitRoutineAddress);
        }

        public byte? HandleMemoryRead(ushort address)
        {
            //intercept dos init keyword, used to reset to start of file to align sectors
            if (address == DosInitRoutineAddress )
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

                //bounds check fileIndex
                if (fileIndex < 0) fileIndex = 0;
                if (fileIndex > diskContent[activeDrive].Length - 1) fileIndex = diskContent[activeDrive].Length - 1;

                //a more accurate emulation would shift the value in one bit at a time but this is enough for now.
                value = diskContent[activeDrive][fileIndex]; //Dos routine reads port 11 once for each change to bit 7 of port 12. 

                if (!prevFileIndex.HasValue || prevFileIndex != fileIndex)
                {
                    if (!prevFileIndex.HasValue || fileIndex - prevFileIndex > 1 || diskReadsDebugged >= 15)
                    {
                        if (diskReadsDebugged >= 15)
                        {
                            diskReadsDebugged = 0;
                                if (DebugEnabled) Console.WriteLine();
                        }
                        if (DebugEnabled) Console.Write("Disk Read : {0:X4}: {1:X2} ", fileIndex, value);
                    }
                    else
                    {
                        if (DebugEnabled) Console.Write("{0:X2} ", value);
                        diskReadsDebugged++;
                    }
                }
                prevFileIndex = fileIndex;
#if DEBUG
    //            Console.WriteLine($"{currentClockCycles}: Disk Read 0x11 Value {value:X2}");
#endif
                return value;
            }
            if (address == 0x12)
            {
                value = lastVal;
                if (currentClockCycles- lastRead12ClockCycles>35 | currentClockCycles - lastRead12ClockCycles<0) //invert bit every 10us
                {
                    lastRead12ClockCycles = currentClockCycles;

                    value ^= 0x80;
                    lastVal = value;
                    if (value==0x80)
                    {
                        if (!prevWriteEnable)
                        {
                            //update position unless in write mode (write function takes care of its own location)
                            diskLocationOntrack++;
                            if (diskLocationOntrack >= (diskContent[activeDrive].TrackLength * 8))
                                diskLocationOntrack = 0;
                            NotifySectorRead();
                        }
                    }
                }
#if DEBUG
      //          Console.WriteLine($"{currentClockCycles}: Disk Read 0x12 Value {value:X2}");
#endif 
                return value;
            }
            if (address==0x13)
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
                //Disk drive control
                /*
                Bit 0 - 3 : stepper motor
                Bit 4 : Drive 1 Active (1=active)
                Bit 5 : Write Data
                Bit 6 : Write Request. Enable? (0=Active)
                Bit 7 : Drive 2 Active (1=active)
                 */

                //todo Drive selection. Record current value in latch.
                //Handle drive 1 and drive 2 active
                var previousActiveDrive = activeDrive;
                if ((value & 0x10) == 0x10) activeDrive = 0;
                else if ((value & 0x80) == 0x80) activeDrive = 1;
                if (previousActiveDrive!=activeDrive)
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
            /*
                Bit 4 : Drive 1 Active(1 = active)
                Bit 5 : Write Data
                Bit 6 : Write Request. Enable ? (0 = Active)
                Bit 7 : Drive 2 Active(1 = active)
            */
            bool isWriteEnable = !((value & 0x40) == 0x40);

            if (isWriteEnable)
            {
                if (!prevWriteEnable)
                {
                    //Started write

                    //ignore first bit written, just result byte to be written
                    currentWritingByte = 0;
                    writeBitNo = 0;
                    firstHalfBit = 0;

                    //Adjust write location to next full byte
                    if (inDosInitRoutine)
                    {
                        diskLocationOntrack = 0;
                    }
                    else
                    {
                        //A file save's read-modify-write rewrites a sector's data area, which
                        //opens at that sector's gap-2 tail. The read-to-write turnaround leaves
                        //the head a variable distance from it, so locate the tail by walking back
                        //to the sector's own header and forward to the tail; only fall back to
                        //the turnaround guess when no header (or no tail after one) can be found.
                        int anchor = FindGap2TailStart();
                        if (anchor >= 0)
                            diskLocationOntrack = anchor * 8;
                        else
                        {
                            int writeOffset = 2; //How many bytes skipped in the time to switch from reading to writing
                            diskLocationOntrack = ((int)(Math.Ceiling(diskLocationOntrack / 8.0) + writeOffset) * 8);
                        }
                    }

                    //Reset write counter
                    bytesWritten = 0;
                    writeLog.Clear();
                    idamAnchoredThisBurst = false;
                }
                else
                {
                    //continuing write 

                    if ((writeBitNo & 1) == 0)
                    {
                        //first written bit of actual bit. Just store it for later comparison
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
                        //all 8 bits and associated clocks received, write to array
                        int fileIndex = (diskCurrentTrack * diskContent[activeDrive].TrackLength) + (diskLocationOntrack / 8);

#if DEBUG
                        //write to console current track, location on track and file index, and value
                        //Console.WriteLine("Disk write: Track: {0:X2} Location: {1:X4} FileIndex: {2:X4} Value: {3:X2}", diskCurrentTrack, diskLocationOntrack/8, fileIndex, currentWritingByte);
#endif

                        //bounds check fileIndex
                        if (fileIndex < 0) fileIndex = 0;
                        if (fileIndex > diskContent[activeDrive].Length - 1)
                        {
                            
#if DEBUG
                            Console.WriteLine("Disk write out of bounds: {0:X4}", fileIndex);
#endif
                            fileIndex = diskContent[activeDrive].Length - 1;
                        }

                        //write byte
                        diskContent[activeDrive][fileIndex] = currentWritingByte;
                        writeLog.Add(currentWritingByte);
                        if (DebugEnabled)
                        {
                            if ((bytesWritten & 0x0F) == 0x0)
                            {
                                Console.WriteLine();
                                Console.Write("Disk Write: {0:X4}: ", fileIndex);
                            }
                            Console.Write("{0:X2} ", currentWritingByte);
                        }

                        diskLocationOntrack += 8;
                        bytesWritten++;
                        writeBitNo = 0; //start next byte
                        currentWritingByte = 0;
                        firstHalfBit = 0;

                        //track wraps around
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
                //End write

                if (prevWriteEnable)
                {
                    //Debug output
                    Console.WriteLine($"Disk Write {bytesWritten} to Track {diskCurrentTrack} end at byte {diskLocationOntrack / 8}");
                    ReportWriteEnd(diskCurrentTrack, diskLocationOntrack / 8, writeLog);
                }
            }
            prevWriteEnable = isWriteEnable;

        }

        //Locates the gap-2 tail that opens the target sector of a header-less write burst, so
        //the burst can be pinned to it instead of trusting the read-to-write turnaround guess.
        //A save's read-modify-write rewrites a sector's data area; that area opens with the ten
        //bytes 80 80 80 80 80 00 C3 18 E7 FE closing the gap between the record's header and
        //its data. The head sits a variable number of bytes from that tail when the burst starts,
        //so walk back from it to the sector's header - the nearest header on this track whose
        //track byte and checksum agree - then forward from the header to the tail. Returns the
        //tail's byte offset on the current track, or -1 when no header (or no tail after one)
        //can be found, leaving the caller to fall back to the turnaround guess.
        private int FindGap2TailStart()
        {
            int trackLength = diskContent[activeDrive].TrackLength;
            int head = diskLocationOntrack / 8;
            if (head < 0 || head >= trackLength) return -1;
            //diskContent is indexed by whole-image offset; head and the scan below are
            //within the current track, so every read needs the track's base added.
            int trackBase = diskCurrentTrack * trackLength;

            //The header sits at most a slot or two behind the head; a generous window also
            //covers a burst whose head drifted further during the turnaround.
            int minOffset = Math.Max(0, head - 160);
            for (int i = head; i >= minOffset; i--)
            {
                if (diskContent[activeDrive][trackBase + i] != 0xFE || diskContent[activeDrive][trackBase + i + 1] != 0xE7 ||
                    diskContent[activeDrive][trackBase + i + 2] != 0x18 || diskContent[activeDrive][trackBase + i + 3] != 0xC3)
                    continue;
                byte trackNo = diskContent[activeDrive][trackBase + i + 4];
                byte sector = diskContent[activeDrive][trackBase + i + 5];
                byte checksum = diskContent[activeDrive][trackBase + i + 6];
                if (trackNo != (byte)diskCurrentTrack || ((trackNo + sector) & 0xFF) != checksum)
                    continue;
                //Nearest valid header for this track wins; look for its gap-2 tail next.
                return FindGap2TailFrom(i + 7);
            }
            return -1;
        }

        //First gap-2 tail (80 80 80 80 80 00 C3 18 E7 FE) at or after 'from', within a record's
        //gap; returns its byte offset on the current track, or -1.
        private int FindGap2TailFrom(int from)
        {
            int trackLength = diskContent[activeDrive].TrackLength;
            int trackBase = diskCurrentTrack * trackLength;
            int limit = Math.Min(from + 32, trackLength - 10);
            for (int i = from; i <= limit; i++)
            {
                if (diskContent[activeDrive][trackBase + i] == 0x80 && diskContent[activeDrive][trackBase + i + 1] == 0x80 &&
                    diskContent[activeDrive][trackBase + i + 2] == 0x80 && diskContent[activeDrive][trackBase + i + 3] == 0x80 &&
                    diskContent[activeDrive][trackBase + i + 4] == 0x80 && diskContent[activeDrive][trackBase + i + 5] == 0x00 &&
                    diskContent[activeDrive][trackBase + i + 6] == 0xC3 && diskContent[activeDrive][trackBase + i + 7] == 0x18 &&
                    diskContent[activeDrive][trackBase + i + 8] == 0xE7 && diskContent[activeDrive][trackBase + i + 9] == 0xFE)
                    return i;
            }
            return -1;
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

            //Persist the burst's sectors. The drive writes through the plain indexer, so
            //the sector checksums in memory are stale and the file behind the medium is
            //un-written until something else happens - this is where a completed sector
            //gets its checksum refreshed and, when autosave is armed, written back. The
            //scan spans the burst's own track plus one on either side, to cover bursts
            //that wrap the track boundary; the disk overlap-filters the actual range.
            var medium = diskContent[activeDrive];
            //The burst's range is in track-local positions - diskLocationOntrack counts
            //from the start of the track, not the image - but the disk's contents, its
            //sector scanner and the autosave file are all indexed by whole-image offset,
            //so the track's base has to be added before the range means anything outside
            //track 0, where the two coincide. A burst that wrapped the end of the track
            //wrote its head and tail split across the track boundary, which one contiguous
            //range cannot express; clamping the start to the track base leaves such a
            //burst persisting nothing rather than the wrong thing.
            var trackBase = track * medium.TrackLength;
            var rangeStart = trackBase + Math.Max(0, endPosition - writeLog.Count);
            var scanStart = Math.Max(0, (track - 1) * medium.TrackLength);
            var scanEnd = Math.Min(medium.Length - 1, (track + 2) * medium.TrackLength - 1);
            medium.OnSectorWriteComplete(scanStart, scanEnd, rangeStart, trackBase + endPosition, activeDrive);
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

        //The guest's drive latch decides what the unnumbered operations act on; the
        //numbered ones are aimed directly at a drive, whatever the latch says.
        public void LoadDiskImage(string fileName)
        {
            LoadDiskImage(fileName, activeDrive);
        }
        public void LoadDiskImage(string fileName, int driveIndex)
        {
            diskContent[driveIndex].LoadDiskImage(fileName);
            ReportMediaChanged(driveIndex);
        }
        public void LoadDiskImage(byte[] contents)
        {
            LoadDiskImage(contents, activeDrive);
        }
        public void LoadDiskImage(byte[] contents, int driveIndex)
        {
            diskContent[driveIndex].LoadDiskImage(contents);
            ReportMediaChanged(driveIndex);
        }
        public void LoadDiskImage(byte[] contents, string fileName)
        {
            LoadDiskImage(contents, fileName, activeDrive);
        }
        public void LoadDiskImage(byte[] contents, string fileName, int driveIndex)
        {
            diskContent[driveIndex].LoadDiskImage(contents, fileName);
            ReportMediaChanged(driveIndex);
        }

        private void ReportMediaChanged(int driveIndex)
        {
            lastReadSlot = -1;
            OnDriveStatusChangeEvent(new DriveStatusChange
            {
                ChangeType = DriveStatusChangeType.MediaChanged,
                DriveNumber = driveIndex,
                ImageFileName = diskContent[driveIndex].ImageFileName
            });
        }

        public void LoadFluxImage(ScpImage image)
        {
            //This drive holds a sector-level medium. The machine picks FluxDrive for flux files.
            throw new Exception($"Cannot load a flux image on a sector-level drive.");
        }

        public void AttachDriveWatcher(IDriveWatcher watcher)
        {
            DriveStatusChangeEvent += (object sender, DriveStatusChange e) => watcher.NotifyDriveStatusChange(e);
        }
        public void SaveDiskImage(string fileName, bool reFormat = false)
        {
            SaveDiskImage(fileName, activeDrive, reFormat);
        }
        public void SaveDiskImage(string fileName, int driveIndex, bool reFormat = false)
        {
            if (reFormat)
                diskContent[driveIndex].ReformatAndSaveDiskImage(fileName);
            else
                diskContent[driveIndex].SaveDiskImage(fileName);
        }

        public void EnableAutosave(string fileName, int driveIndex)
        {
            diskContent[driveIndex].EnableAutosave(fileName);
        }
        public void DisableAutosave(int driveIndex)
        {
            diskContent[driveIndex].DisableAutosave();
        }
        public bool IsAutosaveArmed(int driveIndex)
        {
            return diskContent[driveIndex].AutosaveEnabled;
        }

        protected void OnTrackUpdated()
        {
            diskLocationOntrack = 0; //Nice to keep the tracks aligned in the DSK file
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
                DataLocation = writeStartPosition,
                //Whether this write is already on its way back to a file, so the status
                //bar can withhold its save reminder when autosave is armed.
                AutosaveArmed = diskContent[activeDrive].AutosaveEnabled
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
            int maxClockCycles = (int)(((IClockSynced)this).ClockFrequency*1000000);
            currentClockCycles +=periodLengthInCycles;
            if (currentClockCycles > maxClockCycles)
            {
                currentClockCycles -= maxClockCycles;
            }
        }
    }
}
