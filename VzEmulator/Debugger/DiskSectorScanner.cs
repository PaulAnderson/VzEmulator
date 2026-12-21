using System;
using System.Collections.Generic;
using VzEmulator.Peripherals;

namespace VzEmulator.Debugger
{
    //What a sector of a loaded image looks like: whether it was ever written to, and whether
    //what is there still verifies. The drive watcher paints a sector map from this.
    public enum SectorFillState
    {
        //No record structure at all: the track was never formatted.
        Blank,
        //A valid sector header and checksum, but the data is all zeroes.
        Formatted,
        //A valid sector header and checksum, with data in it.
        Written,
        //A header or a data checksum does not verify, or data is there with no header to
        //explain it: the sector is not trustworthy.
        Damaged,
    }

    //One file claimed by the CP/M-DOS directory: its name and where it starts. SectorCount
    //is filled in by walking the chain pointers, so a file whose chain is broken or loops
    //still reports the sectors that were reachable. FileType is the record's first byte -
    //'T' for a BASIC file, 'B' for a binary, 'D' for data, 'S' for a subdirectory - and the
    //load addresses are the directory record's start and end words: the low and high ends
    //of the address range the file occupies in memory as it loads. An 'S' file's chain is
    //not file data but directory records of the same shape as the root's, read and expanded
    //the way the root directory is.
    public class DiskFile
    {
        public string Name;
        public char FileType;
        public int StartTrack;
        public int StartSector;
        public int StartAddress;
        public int EndAddress;
        public int SectorCount;
        //The full path of the directory this entry sits in, backslash separated - "SUB"
        //for a file in a root-level subdirectory, "SUB\SUB2" one level deeper - and empty
        //for the root itself. A name is only unique within its own directory, so this is
        //what tells two files of the same name apart, and what a viewer groups a tree by.
        public string ParentDirectory;
    }

    //What the physical record framing one sector's slot holds: the gap and header bytes
    //around the slot's data, the IDAM's declared track and sector and their checksum, and
    //the data checksum as stored against the sum the data actually adds to. Every byte is
    //what the medium holds, not what it should hold - a slot whose header declares the
    //wrong track, or whose checksums do not add up, says so here rather than being folded
    //into the fill state. A sector the scan found no header candidate for has no record.
    public class SectorRecordInfo
    {
        //The seven bytes before the IDAM marker - the gap1 (six sync bytes and its zero),
        //or whatever sits there if the medium does not.
        public byte[] Gap1;
        //The IDAM itself: FE E7 18 C3, the declared track, the declared sector, and the
        //checksum byte that should be (track + sector) & 0xFF.
        public byte[] Idam;
        //The ten bytes after the IDAM: five sync bytes, the gap's zero, then the IDAM
        //marker read backwards as the end marker.
        public byte[] Gap2;
        public int IdamTrack;
        public int IdamSector;
        public byte IdamChecksum;
        //Whether the IDAM's declared track is the track the slot sits on, and whether its
        //checksum byte matches the declared track and sector.
        public bool IdamTrackValid;
        public bool IdamChecksumValid;
        //The absolute offset of the 128 data bytes, as the scan settled on it.
        public int DataOffset;
        //The two checksum bytes the medium holds after the data, little-endian, against
        //the sum the data bytes actually add to - and whether they are the same number.
        public ushort StoredDataChecksum;
        public ushort ComputedDataChecksum;
        public bool DataChecksumValid;
    }

    //What a single sector's link says about the file the directory chains through it: which
    //file, how far into its chain the sector sits, the address the sector's 126 bytes load
    //at, and the link bytes it holds at 126 and 127. A sector no file claims has no entry.
    public class SectorLinkInfo
    {
        public string Name;
        public char FileType;
        public int ChainIndex;
        public int LoadAddress;
        public int NextTrack;
        public int NextSector;
    }

    //Reads a disk image and classifies every sector of every track, the way the sector maps
    //of real disk tools do. The .dsk layout it reads is the one both Drive and FluxDisk hold
    //their media in: a track of TrackLength bytes, SectorsPerTrack 154-byte slots a track -
    //seven bytes of gap, the FE E7 18 C3 header with track, sector and checksum, ten bytes
    //of gap, the 128 data bytes and the two-byte checksum that follows them. How many tracks,
    //how long a track and how many slots a track - the medium says, not a stock constant.
    //
    //The layout is a stock one, and images do not always keep to it: a writer that leaves
    //gaps a byte or two long, or a live write the drive placed where it guessed, can leave
    //a sector's data a few bytes off the stock offset. The scan therefore reads each slot
    //around the stock offsets - looking for the header, then for the gap marker that ends
    //it, then trusting the first data block whose checksum verifies - rather than only at
    //them, and remembers where each sector's data actually sits.
    //
    //On top of the fill states it reads the CP/M-DOS file system when one is present: the
    //directory on track 0, the chain pointers in each file's sectors, and the allocation
    //bitmap in track 0 sector 15. That says which sector belongs to which file, and which
    //sectors the allocator has handed out but no directory record claims.
    //
    //The scan is done once per image and kept until the image changes or a write lands on
    //the track, so a window redrawing thirty times a second never rescans. ScanVersion
    //counts every change, so a view can tell whether its cached picture is stale.
    public class DiskSectorScanner
    {
        public const int SectorSlotLength = 154;

