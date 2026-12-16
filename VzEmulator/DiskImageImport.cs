using System;
using System.Collections.Generic;
using System.Linq;

namespace VzEmulator
{
    //What a disk image import checks and fixes before the image is mounted. Two shapes of
    //file reach the import that are not the stock 99,200-byte slot image, and each is
    //recognised and dealt with here:
    //
    //  - An image copied through a text-mode transfer, where every LF (0x0A) byte gained a
    //    CR (0x0D) immediately before it. Sector headers containing a 0x0A byte - sector
    //    10 on every track, every header on track 10, checksums of either - are shifted off
    //    their record boundaries and the image no longer parses. The inserted CRs can be
    //    found and removed again, and the repaired record stream repacked into a slot image.
    //
    //  - An image that is sector data alone: 16 sectors of 128 bytes on each of 40 tracks,
    //    81,920 bytes, no headers at all. The interleave and the track order have to be
    //    assumed - the standard one - and the import GUI checks that assumption against the
    //    disk itself: a directory that parses from T0 S0 and sits contiguously, a tracker on
    //    T0 S15 that looks like an allocation bitmap, and data at the start sector of every
    //    file the directory names.
    public static class DiskImageImport
    {
        public const int FlatImageSize = 40 * 16 * 128;    // 81,920: sector data alone
        public const int SlotImageSize = 99200;            // the stock slot image
        public const int RecordSize = 154;                 // GAP1(7) + IDAM(7) + GAP2(10) + data(128) + checksum(2)
        public const int TrackLength = 2480;               // 16 records plus the formatter's 16 trailing bytes
        public const int Tracks = 40;
        public const int SectorsPerTrack = 16;
        const int DataStartInRecord = 24;                  // 7 + 7 + 10

        static readonly byte[] Gap1AndMarker = new byte[] { 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x00, 0xFE, 0xE7, 0x18, 0xC3 };
        static readonly byte[] Gap2 = new byte[] { 0x80, 0x80, 0x80, 0x80, 0x80, 0x00, 0xC3, 0x18, 0xE7, 0xFE };

        //A file of exactly this size is sector data with no headers: 16 sectors of 128
        //bytes on each of 40 tracks. A slot image is a different size, and a slot image
        //trimmed to this size would not be a plausible medium, so the size alone decides.
        public static bool IsFlatSectorImage(byte[] image)
        {
            return image != null && image.Length == FlatImageSize;
        }

        //Removes every 0x0D byte that sits immediately before a 0x0A byte - what a
        //text-mode transfer inserted before each line feed - and reports how many were
        //removed. The result is null when no such pair exists. Original CR-LF pairs in
        //file data survive: only the first of 0x0D 0x0D 0x0A is consumed.
        public static byte[] RemoveCrlfInsertions(byte[] image, out int removed)
        {
            removed = 0;
            if (image == null)
                return null;
            var result = new byte[image.Length];
            int length = 0;
            for (int i = 0; i < image.Length; i++)
            {
                if (image[i] == 0x0D && i + 1 < image.Length && image[i + 1] == 0x0A)
                {
                    removed++;
                    continue;
                }
                result[length++] = image[i];
            }
            if (removed == 0)
                return null;
            return result.Take(length).ToArray();
        }

        //The number of CR bytes this image carries that a text-mode transfer inserted, or
        //null when the image does not look that damaged. The test is that removing the
        //inserted CRs leaves a stream of intact sector records: framing, IDAM checksum,
        //GAP2 and data checksum all valid, at least a track's worth of them, and each in
        //the track and sector range a disk holds. A stock image, flat or slot, does not
        //pass that test, so this only fires on the damage it describes.
        public static int? DetectCrlfInsertions(byte[] image)
        {
            int removed;
            var repaired = RemoveCrlfInsertions(image, out removed);
            if (repaired == null)
                return null;
            if (!IsIntactRecordStream(repaired))
                return null;
            return removed;
        }

