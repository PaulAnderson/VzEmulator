using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VzEmulator.Debugger;
using VzEmulator.Peripherals;

namespace VzEmulator
{
    //Editor for VZ disk images. This is used by the Disk Browser window (frmDiskBrowser) to read and write files on a disk image.
    //It can list directory contents, show the contents of basic (T:) and binary (B:) files, add and remove files in .VZ format.
    //There are two modes:
    //1. Drive mode: the editor edits the disk that is currently mounted in a drive. Changes are committed to the disk immediately.
    //2. File mode: the editor edits a disk image file that is not mounted in a drive. Changes are committed to the disk image file when the user saves the file.
    //
    //Writing:
    //The working buffer holds the whole image at the
    //stock framing - each sector's 154-byte record at track * TrackLength +
    //SlotForSector(sector) * 154, its 128 data bytes at +24, its checksum pair at +152 -
    //and a commit is a single whole-image Disk.SetContents. Per-byte writes through the
    //Disk's indexer are deliberately avoided (each would run a full-image re-scan), and
    //so are partial commits (a short SetContents would shrink the disk's journal
    //baseline and break later writes). Checksums of touched sectors are recomputed here,
    //matching the strict test in Disk.FindSoftSectors
    //
    //Because of this strict writing rule, the editor will not work with malformed disk images. Those should be sorted out first with the disk-conversion and re-interleave tools.
    //
    //Paul-DOS subdirectories are supported. 
    public class DiskDirectoryEditor
    {
        private const int RecordSize = DiskSectorScanner.SectorSlotLength;   // 154 bytes a sector occupies
        private const int DataAt = 24;                                       // gap, IDAM and gap before the data
        private const int PayloadPerSector = 126;                            // the last two data bytes are the chain pointer
        private const int RecordLength = 16;                                 // one directory record
        private const int RootRecordsPerSector = 8;                          // records a root directory sector holds
        private const int SubdirRecordsPerSector = 7;                        // a chained sector's slot 7 is the link's territory
        private const int DirectoryLastSector = 14;                          // track 0 sectors 0-14 are the directory...
        private const int BitmapSector = 15;                                 // ...sector 15 the allocation bitmap
        private const byte TypeEnd = 0x00;                                   // end of directory / free slot
        private const byte TypeSkip = 0x01;                                   // a slot the ROM skipped, reusable
        private const byte TypeBasic = 0x54;                                 // 'T'
        private const byte TypeBinary = 0x42;                                // 'B'
        private const byte TypeData = 0x44;                                  // 'D'
        private const byte TypeSubdir = 0x53;                                // 'S'
        private const byte DirSeparator = 0x3A;                              // ':' after the type

        //The app's own writer framing (FolderDiskBuilder, Disk.WriteSectors): what a slot
        //holds when the emulator itself wrote it, and what the editor frames unformatted
        //slots with.
        private static readonly byte[] Gap1 = { 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x00 };
        private static readonly byte[] Gap2 = { 0x80, 0x80, 0x80, 0x80, 0x80, 0x00, 0xC3, 0x18, 0xE7, 0xFE };

        private readonly Disk disk;
        private readonly byte[] working;
        private readonly DiskSectorScanner scanner;
        private readonly bool driveMode;
        private bool dirty;

        public string ImageName { get; private set; }
        public bool IsDriveMode { get { return driveMode; } }
        public bool HasChanges { get { return dirty; } }

        //The scanner behind the listing, for the browser's detail pane: fill states, the
        //sector links, the ring view's readings. Its file list is the editor's Files.
        public DiskSectorScanner Scanner { get { return scanner; } }

        //Drive mode: the image is the medium a drive has mounted. The working copy is taken
        //now, and every change commits back to it.
        public DiskDirectoryEditor(Disk mountedDisk)
        {
            if (mountedDisk == null)
                throw new ArgumentNullException(nameof(mountedDisk));
            disk = mountedDisk;
            driveMode = true;
            ImageName = mountedDisk.ImageFileName;
            working = disk.GetContents(0, disk.Length);
            scanner = new DiskSectorScanner();
            scanner.Scan(disk);
            ValidateFraming();
        }