        //The geometry the scan reads at, taken from the medium at Scan time: a disk can hold
        //more sectors a track or reach past the stock forty tracks, and only the medium says
        //which it is. A medium that has not said otherwise scans at the stock shape.
        public int TrackLength = 2480;
        public int SectorsPerTrack = 16;
        public int TrackCount = 40;

        private const int HeaderAt = 7;        // FE E7 18 C3 within a slot
        private const int DataAt = 24;         // the 128 data bytes within a slot

        //How far from the stock slot offsets a sector's structure may sit. The windows are
        //wide enough for the mis-lengthed gaps a live write or an older image leaves, and
        //narrow enough that a neighbouring slot's structure cannot be mistaken for one's.
        private const int HeaderWindow = 4;    // the header within this many bytes of +7
        private const int GapBefore = 4;       // the gap2 marker up to this far before h+7
        private const int GapAfter = 16;       // the data up to this far after h+7

        //Track 0 holds the file system rather than files: sectors 0-14 are the directory
        //and sector 15 the allocation bitmap.
        private const int DirectoryFirstSector = 0;
        private const int DirectoryLastSector = 14;
        private const int BitmapSector = 15;
        private const int DirectoryRecordsPerSector = 8;
        private const int DirectoryRecordLength = 16;

        private IMemoryAccessor media;
        private bool valid;
        private int scanVersion;
        //Sized for the geometry AdoptGeometry puts in, so they are reallocated when it does.
        private SectorFillState[] sectorStates;
        private bool[] trackHasRecords;
        private bool[] trackHasData;
        //Where each slot's 128 data bytes actually start, absolute within the medium,
        //filled in by ScanSlot. A slot whose data never verified reads at the stock
        //offset: its bytes are untrustworthy either way.
        private int[] sectorDataAt;
        //Where each slot's IDAM marker - the FE of its header - sits, absolute within the
        //medium, filled in by ScanSlot: the verifying header when there is one, the first
        //header candidate otherwise, and -1 when the slot holds no marker at all.
        private int[] sectorHeaderAt;
        private readonly List<DiskFile> files = new List<DiskFile>();
        private readonly Dictionary<int, SectorLinkInfo> sectorLinks = new Dictionary<int, SectorLinkInfo>();
        //How many of each file's claimed sectors fail to verify, filled in with the chain
        //walks. A file the directory chains through never appears; the rest hold a count.
        private readonly Dictionary<string, int> damagedSectorsByFile = new Dictionary<string, int>();
        //The circular references the directory scan found: a subdirectory whose records
        //point back into a directory it is itself inside. Each entry names the subdirectory;
        //the viewer shows them rather than pretending the tree is sound.
        private readonly List<string> directoryLoops = new List<string>();
        private bool[] allocatedSector;

        //Starts on the stock geometry, so the arrays are sized and ready even before the
        //first Scan, and Scan's AdoptGeometry re-sizes them for whatever the medium holds.
        public DiskSectorScanner()
        {
            AdoptGeometry(null);
        }

        //How the slot reads: its state, and whether any of its 128 data bytes is non-zero.
        private struct SlotReading
        {
            public SectorFillState State;
            public bool HasData;
        }

        //The medium behind the scan, so a view can ask it for anything the .dsk shape
        //does not expose - a FluxDisk, for instance, where the sectors sit on the platter.
        public IMemoryAccessor Medium { get { return media; } }

        //Counts every Scan and Invalidate, so a view holding a cached picture knows when
        //to rebuild it.
        public int ScanVersion { get { return scanVersion; } }

        //Point the scanner at a medium and mark everything stale. A medium that is replaced
        //under the same reference - a reload of the same image - must be rescanned too, so
        //the caller says when the image changed rather than the scanner trying to notice.
        public void Scan(IMemoryAccessor medium)
        {
            media = medium;
            valid = false;
            scanVersion++;
            AdoptGeometry(medium);
        }

