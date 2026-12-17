using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VzEmulator
{
    /// <summary>
    /// F10: synthesises a complete CP-M-DOS disk image (99,200 bytes) from a folder of
    /// .vz (BASIC/machine-code programs) and .txt (data) files, so the ROM's own
    /// DIR/LOAD/OPEN/IN# handlers read it as a real formatted floppy.
    /// The on-disk layout is documented in Tech Info\Disk Image Formats.md, section 3
    /// ("The CP-M-DOS layout inside a .dsk"), verified against Disk1.dsk and the ROM
    /// disassembly. v1 boundary: machine SAVEs land in the mounted image and persist via
    /// the existing Save Disk Image path; folder re-extraction is deferred.
    /// </summary>
    public class FolderDiskMount
    {
        public byte[] Image;                                        // full .dsk image
        public List<string> Mounted = new List<string>();           // folder files mounted
        public List<string> Skipped = new List<string>();           // invalid/oversized/etc., with reason
        public Dictionary<string, string> NameMap = new Dictionary<string, string>(); // .vz file name -> CP-DOS name
    }

    public class FolderDiskBuilder
    {
        public const int ImageSize = 99200;            // 40 tracks x 16 sectors x 154-byte records
        public const int TrackLength = 2480;
        private const int SectorsPerTrack = 16;
        private const int Tracks = 40;
        private const int RecordSize = 154;            // GAP1(7) + IDAM(7) + GAP2(10) + data(128) + checksum(2)
        private const int DataStartInRecord = 24;      // 7 + 7 + 10
        private const int PayloadPerSector = 126;      // 128 data bytes minus the 2-byte chain pointer
        private const int DirectorySectors = 15;       // track 0 sectors 0-14
        private const int DirectoryRecordsPerSector = 8;
        private const int BitmapSector = 15;           // track 0 sector 15
        private const int BitmapLength = 80;           // 2-byte group per track, tracks 1..40
        // Record type mirrors what the ROM's own writers emit and what its loaders accept:
        // SAVE writes 'T' for BASIC (0x4469) and BSAVE writes 'B' for memory blocks (0x4874);
        // LOAD checks the record type against 'T' (0x4399/0x43CA, error 0x0C on mismatch)
        // while BLOAD and BRUN check it against 'B' (0x48CC/0x48F7). OPEN requires 'D' for
        // data files (0x4646: error 0x0C on mismatch), which is what IN# 8 then reads. So a
        // mounted BASIC file is 'T' (LOADable), a .vz machine-code file is 'B' (BRUN/BLOADable)
        // and a .txt data file is 'D' (OPEN/IN# readable).
        private const byte TypeBasic = 0x54;           // 'T' directory record type
        private const byte TypeBinary = 0x42;          // 'B' directory record type
        private const byte TypeData = 0x44;            // 'D' directory record type
        private const byte DirSeparator = 0x3A;        // ':'

        // Physical order of logical sectors around the disk. Mirrors Disk.standardSectorOrder,
        // which is a private instance field; verified against Disk1.dsk track 1.
        private static readonly byte[] SectorOrder = { 0, 11, 6, 1, 12, 7, 2, 13, 8, 3, 14, 9, 4, 15, 10, 5 };

        // The app's own writer framing (Disk.WriteSectors, Disk.cs:100): 6 gap bytes, IDAM,
        // 5 gap bytes + end marker, 128 data bytes, then a 2-byte LE data checksum. This is
        // the tech-manual record shape, and it is required here: Disk.LoadDiskImage reads
        // through FindSoftSectors() strictly, and without checksum fields every sector would
        // fail the data-checksum test and the mount would throw. The Disk1.dsk ROM-writer form
        // (no checksum field, 12-byte GAP2 tail) is *not* readable that way, but the ROM's own
        // scanner tolerates gap variations either way (blank2.dsk evidence).
        private static readonly byte[] Gap1 = { 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x00 };
        private static readonly byte[] Gap2 = { 0x80, 0x80, 0x80, 0x80, 0x80, 0x00, 0xC3, 0x18, 0xE7, 0xFE };

        internal class VzEntry
        {
            public string FileName;         // host file name, with .vz
            public string DosName;          // 8-character CP-DOS directory name
            public byte[] Payload;          // program bytes (after the 24-byte header), or raw bytes for .txt
            public bool IsText;             // true for *.txt data files ('D' records), false for *.vz
            public byte FileType;           // VzConstants.FileTypeBasic (0xF0) or FileTypeMC (0xF1); unused when IsText
            public ushort StartAddr;
            public ushort EndAddr;
        }

        /// <summary>
        /// Builds the image from every valid *.vz and *.txt file in the folder. Invalid,
        /// oversize and over-capacity files are reported in Skipped with a reason; this only
        /// throws on folder-level problems (missing directory).
        /// </summary>
        public static FolderDiskMount Build(string folderPath)
        {
            var mount = new FolderDiskMount();
            var vzFiles = Directory.GetFiles(folderPath, "*.vz");
            var txtFiles = Directory.GetFiles(folderPath, "*.txt");
            var files = vzFiles.Concat(txtFiles).ToArray();

            // Pass 1: validate and name. *.vz and *.txt share one 8-character namespace.
            var entries = new List<VzEntry>();
            var usedNames = new List<string>();
            foreach (var path in files)
            {
                var entry = Path.GetExtension(path).Equals(".vz", StringComparison.OrdinalIgnoreCase)
                    ? ReadVzFile(path, mount.Skipped)
                    : ReadTxtFile(path, mount.Skipped);
                if (entry == null) continue;                 // reason already recorded
                if (!TryMakeDosName(Path.GetFileNameWithoutExtension(entry.FileName), usedNames, out string dosName))
                {
                    mount.Skipped.Add($"{entry.FileName}: name cannot be represented in 8 characters");
                    continue;
                }
                entry.DosName = dosName;
                entries.Add(entry);
                usedNames.Add(dosName);
                mount.NameMap[entry.FileName] = dosName;
            }

            // Pass 2: directory capacity (ROM disk-full semantics): mount what fits.
            int fit = Math.Min(entries.Count, DirectorySectors * DirectoryRecordsPerSector);
            for (int i = fit; i < entries.Count; i++)
                mount.Skipped.Add($"{entries[i].FileName}: disk full (directory holds {DirectorySectors * DirectoryRecordsPerSector} files)");
            entries = entries.GetRange(0, fit);

            var image = new byte[ImageSize];
            FrameAllTracks(image);

            // Pass 3: allocate and write. Data sectors come out of track 1 in logical
            // order, which is what the ROM's own first-fit allocator would hand out.
            // Track 0 is never scanned by the allocator, so it stays reserved.
            var bitmap = new byte[BitmapLength];
            int nextTrack = 1, nextSector = 0;
            int dirSlot = 0;

            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                int sectorsNeeded = (entry.Payload.Length + PayloadPerSector - 1) / PayloadPerSector;
                if (nextTrack >= Tracks || (Tracks - 1 - nextTrack) * SectorsPerTrack + (SectorsPerTrack - nextSector) < sectorsNeeded)
                {
                    mount.Skipped.Add($"{entry.FileName}: disk full ({sectorsNeeded} sectors of data needed)");
                    continue;
                }
                if (dirSlot >= DirectorySectors * DirectoryRecordsPerSector) break;   // defensive; pass 2 already capped
                int nextPos = WriteFileData(image, entry, nextTrack, nextSector, sectorsNeeded, bitmap);
                WriteDirectoryRecord(image, dirSlot, entry, nextTrack, nextSector);
                dirSlot++;
                mount.Mounted.Add(entry.FileName);
                nextTrack = nextPos >> 8;                   // WriteFileData packs (track << 8) | sector
                nextSector = nextPos & 0xFF;
            }

            WriteBitmap(image, bitmap);
            WriteDataChecksums(image);
            mount.Image = image;
            return mount;
        }

        public static byte[] BuildImage(string folderPath)
        {
            return Build(folderPath).Image;
        }

        /// <summary>
        /// Reads and validates a .vz file. Returns null (recording a reason) if the file
        /// cannot be mounted. Checks mirror FileHandler.LoadFile: header magic, file type.
        /// Payload is sliced to the program bytes only (header stripped). Internal rather
        /// than private because DiskDirectoryEditor validates the files it adds the same
        /// way, and the two must not disagree about what a mountable .vz is.
        /// </summary>
        internal static VzEntry ReadVzFile(string path, List<string> skipped)
        {
            string name = Path.GetFileName(path);
            byte[] raw;
            try { raw = File.ReadAllBytes(path); }
            catch (Exception ex) { skipped.Add($"{name}: {ex.Message}"); return null; }

            if (raw.Length < VzFile.ProgramContentStart)
            { skipped.Add($"{name}: too short for a .vz header"); return null; }

            int header = raw[0] | (raw[1] << 8) | (raw[2] << 16) | (raw[3] << 24);
            if ((header & 0xFFFF) != 0x2020 && header != 0xA0D2020 && header != 0x30465A56 && header != 0x4F465A56)
            { skipped.Add($"{name}: invalid header 0x{header:X8}"); return null; }

            byte fileType = raw[21];
            if (fileType != VzConstants.FileTypeBasic && fileType != VzConstants.FileTypeMC)
            { skipped.Add($"{name}: unknown file type 0x{fileType:X2}"); return null; }

            int payloadLength = raw.Length - VzFile.ProgramContentStart;
            if (payloadLength <= 0)
            { skipped.Add($"{name}: empty program content"); return null; }

            ushort startAddr = (ushort)(raw[22] | (raw[23] << 8));
            var payload = new byte[payloadLength];
            Array.Copy(raw, VzFile.ProgramContentStart, payload, 0, payloadLength);
            return new VzEntry
            {
                FileName = name,
                Payload = payload,
                FileType = fileType,
                StartAddr = startAddr,
                // End address exactly as FileHandler.LoadFile computes it for the pointers.
                EndAddr = (ushort)unchecked((ushort)(startAddr + payloadLength))
            };
        }

        /// <summary>
        /// Frames all 640 sector records: GAP1/IDAM/GAP2 with zeroed data areas, in
        /// standardSectorOrder. The directory, bitmap and file data are written over it.
        /// </summary>
        private static void FrameAllTracks(byte[] image)
        {
            for (int track = 0; track < Tracks; track++)
            {
                for (int pos = 0; pos < SectorsPerTrack; pos++)
                {
                    int offset = track * TrackLength + pos * RecordSize;
                    for (int b = 0; b < Gap1.Length; b++) image[offset + b] = Gap1[b];
                    int idam = offset + Gap1.Length;
                    byte t = (byte)track;
                    byte s = SectorOrder[pos];
                    image[idam + 0] = 0xFE;
                    image[idam + 1] = 0xE7;
                    image[idam + 2] = 0x18;
                    image[idam + 3] = 0xC3;
                    image[idam + 4] = t;
                    image[idam + 5] = s;
                    image[idam + 6] = (byte)((t + s) & 0xFF);
                    int gap2 = idam + 7;
                    for (int b = 0; b < Gap2.Length; b++) image[gap2 + b] = Gap2[b];
                    // data area left as zeros (also serves as the 00-terminated directory end)
                }
            }
        }

        /// <summary>
        /// Reads a *.txt data file: the whole file becomes the payload ('D' record, read by
        /// the ROM's OPEN/IN# path). A CRLF text file reads back through IN# one character
        /// at a time and stops cleanly at each CR. Lowercase is folded to uppercase here:
        /// the VZ character set has no lowercase glyphs — font cells 0x60-0x7F are a copy of
        /// the 0x20-0x3F punctuation and digits — so a lowercase byte read through IN# would
        /// display as the wrong symbol ('e' 0x65 renders as '%', 'l' 0x6C as ','), exactly as
        /// it would on real hardware. Folding at mount time is the only way the text is
        /// displayable; non-ASCII bytes are left alone (they render as semigraphics, as on VZ).
        /// </summary>
        internal static VzEntry ReadTxtFile(string path, List<string> skipped)
        {
            string name = Path.GetFileName(path);
            byte[] raw;
            try { raw = File.ReadAllBytes(path); }
            catch (Exception ex) { skipped.Add($"{name}: {ex.Message}"); return null; }

            if (raw.Length == 0) { skipped.Add($"{name}: empty data file"); return null; }

            for (int i = 0; i < raw.Length; i++)
                if (raw[i] >= (byte)'a' && raw[i] <= (byte)'z') raw[i] -= 32;

            return new VzEntry
            {
                FileName = name,
                Payload = raw,
                IsText = true,
                StartAddr = 0,
                EndAddr = 0
            };
        }

        /// <summary>
        /// Writes one 16-byte directory record for entry <paramref name="index"/>.
        /// Unused directory slots stay 0x00, which the finder reads as end-of-directory.
        /// </summary>
        private static void WriteDirectoryRecord(byte[] image, int index, VzEntry entry, int startTrack, int startSector)
        {
            int sector = index / DirectoryRecordsPerSector;
            int slot = index % DirectoryRecordsPerSector;
            int offset = LogicalSectorOffset(0, sector) + DataStartInRecord + slot * 16;
            image[offset + 0] = entry.IsText ? TypeData
                : entry.FileType == VzConstants.FileTypeMC ? TypeBinary : TypeBasic;
            image[offset + 1] = DirSeparator;
            char[] name = entry.DosName.PadRight(8).ToCharArray();
            for (int k = 0; k < 8; k++) image[offset + 2 + k] = (byte)name[k];
            image[offset + 10] = (byte)startTrack;
            image[offset + 11] = (byte)startSector;
            image[offset + 12] = (byte)(entry.StartAddr & 0xFF);
            image[offset + 13] = (byte)(entry.StartAddr >> 8);
            image[offset + 14] = (byte)(entry.EndAddr & 0xFF);
            image[offset + 15] = (byte)(entry.EndAddr >> 8);
        }

        /// <summary>
        /// Marks one sector used in the bitmap. Each track owns a 2-byte group: byte 2g
        /// holds sectors 0-7 and byte 2g+1 holds sectors 8-15, where g = track - 1.
        /// </summary>
        private static void SetBitmapBit(byte[] bitmap, int track, int sector)
        {
            int group = (track - 1) * 2;
            if (sector < 8) bitmap[group] |= (byte)(1 << sector);
            else bitmap[group + 1] |= (byte)(1 << (sector - 8));
        }

        /// <summary>
        /// Writes the file's data sectors, chained 126 payload bytes per sector with the
        /// 2-byte pointer at [126]/[127] (00 00 = end). Marks each allocated sector in the
        /// bitmap so a later machine SAVE will not hand it out. Returns the (track, sector)
        /// position just past the file, packed as (track &lt;&lt; 8) | sector.
        /// </summary>
        private static int WriteFileData(byte[] image, VzEntry entry, int track, int sector, int sectorsNeeded, byte[] bitmap)
        {
            int pos = 0;
            for (int s = 0; s < sectorsNeeded; s++)
            {
                bool last = s == sectorsNeeded - 1;
                int chunkLength = Math.Min(PayloadPerSector, entry.Payload.Length - pos);
                int dataOffset = LogicalSectorOffset(track, sector) + DataStartInRecord;
                Array.Copy(entry.Payload, pos, image, dataOffset, chunkLength);
                if (last)
                {
                    image[dataOffset + 126] = 0x00;
                    image[dataOffset + 127] = 0x00;
                }
                else
                {
                    int nextTrack = sector == SectorsPerTrack - 1 ? track + 1 : track;
                    int nextSector = sector == SectorsPerTrack - 1 ? 0 : sector + 1;
                    image[dataOffset + 126] = (byte)nextTrack;
                    image[dataOffset + 127] = (byte)nextSector;
                }
                SetBitmapBit(bitmap, track, sector);
                pos += chunkLength;
                sector++;
                if (sector == SectorsPerTrack) { sector = 0; track++; }
            }
            return (track << 8) | sector;
        }

        /// <summary>
        /// Byte offset of a logical sector's start of record, honouring the interleave.
        /// </summary>
        private static int LogicalSectorOffset(int track, int sector)
        {
            for (int pos = 0; pos < SectorsPerTrack; pos++)
                if (SectorOrder[pos] == sector)
                    return track * TrackLength + pos * RecordSize;
            throw new ArgumentException($"sector {sector} out of range");
        }

        /// <summary>
        /// Writes the 2-byte little-endian data checksum at the end of every sector record,
        /// in one pass after all writes: the checksum covers the whole 128-byte data area
        /// (payload, chain pointers, directory records, bitmap). Must match the strict test
        /// in Disk.FindSoftSectors (Disk.cs:247) or Disk.LoadDiskImage rejects the image.
        /// </summary>
        private static void WriteDataChecksums(byte[] image)
        {
            for (int track = 0; track < Tracks; track++)
            {
                for (int pos = 0; pos < SectorsPerTrack; pos++)
                {
                    int dataOffset = track * TrackLength + pos * RecordSize + DataStartInRecord;
                    int checksum = 0;
                    for (int b = 0; b < 128; b++) checksum += image[dataOffset + b];
                    image[dataOffset + 128] = (byte)(checksum & 0xFF);
                    image[dataOffset + 129] = (byte)(checksum >> 8);
                }
            }
        }

        /// <summary>
        /// Writes the allocation bitmap to track 0 sector 15. The ROM re-initialises its
        /// RAM bitmap from this sector on every SAVE, so it is authoritative for free space.
        /// </summary>
        private static void WriteBitmap(byte[] image, byte[] bitmap)
        {
            int offset = LogicalSectorOffset(0, BitmapSector) + DataStartInRecord;
            Array.Copy(bitmap, 0, image, offset, BitmapLength);
        }

        /// <summary>
        /// Maps a host file name to a unique 8-character CP-DOS name, uppercased; on
        /// collision, appends a numeric suffix (PROG, PROG1, PROG2, ...). The caller's list
        /// holds the names already taken - in the editor's case, the target directory's
        /// own records, which is what deduplication means to the ROM's loader.
        /// </summary>
        internal static bool TryMakeDosName(string baseName, List<string> used, out string dosName)
        {
            dosName = null;
            if (string.IsNullOrEmpty(baseName)) return false;
            string stem = baseName.ToUpperInvariant();
            string truncated = stem.Length > 8 ? stem.Substring(0, 8) : stem;
            if (!used.Contains(truncated)) { dosName = truncated; return true; }
            // Collision: trim the stem to make room for the numeric suffix, so
            // ABCDEFGHIJ/ABCDEFGHIK become ABCDEFG1/ABCDEFG2 rather than refusing.
            for (int k = 1; k <= 9999; k++)
            {
                string suffix = k.ToString();
                string trimmed = stem.Length + suffix.Length > 8 ? stem.Substring(0, 8 - suffix.Length) : stem;
                string candidate = trimmed + suffix;
                if (!used.Contains(candidate)) { dosName = candidate; return true; }
            }
            return false;
        }
    }
}