        //File mode: a stand-alone image, held behind a Disk that is mounted nowhere. The
        //bytes are edited in the working copy and go back out through SaveAs.
        public DiskDirectoryEditor(byte[] image, string imageName)
        {
            if (image == null)
                throw new ArgumentNullException(nameof(image));
            driveMode = false;
            ImageName = imageName;
            var wrapper = new Disk();
            wrapper.LoadDiskImage(image, imageName);
            if (wrapper.Length != wrapper.Tracks * wrapper.TrackLength)
                throw new InvalidDataException(string.Format(
                    "'{0}' is not a slot-shaped disk image ({1} bytes for {2} tracks of {3}).",
                    imageName, wrapper.Length, wrapper.Tracks, wrapper.TrackLength));
            working = wrapper.GetContents(0, wrapper.Length);
            disk = wrapper;
            scanner = new DiskSectorScanner();
            scanner.Scan(disk);
            ValidateFraming();
        }

        //The disk's own file list, rescanned if needed. Each entry carries the backslash
        //path of the directory it sits in (ParentDirectory), empty for the root.
        public IList<DiskFile> Files
        {
            get
            {
                scanner.EnsureScanned();
                return scanner.Files;
            }
        }

        //Counts every commit, so a view holding a cached picture knows when to rebuild.
        public int ScanVersion { get { return scanner.ScanVersion; } }

        //A file's bytes as they sit in its chain: 126 payload bytes per sector, following
        //the chain pointers, cut to the length the directory record names. Data ('D')
        //files carry no length of their own - the record's addresses are zero - so the
        //whole chain is what a 'D' file is.
        public byte[] ReadFileData(DiskFile file)
        {
            if (file == null)
                throw new ArgumentNullException(nameof(file));
            if (file.FileType == TypeSubdir)
                throw new ArgumentException("A subdirectory holds records, not a file body.", nameof(file));
            var chain = WalkChain(file.StartTrack, file.StartSector);
            var payload = new List<byte>();
            foreach (var data in chain.Sectors)
                payload.AddRange(data.Take(PayloadPerSector));

            //For T and B files, truncate to the recorded size if we have one.
            //Some old tools may not set EndAddress properly, so only truncate when we're confident
            if (file.FileType != TypeData)
            {
                int size = (file.EndAddress - file.StartAddress) & 0xFFFF;
                if (size > 0 && size <= payload.Count && size > 2) // Sanity check: at least a few bytes
                    payload = payload.GetRange(0, size);
            }

            return payload.ToArray();
        }

        //Adds a host file to the image, in the root (targetDirectory null) or in an 'S'
        //subdirectory. A .vz becomes a 'T' or 'B' record by its header's file type; a .txt
        //becomes a 'D' record of its raw bytes. The name is made DOS-shaped and unique
        //within the target directory, payload sectors come first-fit off the bitmap the
        //way the ROM's own allocator walks it, and the record is written into the first
        //free directory slot - reusing a slot the ROM skipped, or extending the
        //subdirectory's chain when its last sector is full. Returns the new file as the
        //scanner would have parsed it.
        public DiskFile AddFile(string hostPath, DiskFile targetDirectory)
        {
            if (string.IsNullOrEmpty(hostPath) || !File.Exists(hostPath))
                throw new FileNotFoundException("The file to add is not there.", hostPath);
            if (targetDirectory != null && targetDirectory.FileType != TypeSubdir)
                throw new ArgumentException("Files can only be added to the root or an 'S' subdirectory.",
                    nameof(targetDirectory));

            var skipped = new List<string>();
            var entry = Path.GetExtension(hostPath).Equals(".vz", StringComparison.OrdinalIgnoreCase)
                ? FolderDiskBuilder.ReadVzFile(hostPath, skipped)
                : FolderDiskBuilder.ReadTxtFile(hostPath, skipped);
            if (entry == null)
                throw new InvalidDataException(string.Join("; ", skipped));

            var usedNames = DirectoryNames(targetDirectory);
            string dosName;
            if (!FolderDiskBuilder.TryMakeDosName(Path.GetFileNameWithoutExtension(entry.FileName), usedNames, out dosName))
                throw new InvalidDataException(string.Format("'{0}': the name cannot be represented in 8 characters.", entry.FileName));

            byte type = entry.IsText ? TypeData
                : entry.FileType == VzConstants.FileTypeMC ? TypeBinary : TypeBasic;
            int sectorsNeeded = (entry.Payload.Length + PayloadPerSector - 1) / PayloadPerSector;

            var bitmap = ReadBitmap();
            var positions = AllocateSectors(bitmap, sectorsNeeded);
            WriteChainPayload(entry.Payload, positions);

            var slot = FindDirectorySlot(targetDirectory, bitmap);
            WriteRecord(slot, type, dosName, positions[0].Track, positions[0].Sector,
                entry.StartAddr, entry.EndAddr);
            WriteBitmap(bitmap);
            Commit();

            return new DiskFile
            {
                Name = dosName,
                FileType = (char)type,
                StartTrack = positions[0].Track,
                StartSector = positions[0].Sector,
                StartAddress = entry.StartAddr,
                EndAddress = entry.EndAddr,
                SectorCount = positions.Count,
                ParentDirectory = targetDirectory == null ? "" : OwnPathOf(targetDirectory),
            };
        }