        //The shape the arrays are sized for, taken from the medium. A flux medium is decoded
        //in full first: decoding a track can re-shape the medium - a sector found above the
        //expected count raises the sector count for the whole disk - so the geometry is only
        //final once everything is decoded.
        private void AdoptGeometry(IMemoryAccessor medium)
        {
            TrackLength = 2480;
            SectorsPerTrack = 16;
            TrackCount = 40;
            if (medium is FluxDisk flux)
            {
                flux.DecodeAll();
                TrackLength = flux.TrackLength;
                SectorsPerTrack = flux.SectorsPerTrack;
                TrackCount = flux.Tracks;
            }
            else if (medium is Disk disk)
            {
                TrackLength = disk.TrackLength;
                SectorsPerTrack = disk.SectorsPerTrack;
                TrackCount = disk.Tracks;
            }
            sectorStates = new SectorFillState[TrackCount * SectorsPerTrack];
            sectorDataAt = new int[TrackCount * SectorsPerTrack];
            sectorHeaderAt = new int[TrackCount * SectorsPerTrack];
            allocatedSector = new bool[TrackCount * SectorsPerTrack];
            trackHasRecords = new bool[TrackCount];
            trackHasData = new bool[TrackCount];
        }

        //Drop any cached reading, so the next question rescans. Used when a write lands.
        public void Invalidate()
        {
            valid = false;
            scanVersion++;
        }

        public SectorFillState StateOf(int track, int slot)
        {
            EnsureScanned();
            return sectorStates[track * SectorsPerTrack + slot];
        }

        //The 128 data bytes of one sector, whether or not they verify. The data-density
        //colouring of the ring view reads this; a sector that was never formatted reads
        //as whatever garbage the medium holds there.
        public byte[] SectorDataOf(int track, int slot)
        {
            EnsureScanned();
            return ReadSectorData(track, slot);
        }

        //The physical record framing of one sector's slot as the medium holds it: the gap
        //bytes around the header, the IDAM's declared track, sector and checksum, and the
        //data checksum as stored against the sum the data adds to. False when the slot
        //holds no header marker at all - a track that was never formatted - rather than a
        //record whose bytes fail to verify: that record is here, with its faults stated.
        public bool TryGetSectorRecord(int track, int slot, out SectorRecordInfo info)
        {
            info = null;
            EnsureScanned();
            int at = track * TrackLength + slot * SectorSlotLength;
            int headerAt = sectorHeaderAt[track * SectorsPerTrack + slot];
            if (headerAt < 0)
                return false;

            var idam = ReadBytesAt(headerAt, 7);
            info = new SectorRecordInfo
            {
                Gap1 = ReadBytesAt(headerAt - 7, 7),
                Idam = idam,
                Gap2 = ReadBytesAt(headerAt + 7, 10),
                IdamTrack = idam[4],
                IdamSector = idam[5],
                IdamChecksum = idam[6],
            };
            info.IdamTrackValid = info.IdamTrack == track;
            info.IdamChecksumValid = info.IdamChecksum == (byte)((info.IdamTrack + info.IdamSector) & 0xFF);

            int dataAt = sectorDataAt[track * SectorsPerTrack + slot];
            info.DataOffset = dataAt;
            int sum = 0;
            for (int i = 0; i < 128; i++)
                sum += ByteAt(dataAt + i);
            info.ComputedDataChecksum = (ushort)(sum & 0xFFFF);
            info.StoredDataChecksum = (ushort)(ByteAt(dataAt + 128) | (ByteAt(dataAt + 129) << 8));
            info.DataChecksumValid = info.StoredDataChecksum == info.ComputedDataChecksum;
            return true;
        }

        //A run of medium bytes, read one at a time so a window that hangs off either end
        //of the medium reads zeros rather than throwing - the same rule ByteAt keeps.
        private byte[] ReadBytesAt(int offset, int length)
        {
            var bytes = new byte[length];
            for (int i = 0; i < length; i++)
                bytes[i] = ByteAt(offset + i);
            return bytes;
        }

        //The files the directory claims, in directory order. Empty when the medium holds
        //no CP/M-DOS directory - a blank or unrecognised image.
        public IList<DiskFile> Files { get { return files; } }

        //The circular directory references the scan found, one description each: a
        //subdirectory whose records point back into a directory it is itself inside.
        public IList<string> DirectoryLoops { get { return directoryLoops; } }

        //The name of the file the directory chains through this sector, null when no file
        //claims it.
        public string FileOf(int track, int slot)
        {
            EnsureScanned();
            SectorLinkInfo link;
            return sectorLinks.TryGetValue(track * SectorsPerTrack + slot, out link) ? link.Name : null;
        }

        //The full picture of what a sector's link says, for a viewer that wants more than
        //the name: the file, the sector's place in the chain, its load address, and the
        //next link as stored. False when no file claims the sector.
        public bool TryGetSectorLink(int track, int slot, out SectorLinkInfo link)
        {
            EnsureScanned();
            return sectorLinks.TryGetValue(track * SectorsPerTrack + slot, out link);
        }