        //The repaired image as a stock slot image, or null when the de-inserted stream is
        //not records a disk could hold. Records are laid out in the order they appear -
        //a physical capture - into the track and slot their headers name, the sixteen
        //trailing bytes of each track left zero as the formatter leaves them.
        public static byte[] RepairCrlfImage(byte[] image)
        {
            if (DetectCrlfInsertions(image) == null)
                return null;

            int removed;
            var stream = RemoveCrlfInsertions(image, out removed);
            int recordCount = stream.Length / RecordSize;
            if (recordCount % SectorsPerTrack != 0 || recordCount > Tracks * SectorsPerTrack)
                return null;

            var slotImage = new byte[Tracks * TrackLength];
            var slotsUsed = new int[Tracks];
            for (int r = 0; r < recordCount; r++)
            {
                var record = new byte[RecordSize];
                Array.Copy(stream, r * RecordSize, record, 0, RecordSize);
                //The track number is the fifth byte of the IDAM, right after the GAP and
                //the FE E7 18 C3 marker - the same position IsIntactRecordStream reads it from.
                int track = record[Gap1AndMarker.Length];
                if (track >= Tracks || slotsUsed[track] >= SectorsPerTrack)
                    return null;
                int slot = slotsUsed[track]++;
                Array.Copy(record, 0, slotImage, track * TrackLength + slot * RecordSize, RecordSize);
            }
            return slotImage;
        }

        //True when the whole buffer is complete sector records in the app-writer form:
        //GAP1, IDAM with a valid checksum, GAP2, 128 data bytes, and the data checksum
        //that follows them.
        public static bool IsIntactRecordStream(byte[] data)
        {
            if (data == null || data.Length == 0 || data.Length % RecordSize != 0)
                return false;
            int recordCount = data.Length / RecordSize;
            if (recordCount < SectorsPerTrack)
                return false;

            for (int r = 0; r < recordCount; r++)
            {
                int at = r * RecordSize;
                for (int i = 0; i < Gap1AndMarker.Length; i++)
                    if (data[at + i] != Gap1AndMarker[i])
                        return false;
                byte trackNo = data[at + Gap1AndMarker.Length];
                byte sectorNo = data[at + Gap1AndMarker.Length + 1];
                byte checksum = data[at + Gap1AndMarker.Length + 2];
                if ((trackNo + sectorNo) != checksum)
                    return false;
                if (trackNo >= Tracks || sectorNo >= SectorsPerTrack)
                    return false;
                for (int i = 0; i < Gap2.Length; i++)
                    if (data[at + Gap1AndMarker.Length + 3 + i] != Gap2[i])
                        return false;
                int dataStart = at + DataStartInRecord;
                ushort expected = 0;
                for (int i = 0; i < 128; i++)
                    expected = (ushort)((expected + data[dataStart + i]) % 0xFFFF);
                ushort actual = (ushort)(data[dataStart + 128] | (data[dataStart + 129] << 8));
                if (expected != actual)
                    return false;
            }
            return true;
        }

        //Turns a flat image of sector data alone into a stock slot image, placing the
        //sector data of physical slot k as the record slot k names in slotOrder.
        public static byte[] FlatToSlotImage(byte[] flatImage, Byte[] slotOrder)
        {
            var slotImage = new byte[Tracks * TrackLength];
            for (int track = 0; track < Tracks; track++)
            {
                for (int slot = 0; slot < SectorsPerTrack; slot++)
                {
                    int source = (track * SectorsPerTrack + slot) * 128;
                    int destination = track * TrackLength + slot * RecordSize;
                    byte sectorNo = slotOrder[slot];
                    Gap1AndMarker.CopyTo(slotImage, destination);
                    slotImage[destination + Gap1AndMarker.Length] = (byte)track;
                    slotImage[destination + Gap1AndMarker.Length + 1] = sectorNo;
                    slotImage[destination + Gap1AndMarker.Length + 2] = (byte)(track + sectorNo);
                    Gap2.CopyTo(slotImage, destination + Gap1AndMarker.Length + 3);
                    Array.Copy(flatImage, source, slotImage, destination + DataStartInRecord, 128);
                    ushort checksum = 0;
                    for (int i = 0; i < 128; i++)
                        checksum = (ushort)((checksum + flatImage[source + i]) % 0xFFFF);
                    slotImage[destination + DataStartInRecord + 128] = (byte)(checksum & 0xFF);
                    slotImage[destination + DataStartInRecord + 129] = (byte)(checksum >> 8);
                }
            }
            return slotImage;
        }

        //True when order names each of the sixteen sectors of a track exactly once.
        public static bool IsSectorOrderPermutation(Byte[] order)
        {
            if (order == null || order.Length != SectorsPerTrack)
                return false;
            var seen = new bool[SectorsPerTrack];
            foreach (var sector in order)
            {
                if (sector >= SectorsPerTrack || seen[sector])
                    return false;
                seen[sector] = true;
            }
            return true;
        }