        //Creates an empty 'S' subdirectory in the root or inside another 'S' directory:
        //one allocated sector whose first record is the zero that ends its records, and
        //the record pointing at it. Returns the new directory as the scanner would have
        //parsed it.
        public DiskFile CreateSubdirectory(string name, DiskFile parent)
        {
            if (parent != null && parent.FileType != TypeSubdir)
                throw new ArgumentException("Subdirectories can only be created in the root or an 'S' subdirectory.",
                    nameof(parent));
            var usedNames = DirectoryNames(parent);
            string dosName;
            if (!FolderDiskBuilder.TryMakeDosName(name, usedNames, out dosName))
                throw new InvalidDataException(string.Format("'{0}': the name cannot be represented in 8 characters.", name));

            var bitmap = ReadBitmap();
            var position = AllocateSectors(bitmap, 1)[0];
            EnsureSectorFramed(position.Track, position.Sector);   // frames it, zeroes its data and checksum

            var slot = FindDirectorySlot(parent, bitmap);
            WriteRecord(slot, TypeSubdir, dosName, position.Track, position.Sector, 0, 0);
            WriteBitmap(bitmap);
            Commit();

            return new DiskFile
            {
                Name = dosName,
                FileType = (char)TypeSubdir,
                StartTrack = position.Track,
                StartSector = position.Sector,
                SectorCount = 1,
                ParentDirectory = parent == null ? "" : OwnPathOf(parent),
            };
        }

        //Removes a file: its chain's sectors go back to the bitmap, and its directory
        //record becomes a skip marker. The record is not zeroed - a zero mid-directory is
        //the end-of-directory the ROM's finder and DIR both stop on, so zeroing a record
        //that is not last would hide every file after it. The skip marker (0x01) is what
        //the ROM itself writes over records the disk filled, its finder skips it, its
        //listing skips it, and this repo's extractor already treats it as erased; the
        //record's remaining bytes are zeroed so the old name does not linger. The data
        //sectors' contents are left alone - freeing them is the machine's business - and
        //a subdirectory must be emptied first: its record would otherwise strand its
        //children's records with nothing pointing at them.
        public void RemoveFile(DiskFile file)
        {
            if (file == null)
                throw new ArgumentNullException(nameof(file));
            scanner.EnsureScanned();

            if (file.FileType == TypeSubdir)
            {
                string path = OwnPathOf(file);
                var children = Files.Where(f => f.FileType != TypeSubdir && f.ParentDirectory == path).ToList();
                if (children.Count > 0)
                    throw new IOException(string.Format(
                        "Subdirectory '{0}' still holds {1} file(s) - remove them first.", file.Name, children.Count));
            }

            var chain = WalkChain(file.StartTrack, file.StartSector);
            var record = FindDirectoryRecord(file);

            var bitmap = ReadBitmap();
            foreach (var position in chain.Positions)
                SetBitmapBit(bitmap, position.Track, position.Sector, false);
            WriteBitmap(bitmap);

            working[record.Offset] = TypeSkip;
            for (int b = 1; b < RecordLength; b++)
                working[record.Offset + b] = 0;
            WriteSectorChecksum(record.Track, record.Sector);
            Commit();
        }

        //Writes the working copy out to a host file. In drive mode this saves a copy -
        //the mounted disk already has every change - and in file mode it is the commit.
        public void SaveAs(string fileName)
        {
            if (string.IsNullOrEmpty(fileName))
                throw new ArgumentException("A file name is needed.", nameof(fileName));
            File.WriteAllBytes(fileName, working);
            ImageName = fileName;
            dirty = false;
        }