        //The whole file a sector belongs to, concatenated from the first sector of its
        //chain through the links to its end, together with the address it loads at. The
        //image holds the file's 126 payload bytes per sector - link bytes included in none
        //of them - so a viewer can disassemble or render the file as one block of memory
        //rather than one sector at a time. False when no file claims the sector, when the
        //chain breaks or loops, or when the file is larger than the medium could hold.
        public bool TryBuildChainImage(int track, int slot, out byte[] image, out int baseAddress)
        {
            image = null;
            baseAddress = 0;
            EnsureScanned();
            SectorLinkInfo link;
            if (!sectorLinks.TryGetValue(track * SectorsPerTrack + slot, out link))
                return false;
            var file = FindFile(link.Name);
            if (file == null)
                return false;
            baseAddress = file.StartAddress;

            var visited = new HashSet<int>();
            var payload = new List<byte>(Math.Max(0, file.SectorCount) * 126);
            int curTrack = file.StartTrack;
            int curSector = file.StartSector;
            for (int step = 0; step < TrackCount * SectorsPerTrack; step++)
            {
                if (curTrack >= TrackCount || curSector < 0 || curSector >= SectorsPerTrack)
                    break;
                int curSlot = SlotForSector(curSector);
                if (!visited.Add(curTrack * SectorsPerTrack + curSlot))
                    return false;                     // a loop is a broken chain, not an image
                var data = ReadSectorData(curTrack, curSlot);
                for (int i = 0; i < 126; i++)
                    payload.Add(data[i]);
                if (data[126] == 0 && data[127] == 0)
                    break;
                curTrack = data[126];
                curSector = data[127];
            }
            image = payload.ToArray();
            return true;
        }

        //The positions a file's chain occupies, in chain order: two lists that match one
        //another, track and sector. False when the file is null, when the chain breaks or
        //loops, or when it runs off the medium without reaching its zero link - a position
        //list that is wrong is worse than none, so an unreadable chain claims nothing.
        //This is what frees a file's sectors on a delete, and what shows where it sits.
        public bool TryGetChainSectors(DiskFile file, out List<int> tracks, out List<int> sectors)
        {
            tracks = new List<int>();
            sectors = new List<int>();
            EnsureScanned();
            if (file == null)
                return false;
            var visited = new HashSet<int>();
            int track = file.StartTrack;
            int sector = file.StartSector;
            bool endedAtLink = false;
            for (int step = 0; step < TrackCount * SectorsPerTrack; step++)
            {
                if (track >= TrackCount || sector < 0 || sector >= SectorsPerTrack)
                    break;
                int slot = SlotForSector(sector);
                if (!visited.Add(track * SectorsPerTrack + slot))
                    break;                          // a loop is a broken chain, not an image
                tracks.Add(track);
                sectors.Add(sector);
                var data = ReadSectorData(track, slot);
                if (data[126] == 0 && data[127] == 0)
                {
                    endedAtLink = true;
                    break;
                }
                track = data[126];
                sector = data[127];
            }
            return endedAtLink;
        }

        //The shape of the allocation bitmap: bytes per track group - two, or three when the
        //disk holds more than sixteen sectors a track - and the length of the whole bitmap,
        //one group per track past the first.
        public int BitmapBytesPerTrack { get { return SectorsPerTrack >= 17 ? 3 : 2; } }
        public int BitmapLength { get { return (TrackCount - 1) * BitmapBytesPerTrack; } }

        //Where the bitmap's bytes sit, so an editor can read them, flip a bit and write
        //them back without re-deriving the layout: the first chunk at track 0 sector 15's
        //data, and the spill - when the bitmap outgrows one sector on a disk of more than
        //sixteen a track - in the next slot, the way ParseBitmap reads it. Offsets are
        //absolute within the medium and at the stock data offset, which is where a writer
        //that frames sectors stock-ly puts them.
        public void GetBitmapChunkOffsets(out int firstOffset, out int firstLength, out int spillOffset, out int spillLength)
        {
            int needed = BitmapLength;
            int inFirst = Math.Min(needed, 128);
            firstOffset = SlotForSector(BitmapSector) * SectorSlotLength + DataAt;
            firstLength = inFirst;
            if (needed > inFirst)
            {
                spillOffset = SlotForSector((BitmapSector + 1) % SectorsPerTrack) * SectorSlotLength + DataAt;
                spillLength = needed - inFirst;
            }
            else
            {
                spillOffset = -1;
                spillLength = 0;
            }
        }

