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
    //still reports the sectors that were reachable.
    public class DiskFile
    {
        public string Name;
        public int StartTrack;
        public int StartSector;
        public int SectorCount;
    }

    //Reads a disk image and classifies every sector of every track, the way the sector maps
    //of real disk tools do. The .dsk layout it reads is the one both Drive and FluxDisk hold
    //their media in: a track of TrackLength bytes, SectorsPerTrack 154-byte slots a track -
    //seven bytes of gap, the FE E7 18 C3 header with track, sector and checksum, ten bytes
    //of gap, the 128 data bytes and the two-byte checksum that follows them. How many tracks,
    //how long a track and how many slots a track - the medium says, not a stock constant.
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
        private const int ChecksumAt = 152;    // the two checksum bytes within a slot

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
        private readonly List<DiskFile> files = new List<DiskFile>();
        private readonly Dictionary<int, string> fileOfSector = new Dictionary<int, string>();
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

        //The files the directory claims, in directory order. Empty when the medium holds
        //no CP/M-DOS directory - a blank or unrecognised image.
        public IList<DiskFile> Files { get { return files; } }

        //The name of the file the directory chains through this sector, null when no file
        //claims it.
        public string FileOf(int track, int slot)
        {
            EnsureScanned();
            string name;
            return fileOfSector.TryGetValue(track * SectorsPerTrack + slot, out name) ? name : null;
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

        private void EnsureScanned()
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
        //the chain each record points into, and the allocation bitmap. A medium without a
        //recognisable directory simply ends up with no files claimed, which is how the ring
        //view tells a formatted-but-fileless disk from one holding files.
        private void ParseFileSystem()
        {
            files.Clear();
            fileOfSector.Clear();
            Array.Clear(allocatedSector, 0, allocatedSector.Length);

            ParseDirectoryRecords();
            foreach (var file in files)
                WalkFileChain(file);
            ParseBitmap();
        }

        private void ParseDirectoryRecords()
        {
            for (int sector = DirectoryFirstSector; sector <= DirectoryLastSector; sector++)
            {
                var data = ReadSectorData(0, SlotForSector(sector));
                for (int record = 0; record < DirectoryRecordsPerSector; record++)
                {
                    int at = record * DirectoryRecordLength;
                    byte type = data[at];
                    if (type == 0x00)
                        return;                     // end of directory
                    if (type == 0x01)
                        continue;                    // a slot the disk filled has skipped
                    if (type != 0x54 && type != 0x42 && type != 0x44)
                        continue;                    // not a record this reader knows

                    string name = ReadDosName(data, at + 2);
                    if (name == null)
                        continue;
                    int startTrack = data[at + 10];
                    if (startTrack >= TrackCount)
                        continue;
                    files.Add(new DiskFile
                    {
                        Name = name,
                        StartTrack = startTrack,
                        StartSector = data[at + 11],
                    });
                }
            }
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
                fileOfSector[key] = file.Name;
                file.SectorCount++;

                var data = ReadSectorData(track, slot);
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
        private static string ReadDosName(byte[] data, int offset)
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
        private int SlotForSector(int sector)
        {
            if (media is FluxDisk flux)
                return flux.SlotOfSector(sector);
            if (media is Disk disk)
                return disk.SlotOfSector(sector);
            var order = Disk.KnownSectorOrder(SectorsPerTrack);
            return order[sector % order.Length];
        }

        private byte[] ReadSectorData(int track, int slot)
        {
            var data = new byte[128];
            int at = track * TrackLength + slot * SectorSlotLength + DataAt;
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
            //before the hundred-odd data bytes are read.
            bool headerFound = ByteAt(at + HeaderAt) == 0xFE
                & ByteAt(at + HeaderAt + 1) == 0xE7
                & ByteAt(at + HeaderAt + 2) == 0x18
                & ByteAt(at + HeaderAt + 3) == 0xC3;

            bool headerOk = false;
            if (headerFound)
            {
                int idamTrack = ByteAt(at + HeaderAt + 4);
                int idamSector = ByteAt(at + HeaderAt + 5);
                int idamChecksum = ByteAt(at + HeaderAt + 6);
                headerOk = idamTrack == track && idamChecksum == ((track + idamSector) & 0xFF);
            }

            int sum = 0;
            for (int i = 0; i < 128; i++)
            {
                int b = ByteAt(at + DataAt + i);
                sum += b;
                if (b != 0)
                    reading.HasData = true;
            }
            sum &= 0xFFFF;
            int storedChecksum = ByteAt(at + ChecksumAt) | (ByteAt(at + ChecksumAt + 1) << 8);
            bool dataOk = sum == storedChecksum;

            if (!headerFound)
                reading.State = reading.HasData ? SectorFillState.Damaged : SectorFillState.Blank;
            else if (!headerOk || !dataOk)
                reading.State = SectorFillState.Damaged;
            else if (reading.HasData)
                reading.State = SectorFillState.Written;
            else
                reading.State = SectorFillState.Formatted;
            return reading;
        }
    }
}