        //Every mutation ends here: the whole image goes back to the disk in one piece -
        //the disk's journal baseline is a clone of the full buffer, so only a full-length
        //commit keeps later writes safe - and the scan is dropped so the next question
        //re-reads the edited image.
        private void Commit()
        {
            disk.SetContents(0, working);
            dirty = true;
            scanner.Invalidate();
        }

        //The image must be the shape this editor writes: recognisable sector framing, or
        //completely blank. A gap-shifted image (a raw ROM-writer capture) reads and writes
        //at the wrong offsets and is refused here rather than silently corrupted.
        private void ValidateFraming()
        {
            int framed = 0;
            for (int track = 0; track < scanner.TrackCount; track++)
                for (int sector = 0; sector < scanner.SectorsPerTrack; sector++)
                    if (IsFramedAt(track, sector))
                        framed++;
            if (framed > 0)
                return;
            for (int i = 0; i < working.Length; i++)
            {
                if (working[i] != 0)
                    throw new InvalidDataException(
                        "The image is not in the emulator's sector framing. Convert or re-interleave it first (the disk tools in the File menu).");
            }
            //Nothing framed and nothing but zeroes: a blank disk, which the editor frames
            //as it writes.
        }

        private bool IsFramedAt(int track, int sector)
        {
            int offset = RecordOffset(track, sector);
            return working[offset + 7] == 0xFE && working[offset + 8] == 0xE7
                && working[offset + 9] == 0x18 && working[offset + 10] == 0xC3
                && working[offset + 11] == (byte)track && working[offset + 12] == (byte)sector;
        }

        //The byte offset of a logical sector's 154-byte record, honouring the medium's
        //interleave - the same mapping the scanner reads at, so a read and a write can
        //never disagree about where a sector sits.
        private int RecordOffset(int track, int sector)
        {
            return track * scanner.TrackLength + scanner.SlotForSector(sector) * RecordSize;
        }

        //A sector's 128 data bytes. Reads never frame anything: an unformatted slot simply
        //reads as zeroes, which is what the directory's end-of-directory rule wants.
        private byte[] ReadSectorData(int track, int sector)
        {
            var data = new byte[128];
            Array.Copy(working, RecordOffset(track, sector) + DataAt, data, 0, 128);
            return data;
        }

        //Writes a sector's 128 data bytes and repairs its checksum pair. An unformatted
        //slot is framed first - Gap1/IDAM/Gap2 with the data area zeroed - so the record
        //lands where a formatter would have put it.
        private void WriteSectorData(int track, int sector, byte[] data)
        {
            EnsureSectorFramed(track, sector);
            Array.Copy(data, 0, working, RecordOffset(track, sector) + DataAt, 128);
            WriteSectorChecksum(track, sector);
        }

        private void EnsureSectorFramed(int track, int sector)
        {
            int offset = RecordOffset(track, sector);
            if (IsFramedAt(track, sector))
                return;
            for (int b = 0; b < Gap1.Length; b++)
                working[offset + b] = Gap1[b];
            working[offset + 7] = 0xFE;
            working[offset + 8] = 0xE7;
            working[offset + 9] = 0x18;
            working[offset + 10] = 0xC3;
            working[offset + 11] = (byte)track;
            working[offset + 12] = (byte)sector;
            working[offset + 13] = (byte)((track + sector) & 0xFF);
            int gap2 = offset + 14;
            for (int b = 0; b < Gap2.Length; b++)
                working[gap2 + b] = Gap2[b];
            for (int b = DataAt; b < DataAt + 130; b++)
                working[offset + b] = 0;
        }

        //The 2-byte little-endian sum of a sector's 128 data bytes, at data+128: the strict
        //test Disk.FindSoftSectors verifies against, so a committed image still mounts.
        private void WriteSectorChecksum(int track, int sector)
        {
            int at = RecordOffset(track, sector) + DataAt;
            int checksum = 0;
            for (int b = 0; b < 128; b++)
                checksum += working[at + b];
            working[at + 128] = (byte)(checksum & 0xFF);
            working[at + 129] = (byte)(checksum >> 8);
        }

        //The allocation bitmap as the image holds it: (TrackCount - 1) groups of
        //2-or-3 bytes, one per track past the first, possibly spilling into the sector
        //after the bitmap's.
        private byte[] ReadBitmap()
        {
            int firstOffset, firstLength, spillOffset, spillLength;
            scanner.GetBitmapChunkOffsets(out firstOffset, out firstLength, out spillOffset, out spillLength);
            var bitmap = new byte[scanner.BitmapLength];
            Array.Copy(working, firstOffset, bitmap, 0, firstLength);
            if (spillLength > 0)
                Array.Copy(working, spillOffset, bitmap, firstLength, spillLength);
            return bitmap;
        }

