using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VzEmulator.Peripherals
{
    public class Disk : IMemoryAccessor
    {
        //Disk structure (per VZ300 Technical Manual)
        //40 Tracks of 16 Sectors.
        //Each sector has 25 bytes sector identification, 128 bytes of data, 2 bytes checksum (155 bytes total)
        //155x16 = 2480 bytes per track
        //2480x40 = 99200 bytes per disk

        //Sector format:
        //GAP1: 6 or 7 bytes of 0x80h, 1 byte of 0x00h (7 Bytes in tech manual, 6 bytes actually written by ROM)
        //IDAM: 0xFE,0xE7,0x18,0xC3,Track No, Sector No, checksum
        //GAP2: 5 bytes of 0x80h, 1 byte of 0x00h, 0xC3,0x18,0xE7,0xFE
        //Data: 128 Bytes
        //Checksum: 2 Bytes
        static readonly Byte[] standardSectorOrder = new Byte[] { 0, 11, 6, 1, 12, 7, 2, 13, 8, 3, 14, 9, 4, 15, 10, 5 };

        //The standard disk image on disk: 40 tracks of sixteen 154-byte sector
        //records with no trailing formatter gap - 99,184 bytes. A 99,200-byte
        //image whose last 16 bytes are the gap's zeros carries nothing extra:
        //it is the same image wearing filler, so it counts as standard too and
        //the gap is ignored - saves come back at the standard size.
        public const int StandardImageSize = 99184;

        //Whether these bytes are a standard disk image: the standard size, or
        //the stock size with an all-zero trailing formatter gap.
        public static bool IsStandardImage(byte[] image)
        {
            if (image == null)
                return false;
            if (image.Length == StandardImageSize)
                return true;
            if (image.Length != 99200)
                return false;
            for (var i = StandardImageSize; i < image.Length; i++)
                if (image[i] != 0)
                    return false;
            return true;
        }

        //The interleave an eighteen-sector track is written with, taken from the T_INT18
        //table in PaulDos's own formatter, so a synthesised eighteen-sector disk lays
        //its sectors out the way the real thing does.
        static readonly Byte[] eighteenSectorOrder = new Byte[] { 0x00, 0x0B, 0x04, 0x0F, 0x08, 0x01, 0x0C, 0x05, 0x10, 0x09, 0x02, 0x0D, 0x06, 0x11, 0x0A, 0x03, 0x0E, 0x07 };

        //The interleave a sector count is written with when the image has no sectors to
        //learn one from: the stock sixteen, the eighteen above, or consecutive numbering
        //for anything else.
        public static Byte[] KnownSectorOrder(int sectorsPerTrack)
        {
            if (sectorsPerTrack == standardSectorOrder.Length)
                return (Byte[])standardSectorOrder.Clone();
            if (sectorsPerTrack == eighteenSectorOrder.Length)
                return (Byte[])eighteenSectorOrder.Clone();
            var order = new Byte[sectorsPerTrack];
            for (int i = 0; i < order.Length; i++)
                order[i] = (byte)i;
            return order;
        }

        //The interleave this disk's sectors are laid out in: physical slot k of a track
        //holds the sector numbered here. A loaded image learns its order from the sectors
        //it actually holds; a fresh one takes the stock table for its sector count.
        //A decoder that recovers a sector by its number puts it back in the slot the
        //number names.
        private Byte[] sectorOrder;

        private Byte[] SectorInterleave
        {
            get
            {
                if (sectorOrder == null || sectorOrder.Length != SectorsPerTrack)
                    sectorOrder = KnownSectorOrder(SectorsPerTrack);
                return sectorOrder;
            }
        }

        //The slot a sector number sits in, or -1 when this disk does not hold that sector.
        public int SlotOfSector(int sectorNo)
        {
            var order = SectorInterleave;
            for (int slot = 0; slot < order.Length; slot++)
                if (order[slot] == (byte)sectorNo)
                    return slot;
            return -1;
        }

        //The other direction: the sector number a physical slot holds. Sectors repeat past the
        //end of the list, so the slot is taken modulo the number of sectors per track.
        public int SectorOfSlot(int slot)
        {
            var order = SectorInterleave;
            var wrapped = slot % order.Length;
            if (wrapped < 0) wrapped += order.Length;
            return order[wrapped];
        }

        //The name of the image file this disk was loaded from, when it came from one.
        public string ImageFileName
        {
            get { return fileName; }
        }
        Byte[] GAP1IDAM = new Byte[] { 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x00, 0xFE, 0xE7, 0x18, 0xC3 };
        Byte[] GAP2 = new Byte[] { 0x80, 0x80, 0x80, 0x80, 0x80, 0x00, 0xC3, 0x18, 0xE7, 0xFE };

        public int Size = 99200;
        public int TrackLength = 2480;   // 99200/40
        public int Tracks = 40;
        //Sectors per track is per-image: sixteen is the stock geometry, but a disk
        //formatted for eighteen sectors - or one reaching past forty tracks - carries
        //what it actually holds. LoadDiskImage and the sector-list constructor below
        //fill these in from the image itself.
        public int SectorsPerTrack = 16;
        private bool hasChanges;
        private string fileName;
        private byte[] contents;

        //The length the file behind this disk is written at. A standard image
        //keeps its standard size - the trailing formatter gap is not part of
        //the image and never grows back - and zero means the whole in-memory
        //image is written, as it always has been for anything non-standard.
        private int saveLength;

        //Per-sector persistence: when a disk mounted from a file has autosave armed, a
        //write burst that completes a sector is written straight back to that file, so
        //nothing depends on anyone remembering to save. One lock guards the contents and
        //the stream together - write bursts arrive on the CPU thread, saves and editor
        //writes on the UI thread.
        private readonly object fileLock = new object();
        private FileStream autosaveStream;

        //The image as it stood before the most recent write burst touched it. A burst's
        //bytes are already in contents by the time the drive reports the burst finished,
        //so this is where the journal's "old" side of a sector comes from: each sector a
        //burst completes is copied back into the baseline once it has been dealt with,
        //leaving the baseline holding the state the next burst will change. Refreshed
        //wholesale at every point the image is replaced or persisted.
        private byte[] baseline;

        //Whether the in-memory image differs from the file it was loaded from - or from
        //nothing at all, for an image that never came from one.
        public bool HasChanges
        {
            get { return hasChanges; }
        }
        //Whether per-sector persistence is armed for this disk.
        public bool AutosaveEnabled
        {
            get { return autosaveStream != null; }
        }
        //Force the disk to count as changed - an in-memory-only mount starts out dirty,
        //because none of its contents have ever been saved anywhere.
        public void MarkDirty()
        {
            hasChanges = true;
        }

        public byte this[int address] {
            get
            {
                return contents[address];
            } 
            set
            {
                contents[address] = value;
                hasChanges = true;
            }
        }

        private void reCalculateChecksum(int indexOfDataChange)
        {
            //Called when changes are made to the disk contents using the disk editor
            //Todo make more efficient by only finding the current sector
            var sectors=FindSoftSectors(ignoreCheckSumErrors:true, quiet:true);
            var sector = sectors.Where(s => s.startIndex <= indexOfDataChange && s.startIndex+s.length >= indexOfDataChange).FirstOrDefault();
            if (sector.length > 0)
            {
                //todo Combine with code in WriteSectors, reuse checksum calc
                UpdateSectorDataChecksum(sector);

            }
        }
        private void UpdateSectorDataChecksum(Sector sector) { 
            var checksumValue = CalculateChecksum(sector.data,0,sector.dataLength-1);
            contents[GetSectorChecksumLocation(sector)] = (byte)(checksumValue & 0xFF);
            contents[GetSectorChecksumLocation(sector)+1] = (byte)((checksumValue >> 8) & 0xFF);
        }
        private ushort CalculateChecksum(byte[] data, int startAddress, int endAddress)
        {
            //caclulate checksum by adding all bytes mod 2^16
            ushort checksum = 0;
            for (int i = startAddress; i <= endAddress; i++)
            {
                checksum += data[i];
            }
            return checksum;

        }
        private int GetSectorChecksumLocation(Sector sector)
        {
            //The checksum pair sits immediately after the sector's data bytes - the
            //placement WriteSectors writes with and FindSoftSectors verifies against, on
            //images both synthesised and real. Derived from the sector's own data start
            //rather than a fixed header size, so a sector found under a longer GAP1 lands
            //its checksum in the same place.
            return sector.dataStartIndex + sector.dataLength;
        }
        //The last byte of a sector's record: the high byte of its data checksum.
        //Sector.length stops short of it, so anything that writes or overlap-tests a
        //whole record - autosave, say - has to reach this far.
        private int SectorRecordEnd(Sector sector)
        {
            return GetSectorChecksumLocation(sector) + 2;
        }
        public int Length { get
            {
                return contents.Length;
            }
        }

        int IMemoryAccessor.Size => contents.Length;

        byte IIndexer.this[int address] { get => contents[address]; set  { contents[address] = value; reCalculateChecksum(address); } }

        public Disk() : this(new List<Sector>())
        {
        }

        public Disk(IEnumerable<Sector> sectors)
        {
            //A disk built from sectors takes its geometry from them, so an
            //eighteen-sector or longer disk is written at its own size rather than
            //the stock one.
            ApplyDetectedGeometry(sectors);
            contents = new Byte[Size];
            WriteSectors(sectors);
            baseline = (byte[])contents.Clone();

            //A disk that has never seen a file keeps the shape of the standard
            //image: one in the standard shape - the stock size with nothing but
            //the zero gap trailing it - saves at the standard size, so new disks
            //are born 99,184 bytes rather than 99,200. Anything else saves whole.
            saveLength = IsStandardImage(contents) ? StandardImageSize : 0;
        }

        //The geometry an image or a list of sectors tells: how many tracks it reaches,
        //how many sectors its fullest track holds, how long a track is, and which
        //sector sits in which slot. A list with no sectors in it - a blank disk, say -
        //leaves the stock geometry standing.
        private void ApplyDetectedGeometry(IEnumerable<Sector> sectors)
        {
            var list = sectors.ToList();
            if (list.Count == 0)
                return;

            var perTrack = new Dictionary<int, List<Sector>>();
            foreach (var sector in list)
            {
                List<Sector> track;
                if (!perTrack.TryGetValue(sector.trackNo, out track))
                    perTrack[sector.trackNo] = track = new List<Sector>();
                track.Add(sector);
            }

            //Sectors per track: however many the fullest track holds. A track that was
            //only half formatted does not shrink the count.
            var fullest = perTrack.Values.First();
            foreach (var track in perTrack.Values)
                if (track.Count > fullest.Count)
                    fullest = track;
            SectorsPerTrack = fullest.Count;

            //Tracks: never fewer than the stock forty - an image whose first few tracks
            //are the only ones formatted has not told us it is any shorter - but more
            //when it reaches past them.
            foreach (var trackNo in perTrack.Keys)
                Tracks = Math.Max(Tracks, trackNo + 1);

            //Track length: the first sector found on track 1 begins one whole track in.
            //An image without any track 1 sector to measure from falls back to the
            //slots its sectors occupy plus the formatter's trailing gap.
            var slotLength = GAP1IDAM.Length + 3 + GAP2.Length + 128 + 2;
            List<Sector> track1;
            if (perTrack.TryGetValue(1, out track1))
                TrackLength = track1.OrderBy(s => s.startIndex).First().startIndex;
            if (TrackLength <= 0 || TrackLength > int.MaxValue / 2)
                TrackLength = SectorsPerTrack * slotLength + 16;

            //A track the contents do not reach is not a track the disk holds, however
            //many sectors were formatted on the tracks it does reach.
            if (contents != null && Tracks * TrackLength > contents.Length)
                Tracks = contents.Length / TrackLength;

            if (contents == null)
                Size = Tracks * TrackLength;
            else if (Tracks * TrackLength <= contents.Length)
                Size = Tracks * TrackLength;

            //The interleave: read the physical order off the fullest track. A sector
            //found at slot k of that track is the sector slot k holds.
            var byOffset = new int?[SectorsPerTrack];
            bool complete = true;
            foreach (var sector in fullest)
            {
                int slot = (sector.startIndex % TrackLength) / slotLength;
                if (slot < 0 || slot >= SectorsPerTrack || byOffset[slot].HasValue)
                {
                    complete = false;
                    break;
                }
                byOffset[slot] = sector.sectorNo;
            }
            if (!complete)
            {
                //An odd layout: fall back to the order the sectors were found in.
                fullest.Sort((a, b) => a.startIndex.CompareTo(b.startIndex));
                var order = new Byte[SectorsPerTrack];
                for (int slot = 0; slot < SectorsPerTrack; slot++)
                    order[slot] = slot < fullest.Count ? (byte)fullest[slot].sectorNo : (byte)0;
                sectorOrder = order;
                return;
            }
            var sectorMap = new Byte[SectorsPerTrack];
            for (int slot = 0; slot < SectorsPerTrack; slot++)
                sectorMap[slot] = (byte)byOffset[slot].Value;
            sectorOrder = sectorMap;
        }

        public void WriteSectors(IEnumerable<Sector> sectors) {
            //Create disk image based on sectors

            int standardSectorLength = GAP1IDAM.Length + 3 + GAP2.Length + 128 + 2;
            for (int track = 0;track<Tracks;track++)
            {
                for (int sector = 0; sector<SectorsPerTrack;sector++)
                {
                    var mappedSectorNo = SectorInterleave[sector];
                    var sectorData = sectors.Where(s => s.trackNo == track && s.sectorNo == mappedSectorNo).FirstOrDefault();
                    int sectorStartIndex = track * TrackLength + sector * standardSectorLength;
                    GAP1IDAM.CopyTo(contents, sectorStartIndex);
                    contents[sectorStartIndex + GAP1IDAM.Length] = (byte)track;
                    contents[sectorStartIndex + GAP1IDAM.Length + 1] = (byte)mappedSectorNo;
                    contents[sectorStartIndex + GAP1IDAM.Length + 2] = (byte)(track + mappedSectorNo);
                    GAP2.CopyTo(contents, sectorStartIndex + GAP1IDAM.Length + 3);
                    if (sectorData.dataLength>0)
                    {
                        Array.Copy(sectorData.data, 0, contents, sectorStartIndex + GAP1IDAM.Length + 3 + GAP2.Length, sectorData.dataLength);
                        //calculate checksum based on sectorData.data
                        int checksum = 0;
                        for (int i = 0; i < sectorData.dataLength; i++)
                        {
                            checksum += sectorData.data[i];
                        }
                        contents[sectorStartIndex + GAP1IDAM.Length + 3 + GAP2.Length + sectorData.dataLength] = (byte)(checksum & 0xFF);
                        contents[sectorStartIndex + GAP1IDAM.Length + 3 + GAP2.Length + sectorData.dataLength + 1] = (byte)((checksum >> 8) & 0xFF);
                    }
                }
            }
        }

        public void LoadDiskImage(string fileName)
        {
            LoadDiskImage(File.ReadAllBytes(fileName), fileName);
        }
        //Reshape this disk to a geometry and drop its contents. The stock buffer is the
        //stock size, so copying a longer medium - more tracks, more sectors - into a disk
        //that has not been told its shape yet would truncate it. LoadDiskImage and the
        //sector-list constructor fill geometry in from what they are given; this is for a
        //caller that already knows what shape the medium is.
        public void Reshape(int tracks, int trackLength, int sectorsPerTrack)
        {
            Tracks = tracks;
            TrackLength = trackLength;
            SectorsPerTrack = sectorsPerTrack;
            Size = tracks * trackLength;
            contents = new Byte[Size];
            baseline = (byte[])contents.Clone();
            sectorOrder = null;
            saveLength = 0;   //a reshaped disk is no longer tied to any file's shape
        }

        public void LoadDiskImage(byte[] fileContents, string imageFileName = null)
        {
            lock (fileLock)
            {
                //A fresh mount is clean, and any autosave the previous mount had armed
                //must not go on writing this image over the old file.
                CloseAutosaveStream();
                hasChanges = false;

                //An image with no name of its own - a synthesised folder disk, or bytes handed
                //over without a file behind them - reports none, and any previous name is
                //dropped with it.
                fileName = imageFileName;

                //What the backing file keeps: a standard image is written at the
                //standard size, so the trailing gap never grows back on save; a
                //zero-gap 99,200-byte file normalises to it. Anything else is
                //written back whole, as before.
                saveLength = IsStandardImage(fileContents) ? StandardImageSize : 0;

                if (fileContents.Length>Size)
                {
                    //An image larger than the stock geometry - more sectors per track, more
                    //tracks, or both - is taken as it stands.
                    contents = fileContents;

                }
                else
                {
                    contents = new Byte[Size];
                    fileContents.CopyTo(contents, 0);
                }
                Size = contents.Length;

                //Check format, and let the image tell us its own geometry: how many tracks
                //it reaches, how many sectors its fullest track holds, and how long a
                //track is. A blank image has nothing to detect from and keeps the stock.
                var sectors = FindSoftSectors(quiet: true).ToList();
                ApplyDetectedGeometry(sectors);

                //The mounted image is the baseline the journal's "old" side reads from.
                baseline = (byte[])contents.Clone();
            }
        }

        //Arm per-sector persistence: from now on, every write burst that completes a
        //sector is written back to this file as it happens. The caller owns the file's
        //existence - this opens it for writing and, if it is shorter than the image,
        //extends it, but never replaces its contents wholesale.
        public void EnableAutosave(string fileName)
        {
            lock (fileLock)
            {
                CloseAutosaveStream();
                this.fileName = fileName;
                autosaveStream = OpenForWrite(fileName);
            }
        }
        public void DisableAutosave()
        {
            lock (fileLock)
            {
                CloseAutosaveStream();
            }
        }
        private FileStream OpenForWrite(string path)
        {
            var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
            if (saveLength > 0)
            {
                //The file keeps the image's standard size in both directions: a
                //short one is extended to it, and a stock-size one's trailing
                //zero gap is trimmed off it.
                var target = Math.Min(saveLength, contents.Length);
                if (stream.Length != target)
                    stream.SetLength(target);
            }
            else if (stream.Length < contents.Length)
                stream.SetLength(contents.Length);
            return stream;
        }
        private void CloseAutosaveStream()
        {
            if (autosaveStream != null)
            {
                autosaveStream.Dispose();
                autosaveStream = null;
            }
        }

        //Called by the drive when a write burst has just finished: every sector the
        //burst touched gets its checksum refreshed in memory - the drive writes through
        //the plain indexer, so nothing else would - and, when autosave is armed, the
        //changed sectors are written back to the image's file, and journalled when the
        //sector log is on. scanStart/scanEnd bound the region to search for sector
        //headers; rangeStart/rangeEnd bound the bytes the burst actually wrote.
        public void OnSectorWriteComplete(int scanStart, int scanEnd, int rangeStart, int rangeEnd, int driveNumber)
        {
            if (scanStart < 0) scanStart = 0;
            if (scanEnd > contents.Length - 1) scanEnd = contents.Length - 1;
            if (scanEnd < scanStart) return;

            lock (fileLock)
            {
                var sectors = FindSoftSectors(true, scanStart, scanEnd, quiet: true);
                foreach (var sector in sectors)
                {
                    //Only the sectors the burst's bytes actually land in. The record's
                    //end is its checksum's high byte, one past sector.length.
                    var recordEnd = Math.Min(SectorRecordEnd(sector), contents.Length);
                    if (recordEnd <= rangeStart || sector.startIndex >= rangeEnd)
                        continue;

                    //The burst's bytes are already in contents, so the pre-write image
                    //comes from the baseline, not from what the burst just wrote.
                    var oldData = new byte[sector.dataLength];
                    if (baseline != null)
                        Array.Copy(baseline, sector.dataStartIndex, oldData, 0, sector.dataLength);
                    else
                        Array.Copy(contents, sector.dataStartIndex, oldData, 0, sector.dataLength);

                    //Refresh the sector's data checksum in place, so what is written
                    //back - and what stays in memory - is self-consistent.
                    UpdateSectorDataChecksum(sector);
                    hasChanges = true;

                    var newData = new byte[sector.dataLength];
                    Array.Copy(contents, sector.dataStartIndex, newData, 0, sector.dataLength);

                    if (SectorChangeLog.Enabled)
                        SectorChangeLog.Write(driveNumber, sector, oldData, newData, fileName);

                    if (autosaveStream != null)
                    {
                        //The whole record - header, gap and both checksum bytes - goes
                        //back, at the offset the sector occupies in the file: the file
                        //and the contents array are the same image, byte for byte.
                        autosaveStream.Seek(sector.startIndex, SeekOrigin.Begin);
                        autosaveStream.Write(contents, sector.startIndex, recordEnd - sector.startIndex);
                        autosaveStream.Flush();
                    }

                    //This sector is now the state the next burst starts from.
                    if (baseline != null)
                        Array.Copy(contents, sector.startIndex, baseline, sector.startIndex, recordEnd - sector.startIndex);
                }
            }
        }

        public void SaveDiskImage(string fileName )
        {
            lock (fileLock)
            {
                //An explicit save keeps autosave armed, now against the file just saved.
                var autosaveWasOn = autosaveStream != null;
                CloseAutosaveStream();

                //The whole image is written to a temp file and swapped in atomically, so
                //a failure part-way through cannot leave the image file half-written.
                //A standard image is written at the standard size - the trailing
                //zero gap is not part of the image and never grows back.
                var writeLength = saveLength > 0 ? Math.Min(saveLength, contents.Length) : contents.Length;
                var tempPath = fileName + ".tmp";
                using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write))
                {
                    stream.Write(contents, 0, writeLength);
                }
                if (File.Exists(fileName))
                    File.Replace(tempPath, fileName, null);
                else
                    File.Move(tempPath, fileName);

                this.fileName = fileName;
                hasChanges = false;
                //Everything in contents is now in the file: the baseline for the
                //journal's "old" side is the image as just saved.
                baseline = (byte[])contents.Clone();

                if (autosaveWasOn)
                    autosaveStream = OpenForWrite(fileName);
            }
        }
        public void ReformatAndSaveDiskImage(string fileName)
        {
            //Rebuild the image from the sectors that have valid headers, save it - and
            //bring this disk's own contents along, so that per-sector persistence and
            //any later save do not quietly undo the reformat.
            var rebuilt = new Disk(FindSoftSectors(quiet: true));
            rebuilt.saveLength = saveLength;   //the reformat keeps the file's shape
            rebuilt.SaveDiskImage(fileName);

            lock (fileLock)
            {
                var autosaveWasOn = autosaveStream != null;
                CloseAutosaveStream();

                var newContents = new byte[contents.Length];
                var rebuiltContents = rebuilt.GetContents(0, rebuilt.Length);
                Array.Copy(rebuiltContents, 0, newContents, 0, Math.Min(rebuiltContents.Length, newContents.Length));
                SetContents(0, newContents);
                hasChanges = false;
                this.fileName = fileName;

                if (autosaveWasOn)
                    autosaveStream = OpenForWrite(fileName);
            }
        }

        public struct Sector
        {
            public int trackNo;
            public int sectorNo;
            public int startIndex;
            public int dataStartIndex;
            public int dataLength;
            public int length;
            internal byte[] data;
        }
        public IEnumerable<Sector> FindSoftSectors(bool ignoreCheckSumErrors=false,int start=0,int? end = null, bool quiet = false)
        {
            //search contents array for sector IDAMs
            //IDAM: 0xFE,0xE7,0x18,0xC3,Track No, Sector No, checksum
            //iterate over array and find sectors
            //if sector found, add to list
            
            List<Sector> sectors = new List<Sector>();

            var startPos = start;
            var endPos = contents.Length-1;
            if (end.HasValue) endPos = end.Value;
            //search for GAP1, IDAM and GAP2 in contents array
            for (int i=startPos;i<=endPos;i++)
            {
                //A sector is read as GAP1, IDAM, GAP2, 128 data bytes and a data checksum, so a
                //start this close to the end of the image would read past it.
                if (i + 159 > endPos)
                    break;
                bool gap1Found = false;
                int gap1Lenth=14;//default
                if (!(contents[i] == 0x80)) continue;

                //find 5-7 bytes of 0xFE
                for (int j=4;j<=6;j++)
                {
                    if (contents[i + j] == 0x80 && contents[i + j+1] == 0x00 && contents[i + j+2] == 0xFE && contents[i + j+3] == 0xE7 && contents[i + j + 4] == 0x18 && contents[i + j + 5] == 0xC3)
                    {
                        gap1Found = true;
                        gap1Lenth = 9 + j;
                        continue;
                    }
                }
                if (gap1Found)
                {
                    //GAP1 found
                    //IDAM found
                    //check checksum
                    byte trackNo = contents[i + gap1Lenth - 3];
                    byte sectorNo = contents[i + gap1Lenth - 2];
                    byte checksum = contents[i + gap1Lenth - 1];

                    //calculate checksum
                    var calculatedChecksum = trackNo + sectorNo;
                    if (calculatedChecksum == checksum)
                    {
                        //checksum matches

                        //check/find GAP2
                        bool gap2Found = false;
                        for (int gap2Offset = gap1Lenth; gap2Offset < gap1Lenth+6; gap2Offset++)
                        {
                            if (contents[i + gap2Offset] == 0x80 &&
                                contents[i + gap2Offset + 1] == 0x80 &&
                                contents[i + gap2Offset + 2] == 0x80 &&
                                contents[i + gap2Offset + 3] == 0x80 &&
                                contents[i + gap2Offset + 4] == 0x80 &&
                                contents[i + gap2Offset + 5] == 0x00 &&
                                contents[i + gap2Offset + 6] == 0xC3 &&
                                contents[i + gap2Offset + 7] == 0x18 &&
                                contents[i + gap2Offset + 8] == 0xE7 &&
                                contents[i + gap2Offset + 9] == 0xFE)
                            {
                                //GAP2 found
                                //check data
                                //check checksum
                                gap2Found = true;
                                short expectedDataChecksum = 0;
                                for (int j = 0; j < 128; j++)
                                {
                                    expectedDataChecksum = (short)((expectedDataChecksum + contents[i + gap2Offset+10 + j]) % 0xFFFF);
                                }
                                short actualDataChecksum = (short)(contents[i + gap2Offset + 10 + 128 + 1] << 8);
                                actualDataChecksum += contents[i + gap2Offset + 10 + 128];
                                if (ignoreCheckSumErrors || expectedDataChecksum == actualDataChecksum)
                                {
                                    //checksum matches
                                    //sector found
                                    //add to list
                                    var sector = new Sector
                                    {
                                        trackNo = trackNo,
                                        sectorNo = sectorNo,
                                        startIndex = i,
                                        dataStartIndex = i + gap2Offset + 10,
                                        dataLength = 128,
                                        length = 128 + gap2Offset + 9 + 2,
                                        data = new byte[128] 
                                    };
                                    Array.Copy(contents, sector.dataStartIndex, sector.data, 0, sector.dataLength);
                                    sectors.Add(sector);

                                    i += sector.length;
                                }
                                else if (!quiet)
                                {
                                    Console.WriteLine($"Data Checksum fail. Track:{trackNo} Sector:{sectorNo} Expected Checksum: {expectedDataChecksum:X4}, Actual Checksum: {actualDataChecksum:X4}");
                                }
                            }
                            if (gap2Found) break;
                        }
                        if (!gap2Found && !quiet)
                        {
                            Console.WriteLine($"GAP2 fail. Track:{trackNo} Sector:{sectorNo}");

                        }
                    } else if (!quiet)
                    {
                        Console.WriteLine($"IDAM Checksum fail. Track:{trackNo} Sector:{sectorNo} Checksum:{checksum} Calculated:{calculatedChecksum}");
                    }
                    
                }
            }
            return sectors;
        }

        public byte[] GetContents(int startAddress, int length)
        {
            if (startAddress < 0) startAddress = 0;
            var count = Math.Min(length, contents.Length - startAddress);
            var result = new byte[length];
            for (int i = 0; i < count; i++)
                result[i] = contents[startAddress + i];
            return result;
        }

        public void SetContents(int startAddress, byte[] contents, int startIndex = 0, int? length = null)
        {
            int count = length ?? contents.Length - startIndex;
            if (startAddress + count > this.contents.Length)
                count = this.contents.Length - startAddress;
            for (int i = 0; i < count; i++)
            {
                this.contents[startAddress + i] = contents[startIndex + i];
            }
            hasChanges = true;
            //A wholesale copy of the image - the reformat resync, a bulk paste - leaves
            //the journal's baseline matching whatever was just put in.
            baseline = (byte[])contents.Clone();
        }
    }
}