        //The byte and bit-mask holding one sector's allocation bit within the bitmap's
        //bytes: group (track - 1), the byte of the group for the sector's eighth, and the
        //bit within it. False when the position is not one the bitmap holds - track 0 and
        //anything past the disk's tracks.
        internal bool TryGetBitmapBitIndex(int track, int sector, out int index, out byte mask)
        {
            index = 0;
            mask = 0;
            if (track < 1 || track >= TrackCount || sector < 0 || sector >= SectorsPerTrack)
                return false;
            index = (track - 1) * BitmapBytesPerTrack + (sector >> 3);
            mask = (byte)(1 << (sector & 7));
            return true;
        }

        //The file entry by name, or null: names are unique in a directory, and the links
        //hold the name rather than the entry itself so a walk can stay cheap.
        private DiskFile FindFile(string name)
        {
            foreach (var file in files)
            {
                if (file.Name == name)
                    return file;
            }
            return null;
        }

        //How many of the sectors a file's chain claimed do not verify: zero for a file the
        //directory does not chain through, and for one whose every sector still reads clean.
        //The Files panel of the drive watcher uses it to mark a file whose data is damaged.
        public int DamagedSectorsOf(string name)
        {
            EnsureScanned();
            int damaged;
            return damagedSectorsByFile.TryGetValue(name, out damaged) ? damaged : 0;
        }

        //True when the allocation bitmap marks this sector as handed out, whether or not
        //a directory record leads to it.
        public bool IsAllocated(int track, int slot)
        {
            EnsureScanned();
            return allocatedSector[track * SectorsPerTrack + slot];
        }

        //True when any sector of the track holds data rather than only zeroes.
        public bool TrackHasData(int track)
        {
            EnsureScanned();
            return trackHasData[track];
        }

        //True when any sector of the track has a readable record structure.
        public bool TrackHasRecords(int track)
        {
            EnsureScanned();
            return trackHasRecords[track];
        }

        //Everything the scan reads, read now: the file list, the chain walks and the bitmap
        //are all built on the first question asked of them. Public because the disk editor
        //reads the parsed file system directly - the Files property hands back a list that
        //is only meaningful once a scan has happened.
        public void EnsureScanned()
        {
            if (valid)
                return;
            valid = true;
            if (media == null)
                return;
            for (int track = 0; track < TrackCount; track++)
                ScanTrack(track);
            ParseFileSystem();
        }

        //Reads the CP/M-DOS file system off the medium: the directory records of track 0,
        //the chain each record points into, the subdirectories those records open, and the
        //allocation bitmap. A medium without a recognisable directory simply ends up with
        //no files claimed, which is how the ring view tells a formatted-but-fileless disk
        //from one holding files.
        private void ParseFileSystem()
        {
            files.Clear();
            sectorLinks.Clear();
            damagedSectorsByFile.Clear();
            directoryLoops.Clear();
            Array.Clear(allocatedSector, 0, allocatedSector.Length);

            ParseDirectoryRecords();
            foreach (var file in files)
                WalkFileChain(file);
            ExpandSubdirectories();
            CountDamagedSectors();
            ParseBitmap();
        }

        //Tallies the claimed sectors that do not verify, per file, once the chain walks have
        //said which sector belongs to whom. A file whose chain breaks at a damaged sector's
        //unreadable pointers is undercounted here the same way its claimed sectors are - the
        //count says which of the sectors the file is known to reach are damaged, not that a
        //file of that many sectors is entirely there.
        private void CountDamagedSectors()
        {
            foreach (var pair in sectorLinks)
            {
                if (sectorStates[pair.Key] != SectorFillState.Damaged)
                    continue;
                int damaged;
                damagedSectorsByFile.TryGetValue(pair.Value.Name, out damaged);
                damagedSectorsByFile[pair.Value.Name] = damaged + 1;
            }
        }

        //The root directory of track 0: its sectors read one by one until the directory's
        //zero record says it is over.
        private void ParseDirectoryRecords()
        {
            for (int sector = DirectoryFirstSector; sector <= DirectoryLastSector; sector++)
            {
                var data = ReadSectorData(0, SlotForSector(sector));
                var claimed = new List<DiskFile>();
                bool continues = ParseDirectorySector(data, claimed, "");
                files.AddRange(claimed);
                if (!continues)
                    return;                         // end of directory
            }
        }