        private void WriteBitmap(byte[] bitmap)
        {
            int firstOffset, firstLength, spillOffset, spillLength;
            scanner.GetBitmapChunkOffsets(out firstOffset, out firstLength, out spillOffset, out spillLength);
            Array.Copy(bitmap, 0, working, firstOffset, firstLength);
            if (spillLength > 0)
            {
                Array.Copy(bitmap, firstLength, working, spillOffset, spillLength);
                WriteSectorChecksum(0, (BitmapSector + 1) % scanner.SectorsPerTrack);
            }
            WriteSectorChecksum(0, BitmapSector);
        }

        private bool GetBitmapBit(byte[] bitmap, int track, int sector)
        {
            int index;
            byte mask;
            if (!scanner.TryGetBitmapBitIndex(track, sector, out index, out mask))
                return false;
            return (bitmap[index] & mask) != 0;
        }

        private void SetBitmapBit(byte[] bitmap, int track, int sector, bool value)
        {
            int index;
            byte mask;
            if (!scanner.TryGetBitmapBitIndex(track, sector, out index, out mask))
                return;
            if (value)
                bitmap[index] |= mask;
            else
                bitmap[index] &= (byte)~mask;
        }

        //Free sectors, first-fit in the order the ROM's own allocator walks: track 1
        //upwards, sector 0 upwards, track 0 never offered. Marks each taken sector in the
        //caller's bitmap copy - the copy goes back to the image once the whole operation
        //is done.
        private List<SectorPosition> AllocateSectors(byte[] bitmap, int count)
        {
            var allocated = new List<SectorPosition>();
            for (int track = 1; track < scanner.TrackCount && allocated.Count < count; track++)
                for (int sector = 0; sector < scanner.SectorsPerTrack && allocated.Count < count; sector++)
                {
                    if (GetBitmapBit(bitmap, track, sector))
                        continue;
                    allocated.Add(new SectorPosition { Track = track, Sector = sector });
                    SetBitmapBit(bitmap, track, sector, true);
                }
            if (allocated.Count < count)
                throw new IOException(string.Format(
                    "The disk is full: {0} free sector(s) were needed and none are left.", count));
            return allocated;
        }

        //A file's payload across its chain's sectors: 126 bytes each, chained by the
        //pointer at [126]/[127] (00 00 ends), cut short on a broken chain rather than
        //wandering it. A loop is a broken chain, not an image.
        private ChainWalk WalkChain(int startTrack, int startSector)
        {
            var walk = new ChainWalk();
            int track = startTrack;
            int sector = startSector;
            var visited = new HashSet<int>();
            while (track >= 0 && track < scanner.TrackCount && sector >= 0 && sector < scanner.SectorsPerTrack)
            {
                if (!visited.Add(track * scanner.SectorsPerTrack + sector))
                    break;
                var data = ReadSectorData(track, sector);
                walk.Positions.Add(new SectorPosition { Track = track, Sector = sector });
                walk.Sectors.Add(data);
                if (data[126] == 0 && data[127] == 0)
                    break;
                int nextTrack = data[126];
                int nextSector = data[127];
                track = nextTrack;
                sector = nextSector;
            }
            return walk;
        }

        //The payload written across the allocated sectors: each holds 126 bytes and a
        //pointer to the next, the last the 00 00 that ends the chain.
        private void WriteChainPayload(byte[] payload, List<SectorPosition> positions)
        {
            int at = 0;
            for (int i = 0; i < positions.Count; i++)
            {
                bool last = i == positions.Count - 1;
                int chunkLength = Math.Min(PayloadPerSector, payload.Length - at);
                var sectorBytes = new byte[128];
                Array.Copy(payload, at, sectorBytes, 0, chunkLength);
                if (!last)
                {
                    sectorBytes[126] = (byte)positions[i + 1].Track;
                    sectorBytes[127] = (byte)positions[i + 1].Sector;
                }
                WriteSectorData(positions[i].Track, positions[i].Sector, sectorBytes);
                at += chunkLength;
            }
        }