        //Rearranges a flat image so slot k of every track holds the sector targetOrder
        //names, given the image holds sourceOrder today: slot j carries sector
        //sourceOrder[j]. A consecutive source order means the sectors sit in logical
        //order. Returns null when the image is missing or either order is not a
        //permutation of the sector numbers.
        public static byte[] Reinterleave(byte[] flatImage, Byte[] sourceOrder, Byte[] targetOrder)
        {
            if (flatImage == null || !IsSectorOrderPermutation(sourceOrder) || !IsSectorOrderPermutation(targetOrder))
                return null;
            var result = new byte[flatImage.Length];
            for (int track = 0; track < Tracks; track++)
            {
                for (int slot = 0; slot < SectorsPerTrack; slot++)
                {
                    int source = Array.IndexOf(sourceOrder, targetOrder[slot]);
                    Array.Copy(flatImage, (track * SectorsPerTrack + source) * 128,
                        result, (track * SectorsPerTrack + slot) * 128, 128);
                }
            }
            return result;
        }

        //Re-interleaves a stock slot image so slot k of every track holds the sector
        //targetOrder names. The records are found at the fixed RecordSize spacing this
        //app writes and validated - GAP and marker, IDAM checksum, the track number,
        //and a track's sixteen sector numbers being the full set - then moved whole:
        //a record's header already names the sector it carries, so relocating it needs
        //no byte rewritten. Records that are not complete, valid, sixteen-per-track
        //images are refused rather than mapped.
        public static byte[] ReinterleaveSlotImage(byte[] slotImage, Byte[] targetOrder)
        {
            if (slotImage == null || slotImage.Length != Tracks * TrackLength || !IsSectorOrderPermutation(targetOrder))
                return null;

            var result = new byte[slotImage.Length];
            for (int track = 0; track < Tracks; track++)
            {
                var sectorAt = new int[SectorsPerTrack];   // sector number held by each slot
                for (int slot = 0; slot < SectorsPerTrack; slot++)
                {
                    int at = track * TrackLength + slot * RecordSize;
                    for (int i = 0; i < Gap1AndMarker.Length; i++)
                        if (slotImage[at + i] != Gap1AndMarker[i])
                            return null;
                    int trackNo = slotImage[at + Gap1AndMarker.Length];
                    int sectorNo = slotImage[at + Gap1AndMarker.Length + 1];
                    if (trackNo != track || sectorNo >= SectorsPerTrack
                        || (byte)(trackNo + sectorNo) != slotImage[at + Gap1AndMarker.Length + 2])
                        return null;
                    sectorAt[slot] = sectorNo;
                }
                var seen = new bool[SectorsPerTrack];
                foreach (var sector in sectorAt)
                {
                    if (seen[sector])
                        return null;   // a track holding a sector twice cannot be mapped
                    seen[sector] = true;
                }
                for (int slot = 0; slot < SectorsPerTrack; slot++)
                {
                    int source = Array.IndexOf(sectorAt, targetOrder[slot]);
                    Array.Copy(slotImage, track * TrackLength + source * RecordSize,
                        result, track * TrackLength + slot * RecordSize, RecordSize);
                }
                //The formatter's trailing bytes sit after the last record and stay put.
                int recordsEnd = track * TrackLength + SectorsPerTrack * RecordSize;
                Array.Copy(slotImage, recordsEnd, result, recordsEnd, TrackLength - SectorsPerTrack * RecordSize);
            }
            return result;
        }

        //What the import GUI reports about a flat image under one assumed sector order:
        //whether the directory on track 0 parses, whether the tracker sector holds
        //anything, and whether every file the directory names starts on a sector that has
        //data in it.
        public class FlatImageCheck
        {
            public class FileCheck
            {
                public char RecordType;
                public string Name;
                public int StartTrack;
                public int StartSector;
                public int LoadAddress;
                public int EndAddress;
                public bool StartSectorHasData;
                public int StartSectorNonZeroBytes;
                public string Problem;    // why the check could not be made or failed
            }

            public List<FileCheck> Files = new List<FileCheck>();
            public List<int> DirectorySectors = new List<int>();       // logical sectors holding records
            public int[] DirectoryEntriesPerSector = new int[15];      // records in each of sectors 0-14
            public bool TrackerPresent;
            public int TrackerNonZeroBytes;
            public byte[] TrackerBytes = new byte[128];

            public bool DirectorySensible => Files.Count > 0;
            public bool HasFileProblems => Files.Any(f => !f.StartSectorHasData);

            //Records packed from sector 0: every sector before the last one holding an
            //entry holds all eight, and the last one may be partial. A wrong order
            //scatters the directory across blank sectors.
            public bool DirectoryContiguous
            {
                get
                {
                    int last = -1;
                    for (int sector = 0; sector < DirectoryEntriesPerSector.Length; sector++)
                        if (DirectoryEntriesPerSector[sector] > 0)
                            last = sector;
                    for (int sector = 0; sector < last; sector++)
                        if (DirectoryEntriesPerSector[sector] != 8)
                            return false;
                    return true;
                }
            }