        //One sector's eight sixteen-byte records claimed into a directory's file list, the
        //rule the root and every subdirectory is read by: the type byte picks the file, the
        //name and its positions are read the same way wherever they sit, and a zero type
        //ends the records this sector holds. False when it does - the root stops the whole
        //directory on it, and a chained subdirectory weighs it against the sector's link
        //bytes before carrying on to the next one. The parent's path goes on every record
        //claimed, so the caller's list knows where each entry sits.
        private bool ParseDirectorySector(byte[] data, List<DiskFile> claimed, string parentDirectory)
        {
            for (int record = 0; record < DirectoryRecordsPerSector; record++)
            {
                int at = record * DirectoryRecordLength;
                byte type = data[at];
                if (type == 0x00)
                    return false;                   // end of directory
                if (type == 0x01)
                    continue;                        // a slot the disk filled has skipped
                if (type != 0x54 && type != 0x42 && type != 0x44 && type != 0x53)
                    continue;                        // not a record this reader knows

                string name = ReadDosName(data, at + 2);
                if (name == null)
                    continue;
                int startTrack = data[at + 10];
                if (startTrack >= TrackCount)
                    continue;
                claimed.Add(new DiskFile
                {
                    Name = name,
                    FileType = (char)type,
                    StartTrack = startTrack,
                    StartSector = data[at + 11],
                    StartAddress = data[at + 12] | (data[at + 13] << 8),
                    EndAddress = data[at + 14] | (data[at + 15] << 8),
                    ParentDirectory = parentDirectory,
                });
            }
            return true;
        }

        //The subdirectories the directory claims, opened from the root down: each 'S' file's
        //chain is a directory of records in the root's own shape, so its sectors are parsed
        //just like the root's, the files they claim walked, and the subdirectories among
        //them opened in turn. A subdirectory whose records point back into a directory it
        //is itself inside is a loop rather than a tree - the alert a broken disk owes - and
        //is recorded rather than followed.
        private void ExpandSubdirectories()
        {
            //A snapshot: expansion adds to the file list, and the list must not move
            //underneath the walk that began it.
            var roots = new List<DiskFile>(files);
            var path = new HashSet<int>();
            var expanded = new HashSet<int>();
            foreach (var file in roots)
            {
                if (file.FileType == 0x53)
                    ExpandSubdirectory(file, path, expanded, "");
            }
        }

        //One subdirectory opened: its chain parsed into records, its files claimed, and the
        //subdirectories among them opened with the ancestry so far, so a record pointing
        //back into it is seen as the loop it is. A subdirectory already opened through
        //another branch of the tree is simply already done. The parent's path goes on every
        //entry claimed from the chain, and becomes the parent's own for the subdirectories
        //among them, so every entry in the list carries the full path it sits at.
        private void ExpandSubdirectory(DiskFile subdir, HashSet<int> path, HashSet<int> expanded, string parentDirectory)
        {
            int startKey = subdir.StartTrack * SectorsPerTrack + SlotForSector(subdir.StartSector);
            if (path.Contains(startKey))
            {
                directoryLoops.Add(subdir.Name + " points back into a directory it is inside");
                return;
            }
            if (!expanded.Add(startKey))
                return;
            path.Add(startKey);
            var contained = ParseDirectoryChain(subdir, DirectoryPathOf(subdir));
            path.Remove(startKey);
            foreach (var entry in contained)
                WalkFileChain(entry);
            foreach (var entry in contained)
            {
                if (entry.FileType == 0x53)
                    ExpandSubdirectory(entry, path, expanded, DirectoryPathOf(subdir));
            }
        }

        //The path a directory entry sits at: its own name when it hangs off the root, or
        //the parent's path with its own name appended.
        private static string DirectoryPathOf(DiskFile directory)
        {
            return directory.ParentDirectory == null || directory.ParentDirectory.Length == 0
                ? directory.Name
                : directory.ParentDirectory + "\\" + directory.Name;
        }

        //One subdirectory's chain read as directory records: each sector holds records in
        //the root's own shape, and the chain runs from sector to sector on its link bytes.
        //A sector's zero record ends only the records that sector holds - the last two bytes
        //of a chained sector are the link, not a record - so the zero link is what ends the
        //chain. The records it claims come back for the caller to walk and, when they are
        //subdirectories, open. The path given goes on every record claimed.
        private List<DiskFile> ParseDirectoryChain(DiskFile subdir, string parentDirectory)
        {
            var claimed = new List<DiskFile>();
            var visited = new HashSet<int>();
            int track = subdir.StartTrack;
            int sector = subdir.StartSector;
            for (int step = 0; step < TrackCount * SectorsPerTrack; step++)
            {
                if (track >= TrackCount || sector < 0 || sector >= SectorsPerTrack)
                    break;
                int slot = SlotForSector(sector);
                int key = track * SectorsPerTrack + slot;
                if (!visited.Add(key))
                    break;                          // the chain loops: it has said all it will
                var data = ReadSectorData(track, slot);
                ParseDirectorySector(data, claimed, parentDirectory);  // a zero record ends this sector's records
                if (data[126] == 0 && data[127] == 0)
                    break;                              // the zero link ends the chain
                track = data[126];
                sector = data[127];
            }
            files.AddRange(claimed);
            return claimed;
        }