        //One directory record's position and reading: where its 16 bytes sit in the image,
        //what type it claims, and the name its field holds (null when it is not one).
        private class DirSlot
        {
            public int Track;
            public int Sector;
            public int Record;
            public int Offset;
            public byte Type;
            public string Name;
        }

        //A directory's records in reading order, plus where its chain ends: the root has
        //no chain (its last sector is track 0 sector 0's territory and needs no link), a
        //subdirectory's last chain sector carries the link its next record would extend.
        private class DirectorySlots
        {
            public List<DirSlot> Slots = new List<DirSlot>();
            public int LastSectorTrack;
            public int LastSector;
            public int LinkOffset = -1;
        }

        private DirSlot NewSlot(int track, int sector, int record, int offset)
        {
            return new DirSlot
            {
                Track = track,
                Sector = sector,
                Record = record,
                Offset = offset,
                Type = working[offset],
                Name = DiskSectorScanner.ReadDosName(working, offset + 2),
            };
        }

        //The root directory's records: track 0 sectors 0 to 14, read sector by sector
        //until the first zero record says the directory is over.
        private DirectorySlots RootSlots()
        {
            var slots = new DirectorySlots { LastSectorTrack = 0, LastSector = 0 };
            for (int sector = 0; sector <= DirectoryLastSector; sector++)
            {
                ReadSectorData(0, sector);   // unframed reads as zeroes; the data offset is all that matters
                int baseOffset = RecordOffset(0, sector) + DataAt;
                for (int record = 0; record < RootRecordsPerSector; record++)
                {
                    int offset = baseOffset + record * RecordLength;
                    slots.Slots.Add(NewSlot(0, sector, record, offset));
                    if (working[offset] == TypeEnd)
                        return slots;
                }
            }
            return slots;
        }

        //A subdirectory's records: its chain walked sector by sector, seven records a
        //sector - slot 7's bytes are the chain pointer's - a zero record ending that
        //sector's records and the zero link ending the chain.
        private DirectorySlots SubdirSlots(DiskFile directory)
        {
            var slots = new DirectorySlots();
            var visited = new HashSet<int>();
            int track = directory.StartTrack;
            int sector = directory.StartSector;
            while (track >= 0 && track < scanner.TrackCount && sector >= 0 && sector < scanner.SectorsPerTrack)
            {
                if (!visited.Add(track * scanner.SectorsPerTrack + sector))
                    break;
                var data = ReadSectorData(track, sector);
                int baseOffset = RecordOffset(track, sector) + DataAt;
                bool sectorEnded = false;
                for (int record = 0; record < SubdirRecordsPerSector; record++)
                {
                    int offset = baseOffset + record * RecordLength;
                    slots.Slots.Add(NewSlot(track, sector, record, offset));
                    if (working[offset] == TypeEnd)
                    {
                        sectorEnded = true;
                        break;
                    }
                }
                slots.LastSectorTrack = track;
                slots.LastSector = sector;
                slots.LinkOffset = baseOffset + 126;
                if (sectorEnded)
                    break;
                if (data[126] == 0 && data[127] == 0)
                    break;                       // zero link ends the chain
                track = data[126];
                sector = data[127];
            }
            return slots;
        }

        private DirectorySlots SlotsOf(DiskFile directory)
        {
            return directory != null && directory.FileType == TypeSubdir ? SubdirSlots(directory) : RootSlots();
        }

        //The names the target directory's records already hold, uppercased, so a new name
        //cannot collide with one - the shared 8-character namespace the builder keeps too.
        private List<string> DirectoryNames(DiskFile directory)
        {
            var names = new List<string>();
            foreach (var slot in SlotsOf(directory).Slots)
                if (slot.Name != null)
                    names.Add(slot.Name.ToUpperInvariant());
            return names;
        }

        //The free slot a record goes into: the root's first zero or skipped slot, a
        //subdirectory's first free record of its last chain sector - or, when that sector
        //holds all seven, a new chain sector linked on. The new sector's position is
        //marked in the caller's bitmap copy.
        private DirSlot FindDirectorySlot(DiskFile directory, byte[] bitmap)
        {
            var slots = SlotsOf(directory);
            foreach (var slot in slots.Slots)
            {
                if (slot.Type == TypeEnd || slot.Type == TypeSkip)
                {
                    if (directory != null && directory.FileType == TypeSubdir && slot.Sector != slots.LastSector)
                        continue;   // only the last chain sector takes new records
                    return slot;
                }
            }
            if (directory == null || directory.FileType != TypeSubdir)
                throw new IOException("The disk's directory is full (120 records).");
            return AppendSubdirSector(slots, bitmap);
        }