            //A real tracker is the allocation bitmap: at least half its bytes are 0x00 or
            //0xFF. Directory text read as a tracker - what a wrong order does - fails this.
            public bool TrackerPlausible =>
                TrackerBytes.Count(b => b == 0x00 || b == 0xFF) * 2 >= TrackerBytes.Length;

            public bool OrderLooksRight =>
                DirectorySensible && DirectoryContiguous && !HasFileProblems && TrackerPresent && TrackerPlausible;

            public string Summary
            {
                get
                {
                    if (!DirectorySensible)
                        return "No file directory found on track 0 - the sector order is probably wrong.";
                    if (!DirectoryContiguous)
                        return "Directory entries are split by blank sectors - the sector order is probably wrong.";
                    if (HasFileProblems)
                        return "The directory parses, but some files do not start on a sector holding data.";
                    if (!TrackerPresent)
                        return "The disk looks sound, but there is no tracker on track 0 sector 15.";
                    if (!TrackerPlausible)
                        return "Track 0 sector 15 does not look like an allocation bitmap - the sector order is probably wrong.";
                    return "The sector order looks right for this disk.";
                }
            }
        }

        //Runs the per-disk tests the import assumes a disk image should pass, under the
        //sector order given: slot k of every track holds the sector slotOrder[k] names.
        public static FlatImageCheck ValidateFlatImage(byte[] flatImage, Byte[] slotOrder)
        {
            var check = new FlatImageCheck();

            int SlotOf(int sectorNo)
            {
                for (int slot = 0; slot < slotOrder.Length; slot++)
                    if (slotOrder[slot] == (byte)sectorNo)
                        return slot;
                return -1;
            }
            byte[] SectorData(int track, int sector)
            {
                int slot = SlotOf(sector);
                if (slot < 0 || track < 0 || track >= Tracks)
                    return null;
                int at = (track * SectorsPerTrack + slot) * 128;
                var data = new byte[128];
                Array.Copy(flatImage, at, data, 0, 128);
                return data;
            }

            //The directory: eight 16-byte entries in each of track 0's sectors 0-14.
            for (int sector = 0; sector < 15; sector++)
            {
                var data = SectorData(0, sector);
                if (data == null)
                    continue;
                int sectorRecords = 0;
                for (int entry = 0; entry < 8; entry++)
                {
                    var record = new byte[16];
                    Array.Copy(data, entry * 16, record, 0, 16);
                    //A record only counts as a directory entry when it carries a file
                    //type the DOS recognises - 'T', 'B' or 'D' - over a colon.
                    if (record[1] != 0x3A || (record[0] != (byte)'T' && record[0] != (byte)'B' && record[0] != (byte)'D'))
                        continue;
                    var file = new FlatImageCheck.FileCheck
                    {
                        RecordType = (char)record[0],
                        Name = new string(record.Skip(2).Take(8)
                            .Select(b => b >= 0x20 && b < 0x7F ? (char)b : ' ')
                            .ToArray()).TrimEnd(),
                        StartTrack = record[10],
                        StartSector = record[11],
                        LoadAddress = record[12] | (record[13] << 8),
                        EndAddress = record[14] | (record[15] << 8)
                    };
                    if (file.StartTrack >= Tracks || file.StartSector >= SectorsPerTrack)
                    {
                        file.Problem = "start position is off the disk";
                    }
                    else
                    {
                        var startData = SectorData(file.StartTrack, file.StartSector);
                        file.StartSectorNonZeroBytes = startData == null ? 0 : startData.Count(b => b != 0);
                        file.StartSectorHasData = file.StartSectorNonZeroBytes > 0;
                        if (!file.StartSectorHasData)
                            file.Problem = "the start sector is empty";
                    }
                    check.Files.Add(file);
                    sectorRecords++;
                }
                check.DirectoryEntriesPerSector[sector] = sectorRecords;
                if (sectorRecords > 0)
                    check.DirectorySectors.Add(sector);
            }

            //The tracker: track 0 sector 15 holds the allocation bitmap the DOS reads back
            //on every save. An empty sector means the image did not bring one with it.
            var tracker = SectorData(0, SectorsPerTrack - 1);
            check.TrackerNonZeroBytes = tracker == null ? 0 : tracker.Count(b => b != 0);
            check.TrackerPresent = check.TrackerNonZeroBytes > 0;
            if (tracker != null)
                Array.Copy(tracker, 0, check.TrackerBytes, 0, 128);

            return check;
        }
    }
}