        //Follows a file's chain pointers from its directory position, claiming each sector
        //it reaches. A pointer that loops or leaves the disk ends the walk rather than
        //spinning, and a sector already claimed by an earlier file is left to that file.
        private void WalkFileChain(DiskFile file)
        {
            var visited = new HashSet<int>();
            int track = file.StartTrack;
            int sector = file.StartSector;
            for (int step = 0; step < TrackCount * SectorsPerTrack; step++)
            {
                if (track >= TrackCount || sector < 0 || sector >= SectorsPerTrack)
                    break;
                int slot = SlotForSector(sector);
                int key = track * SectorsPerTrack + slot;
                if (!visited.Add(key))
                    break;
                file.SectorCount++;
                var data = ReadSectorData(track, slot);
                var link = new SectorLinkInfo
                {
                    Name = file.Name,
                    FileType = file.FileType,
                    ChainIndex = file.SectorCount - 1,
                    LoadAddress = file.StartAddress + (file.SectorCount - 1) * 126,
                    NextTrack = data[126],
                    NextSector = data[127],
                };
                sectorLinks[key] = link;
                int nextTrack = data[126];
                int nextSector = data[127];
                if (nextTrack == 0 && nextSector == 0)
                    break;
                track = nextTrack;
                sector = nextSector;
            }
        }

        //The bitmap on track 0 sector 15: two or three bytes per track - the first byte's bits
        //are sectors 0-7 of that track, the second's sectors 8-15, a third's sectors 16 and up
        //when the disk holds more than sixteen a track. Group g is track g+1. A bitmap that
        //does not fit one sector spills into the next one on tracks that hold at least
        //seventeen sectors, the way PaulDos lays it out.
        private void ParseBitmap()
        {
            int bytesPerTrack = SectorsPerTrack >= 17 ? 3 : 2;
            int needed = (TrackCount - 1) * bytesPerTrack;
            var bitmap = new byte[needed];
            int inFirst = Math.Min(needed, 128);
            Array.Copy(ReadSectorData(0, SlotForSector(BitmapSector)), bitmap, inFirst);
            if (needed > inFirst)
            {
                var spill = ReadSectorData(0, SlotForSector((BitmapSector + 1) % SectorsPerTrack));
                Array.Copy(spill, 0, bitmap, inFirst, Math.Min(needed - inFirst, 128));
            }
            for (int track = 1; track < TrackCount; track++)
            {
                int group = (track - 1) * bytesPerTrack;
                for (int bit = 0; bit < SectorsPerTrack; bit++)
                {
                    byte bitmapByte = bitmap[group + (bit >> 3)];
                    if ((bitmapByte & (1 << (bit & 7))) == 0)
                        continue;
                    allocatedSector[track * SectorsPerTrack + SlotForSector(bit)] = true;
                }
            }
        }

        //Eight characters of CP/M-DOS name, or null when the field is not one: empty, or
        //holding a byte no directory name would. Trailing spaces are dropped.
        internal static string ReadDosName(byte[] data, int offset)
        {
            var chars = new char[8];
            int length = 0;
            for (int i = 0; i < 8; i++)
            {
                byte b = data[offset + i];
                if (b == 0)
                    break;
                if (b < 0x20 || b > 0x7E)
                    return null;
                chars[length++] = (char)b;
            }
            while (length > 0 && chars[length - 1] == ' ')
                length--;
            return length == 0 ? null : new string(chars, 0, length);
        }

        //The physical slot that holds a logical sector number, per the medium's interleave.
        //Internal rather than private because the editor writes at the same interleave the
        //scan reads at, and the two must not derive it differently.
        internal int SlotForSector(int sector)
        {
            if (media is FluxDisk flux)
                return flux.SlotOfSector(sector);
            if (media is Disk disk)
                return disk.SlotOfSector(sector);
            var order = Disk.KnownSectorOrder(SectorsPerTrack);
            return order[sector % order.Length];
        }

        //The hundred and twenty-eight data bytes of a slot, at the offset ScanSlot settled
        //on: wherever the slot's gap lengths left them, or the stock offset when nothing
        //verified.
        private byte[] ReadSectorData(int track, int slot)
        {
            var data = new byte[128];
            int at = sectorDataAt[track * SectorsPerTrack + slot];
            for (int i = 0; i < data.Length; i++)
                data[i] = ByteAt(at + i);
            return data;
        }

        //A byte of the medium, or zero past the end: a slot the medium's length does not
        //reach is a sector that was never written to, not an out-of-bounds read.
        private byte ByteAt(int at)
        {
            if (media == null || at < 0 || at >= media.Size)
                return 0;
            return media[at];
        }