        //Links a fresh sector onto the end of a subdirectory's chain and returns its
        //first record's position. The old last sector's zero link becomes the pointer to
        //the new one.
        private DirSlot AppendSubdirSector(DirectorySlots slots, byte[] bitmap)
        {
            if (slots.LinkOffset < 0)
                throw new IOException("The subdirectory's chain has no sector to extend.");
            var position = AllocateSectors(bitmap, 1)[0];
            EnsureSectorFramed(position.Track, position.Sector);
            working[slots.LinkOffset] = (byte)position.Track;
            working[slots.LinkOffset + 1] = (byte)position.Sector;
            WriteSectorChecksum(slots.LastSectorTrack, slots.LastSector);
            return NewSlot(position.Track, position.Sector, 0, RecordOffset(position.Track, position.Sector) + DataAt);
        }

        //Writes a 16-byte directory record: type, ':', name (8 chars padded), start track,
        //start sector, start address LE, end address LE. The sector's checksum is repaired
        //afterwards.
        private void WriteRecord(DirSlot slot, byte type, string dosName, int startTrack, int startSector,
            ushort startAddr, ushort endAddr)
        {
            int offset = slot.Offset;
            working[offset] = type;
            working[offset + 1] = DirSeparator;
            var nameBytes = System.Text.Encoding.ASCII.GetBytes(dosName.PadRight(8));
            for (int b = 0; b < 8; b++)
                working[offset + 2 + b] = nameBytes[b];
            working[offset + 10] = (byte)startTrack;
            working[offset + 11] = (byte)startSector;
            working[offset + 12] = (byte)(startAddr & 0xFF);
            working[offset + 13] = (byte)(startAddr >> 8);
            working[offset + 14] = (byte)(endAddr & 0xFF);
            working[offset + 15] = (byte)(endAddr >> 8);
            WriteSectorChecksum(slot.Track, slot.Sector);
        }

        //The directory record a file's removal edits: found by name, type and start
        //position within the directory the file sits in.
        private DirSlot FindDirectoryRecord(DiskFile file)
        {
            var parent = ResolveParent(file);
            foreach (var slot in SlotsOf(parent).Slots)
            {
                if (slot.Type == TypeEnd || slot.Type == TypeSkip || slot.Name == null)
                    continue;
                if (slot.Name == file.Name && slot.Type == (byte)file.FileType
                    && working[slot.Offset + 10] == (byte)file.StartTrack)
                    return slot;
            }
            throw new IOException(string.Format("'{0}' has no record in its directory any more.", file.Name));
        }

        //The 'S' file a file sits inside, resolved from the path the scanner recorded:
        //null for a root file. The record's own directory, not a copy of the list the
        //caller may be holding from an older scan.
        private DiskFile ResolveParent(DiskFile file)
        {
            string parentPath = DirectoryPathOf(file);
            if (parentPath.Length == 0)
                return null;
            scanner.EnsureScanned();
            foreach (var candidate in Files)
                if (candidate.FileType == TypeSubdir && OwnPathOf(candidate) == parentPath)
                    return candidate;
            throw new IOException(string.Format("'{0}': its parent directory is no longer on the disk.", file.Name));
        }

        private static string DirectoryPathOf(DiskFile file)
        {
            return file == null || file.ParentDirectory == null ? "" : file.ParentDirectory;
        }

        //The directory's own path, the way the scanner records it: the name itself when
        //it hangs off the root, or the parent's path plus its name. A file's ParentDirectory
        //holds the path of the directory it sits in, so this is what child counts, parent
        //lookups and the paths the editor returns have to be compared against.
        private static string OwnPathOf(DiskFile directory)
        {
            return string.IsNullOrEmpty(directory.ParentDirectory)
                ? directory.Name
                : directory.ParentDirectory + "\\" + directory.Name;
        }

        //A logical sector position, and the result of walking a chain: where it went and
        //what each sector held.
        private struct SectorPosition
        {
            public int Track;
            public int Sector;
        }

        private class ChainWalk
        {
            public List<SectorPosition> Positions = new List<SectorPosition>();
            public List<byte[]> Sectors = new List<byte[]>();
        }
    }
}