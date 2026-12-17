using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace VzEmulator
{
    //The programs a CP-M-DOS disk holds, read back out as .vz files: a port of
    //disktools/vzdsk2vz.py. Track 0 sectors 0 to 14 carry the directory - eight
    //16-byte entries per sector, each naming a file by its type, its 126+2-byte
    //chain, and its load address - and every entry is walked back to a file whose
    //bytes are returned with a standard 24-byte VZ header in front of them.
    //Both .dsk shapes are read: the 99,200-byte slot image the emulator writes, and
    //the 81,920-byte flat image sector numbers index directly.
    public class VzExtractor
    {
        public class ExtractedFile
        {
            public string FileName;               // sanitised, de-duplicated, .vz appended
            public byte[] Contents;               // VZF0 header followed by the program bytes
            public byte VzType;                   // 0xF0 BASIC, 0xF1 binary
            public int StartAddress;
            public int EndAddress;
            public int Size;                      // payload bytes after the header
        }

        private const int Tracks = 40;
        private const int SectorsPerTrack = 16;
        private const int SectorSize = 128;
        private const int PayloadPerSector = 126;     // the last two bytes are the chain pointer
        private const int FlatImageSize = Tracks * SectorsPerTrack * SectorSize;   // 81,920
        private const int SlotImageSize = Tracks * 2480;                            // 99,200
        private const int RecordSize = 154;                                        // what one sector occupies in a slot image
        private const int DataStartInRecord = 24;                                   // gap, IDAM and gap before the data
        private const int DirectorySectors = 15;                                    // track 0 sectors 0 to 14
        private const int RecordsPerDirectorySector = 8;

        private static readonly Regex InvalidFileNameChars = new Regex(@"[<>:""\\/|?*\x00-\x1F]");

        public static List<ExtractedFile> Extract(byte[] image)
        {
            var sectors = ToFlatSectors(image);
            var files = new List<ExtractedFile>();
            var usedNames = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            for (int dirSector = 0; dirSector < DirectorySectors; dirSector++)
            {
                if (sectors[dirSector] == null)
                    continue;
                for (int record = 0; record < RecordsPerDirectorySector; record++)
                {
                    var entry = sectors[dirSector].Skip(record * 16).Take(16).ToArray();
                    if (entry.Length < 16 | entry[0] == 0x00 | entry[0] == 0xE5 | entry[1] != 0x3A)
                        continue;

                    char typeChar = (char)entry[0];
                    var rawName = AsciiText(entry, 2, 8).TrimEnd('\0', ' ');
                    int startTrack = entry[10];
                    int startSector = entry[11];
                    int startAddress = entry[12] | (entry[13] << 8);
                    int endAddress = entry[14] | (entry[15] << 8);
                    int size = (endAddress - startAddress) & 0xFFFF;

                    //T: files are BASIC, B: files are machine code. Anything else keeps the
                    //BASIC marker the ROM loads a program from when the type byte is absent.
                    byte vzType = typeChar == 'T' ? (byte)0xF0
                              : typeChar == 'B' ? (byte)0xF1
                              : startAddress == 0x7AE9 ? (byte)0xF0 : (byte)0xF1;

                    //The file is the chain of 126-byte payloads its directory entry points at,
                    //cut to the length the entry names.
                    var payload = new List<byte>();
                    var visited = new HashSet<int>();
                    int curTrack = startTrack;
                    int curSector = startSector;
                    int expectedSectors = (size + PayloadPerSector - 1) / PayloadPerSector;
                    while (visited.Count < expectedSectors & curTrack > 0 & curTrack < Tracks & curSector >= 0 & curSector < SectorsPerTrack)
                    {
                        int key = curTrack * SectorsPerTrack + curSector;
                        if (!visited.Add(key) | sectors[key] == null)
                            break;
                        payload.AddRange(sectors[key].Take(PayloadPerSector));
                        curTrack = sectors[key][126];
                        curSector = sectors[key][127];
                    }
                    var data = payload.Take(size).ToArray();

                    files.Add(new ExtractedFile
                    {
                        FileName = UniqueName(usedNames, SanitiseFileName(rawName)) + ".vz",
                        Contents = BuildVzFile(rawName, vzType, startAddress, data),
                        VzType = vzType,
                        StartAddress = startAddress,
                        EndAddress = endAddress,
                        Size = data.Length
                    });
                }
            }
            return files;
        }

        //The image as 640 sectors of 128 bytes, indexed as track * 16 + sector. A slot image
        //puts each sector in the slot its number names through the interleave, so the IDAM
        //sector number is what places it.
        private static byte[][] ToFlatSectors(byte[] image)
        {
            var sectors = new byte[Tracks * SectorsPerTrack][];
            if (image.Length >= SlotImageSize)
            {
                for (int track = 0; track < Tracks; track++)
                {
                    for (int slot = 0; slot < SectorsPerTrack; slot++)
                    {
                        int record = track * 2480 + slot * RecordSize;
                        int sectorNo = image[record + 12];
                        if (sectorNo >= SectorsPerTrack)
                            continue;
                        sectors[track * SectorsPerTrack + sectorNo] =
                            image.Skip(record + DataStartInRecord).Take(SectorSize).ToArray();
                    }
                }
                return sectors;
            }
            if (image.Length < FlatImageSize)
                throw new Exception($"Disk image is too small to hold a disk: {image.Length} bytes.");
            for (int s = 0; s < sectors.Length; s++)
                sectors[s] = image.Skip(s * SectorSize).Take(SectorSize).ToArray();
            return sectors;
        }

        //Bytes as ASCII, the high half replaced the way a lossy decode replaces it.
        private static string AsciiText(byte[] source, int start, int count)
        {
            var text = new StringBuilder(count);
            for (int i = start; i < start + count; i++)
                text.Append(i < source.Length & source[i] < 0x80 ? (char)source[i] : '?');
            return text.ToString();
        }

        //A file name Windows accepts: the characters it refuses become underscores, and an
        //empty one becomes UNNAMED.
        internal static string SanitiseFileName(string name)
        {
            var cleaned = InvalidFileNameChars.Replace(name.Trim(), "_");
            return cleaned.Length == 0 ? "UNNAMED" : cleaned;
        }

        //Two directory entries can name the same file; the second one gets a number so it
        //does not overwrite the first.
        internal static string UniqueName(Dictionary<string, int> usedNames, string baseName)
        {
            int count;
            if (!usedNames.TryGetValue(baseName, out count))
            {
                usedNames[baseName] = 0;
                return baseName;
            }
            usedNames[baseName] = count + 1;
            return baseName + "_" + (count + 1);
        }

        //The 24-byte header a .vz carries: the VZF0 marker, the name padded to 17 bytes,
        //the type, and the 16-bit load address.
        internal static byte[] BuildVzFile(string rawName, byte vzType, int startAddress, byte[] data)
        {
            var file = new List<byte>();
            file.AddRange(Encoding.ASCII.GetBytes("VZF0"));
            var name = new byte[17];
            var raw = Encoding.ASCII.GetBytes(rawName);
            Array.Copy(raw, name, Math.Min(raw.Length, 17));
            file.AddRange(name);
            file.Add(vzType);
            file.Add((byte)(startAddress & 0xFF));
            file.Add((byte)((startAddress >> 8) & 0xFF));
            file.AddRange(data);
            return file.ToArray();
        }
    }
}