        private void ScanTrack(int track)
        {
            trackHasRecords[track] = false;
            trackHasData[track] = false;
            for (int slot = 0; slot < SectorsPerTrack; slot++)
            {
                var reading = ScanSlot(track, slot);
                int index = track * SectorsPerTrack + slot;
                sectorStates[index] = reading.State;
                if (reading.State != SectorFillState.Blank)
                    trackHasRecords[track] = true;
                if (reading.HasData)
                    trackHasData[track] = true;
            }
        }

        private SlotReading ScanSlot(int track, int slot)
        {
            int at = track * TrackLength + slot * SectorSlotLength;
            var reading = new SlotReading { State = SectorFillState.Blank };

            //The header, when it is there at all, tells us whether the slot can be trusted
            //before the hundred-odd data bytes are read. A writer that leaves its gaps a
            //byte or two off stock can push the header off its stock spot in the slot, so
            //look around the stock offset rather than only at it, and take the first
            //candidate whose track byte and checksum verify.
            bool sawHeader = false;
            int headerAt = -1;
            int firstHeaderAt = -1;
            for (int h = HeaderAt - HeaderWindow; h <= HeaderAt + HeaderWindow; h++)
            {
                if (ByteAt(at + h) != 0xFE || ByteAt(at + h + 1) != 0xE7
                    || ByteAt(at + h + 2) != 0x18 || ByteAt(at + h + 3) != 0xC3)
                    continue;
                sawHeader = true;
                if (firstHeaderAt < 0)
                    firstHeaderAt = h;
                if (ByteAt(at + h + 4) == track
                    && ByteAt(at + h + 6) == ((track + ByteAt(at + h + 5)) & 0xFF))
                {
                    headerAt = h;
                    break;
                }
            }

            //The data starts ten bytes past the gap2 marker, whose own position shifts with
            //the gap before it. Try the markers around the stock spot and take the first
            //whose hundred and twenty-eight data bytes and checksum still verify together;
            //a slot whose marker is unreadable falls back to the stock data offset.
            int dataAt = -1;
            if (headerAt >= 0)
            {
                for (int g = headerAt + 7 - GapBefore; g <= headerAt + 7 + GapAfter; g++)
                {
                    if (Gap2At(at + g) && DataVerifiesAt(at + g + 10))
                    {
                        dataAt = g + 10;
                        break;
                    }
                }
                if (dataAt < 0 && DataVerifiesAt(at + DataAt))
                    dataAt = DataAt;
            }

            //Whether the winning data - or the stock data, for a slot that never verified -
            //has anything in it, and where the read side of the scan should look for it.
            int readAt = dataAt >= 0 ? dataAt : DataAt;
            for (int i = 0; i < 128; i++)
            {
                if (ByteAt(at + readAt + i) != 0)
                {
                    reading.HasData = true;
                    break;
                }
            }
            sectorDataAt[track * SectorsPerTrack + slot] = at + readAt;
            sectorHeaderAt[track * SectorsPerTrack + slot] =
                headerAt >= 0 ? at + headerAt
                : sawHeader ? at + firstHeaderAt
                : -1;

            if (headerAt < 0)
                reading.State = sawHeader || reading.HasData ? SectorFillState.Damaged : SectorFillState.Blank;
            else if (dataAt < 0)
                reading.State = SectorFillState.Damaged;
            else if (reading.HasData)
                reading.State = SectorFillState.Written;
            else
                reading.State = SectorFillState.Formatted;
            return reading;
        }

        //True when the ten gap bytes that end a sector header sit at an absolute offset:
        //five sync bytes, the end of the gap, then the IDAM marker read backwards.
        private bool Gap2At(int at)
        {
            return ByteAt(at) == 0x80 && ByteAt(at + 1) == 0x80 && ByteAt(at + 2) == 0x80
                && ByteAt(at + 3) == 0x80 && ByteAt(at + 4) == 0x80 && ByteAt(at + 5) == 0x00
                && ByteAt(at + 6) == 0xC3 && ByteAt(at + 7) == 0x18 && ByteAt(at + 8) == 0xE7
                && ByteAt(at + 9) == 0xFE;
        }

        //True when the hundred and twenty-eight bytes at an absolute offset and the two
        //checksum bytes right after them verify: the way a sector's data and its checksum
        //belong together, wherever the gap lengths left them.
        private bool DataVerifiesAt(int at)
        {
            int sum = 0;
            for (int i = 0; i < 128; i++)
                sum += ByteAt(at + i);
            sum &= 0xFFFF;
            return sum == (ByteAt(at + 128) | (ByteAt(at + 129) << 8));
        }
    }
}