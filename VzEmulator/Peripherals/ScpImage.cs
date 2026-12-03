using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VzEmulator.Peripherals
{
    public class ScpImage
    {
        //SuperCard Pro flux image. Jim Drew "SuperCard Pro Image File Specification" v2.5.
        //Header and table values are little-endian. Flux values are big-endian.
        //A flux image holds the time between magnetic transitions, not encoded bytes,
        //so it can hold what a sector-level .dsk cannot: copy protection, weak bits, odd gaps.

        public const int HeaderLength = 0x10;
        public const int TrackTableStart = 0x10;
        public const int TrackTableEntries = 168;
        public const int TrackTableEntryLength = 4;
        public const int TrackHeaderLength = 4;       // "TRK" + track number byte
        public const int RevDescriptorStart = 0x04;
        public const int RevDescriptorLength = 12;
        public const int RevDescriptorsMax = 5;
        public const int FluxValueLength = 2;
        public const int SpacerUnits = 65536;         // a flux value of 0 continues the previous interval
        public const int FooterLength = 48;
        public const int FlagIndexMode = 0x01;
        public const int FlagFooter = 0x20;
        public const int FlagExtended = 0x40;

        public string FileName { get; }
        public int DiskType { get; }
        public int RevolutionsPerTrack { get; }
        public int StartTrack { get; }
        public int EndTrack { get; }
        public int Heads { get; }                     // 0 both, 1 side 0 only, 2 side 1 only
        public int ResolutionUnitNs { get; }          // time unit of every flux value
        public int Flags { get; }
        public int PrimarySide { get; }
        public int SidesPresent { get; }
        public bool IndexAtCaptureStart { get; }
        public bool ChecksumValid { get; }
        public List<TrackCapture> Captures { get; }

        public struct TrackCapture
        {
            public int tableEntry;
            public int trackNo;                       // emulator track, tableEntry / 2
            public int side;
            public int indexTimeUnits;                // declared length of one revolution
            public int fluxCount;                     // raw values in the file, before spacer folding
            public int[] fluxValues;                  // spacer-folded intervals, in resolution units
        }

        public static bool IsScpFormat(byte[] fileContents)
        {
            if (fileContents.Length < HeaderLength)
                return false;
            return fileContents[0] == 0x53 & fileContents[1] == 0x43 & fileContents[2] == 0x50;
        }

        public static bool IsScpFile(string fileName)
        {
            return IsScpFormat(File.ReadAllBytes(fileName));
        }

        public ScpImage(byte[] fileContents)
        {
            if (!IsScpFormat(fileContents))
            {
                throw new Exception($"Invalid .scp file. Unknown File Header: 0x{ReadUInt32LE(fileContents, 0):X8}");
            }

            int version = fileContents[0x03];
            DiskType = fileContents[0x04];
            RevolutionsPerTrack = fileContents[0x05];
            StartTrack = fileContents[0x06];
            EndTrack = fileContents[0x07];
            Flags = fileContents[0x08];
            int cellWidth = fileContents[0x09];
            Heads = fileContents[0x0A];
            int resolution = fileContents[0x0B];

            if ((Flags & FlagExtended) == FlagExtended)
            {
                //Extended mode moves the track table and allows more than five revolutions.
                throw new Exception($"Unsupported .scp file. Extended mode flag is set (flags 0x{Flags:X2}, bit 6).");
            }
            if (cellWidth != 0)
            {
                throw new Exception($"Unsupported .scp file. Flux values are not 16 bit (cell width {cellWidth}).");
            }
            if (RevolutionsPerTrack < 1 | RevolutionsPerTrack > RevDescriptorsMax)
            {
                throw new Exception($"Unsupported .scp file. Revolutions per track is {RevolutionsPerTrack}.");
            }

            ResolutionUnitNs = (resolution + 1) * 25;
            IndexAtCaptureStart = (Flags & FlagIndexMode) == FlagIndexMode;
            PrimarySide = Heads == 2 ? 1 : 0;
            ChecksumValid = ChecksumMatches(fileContents);

            var found = new List<TrackCapture>();
            SidesPresent = 1;
            for (int entry = 0; entry < TrackTableEntries; entry++)
            {
                int offset = ReadUInt32LE(fileContents, TrackTableStart + entry * TrackTableEntryLength);
                if (offset == 0)
                    continue;
                int side = entry % 2;
                if (side != PrimarySide)
                {
                    SidesPresent = 2;
                    continue;
                }
                var capture = ParseTrack(fileContents, offset, entry, entry / 2, side);
                if (capture != null)
                    found.Add(capture);
            }
            Captures = found;
        }

        private bool ChecksumMatches(byte[] fileContents)
        {
            //The header checksum covers 0x10 to end of file. A footer, when present, sits after the
            //track data and may be preceded by an ASCII timestamp, so both ends are accepted.
            int expected = (int)ReadUInt32LE(fileContents, 0x0C);
            if (expected == 0)
                return true;
            int end = fileContents.Length;
            if ((Flags & FlagFooter) == FlagFooter)
                end = fileContents.Length - FooterLength;
            return SumFrom(fileContents, HeaderLength, end) == expected
                    | SumFrom(fileContents, HeaderLength, fileContents.Length) == expected;
        }

        private int SumFrom(byte[] fileContents, int start, int end)
        {
            int sum = 0;
            for (int i = start; i < end; i++)
            {
                sum += fileContents[i];
            }
            return sum;
        }

        private TrackCapture ParseTrack(byte[] fileContents, int offset, int entry, int track, int side)
        {
            if (offset + TrackHeaderLength > fileContents.Length)
                return null;
            if (!(fileContents[offset] == 0x54 & fileContents[offset + 1] == 0x52 & fileContents[offset + 2] == 0x4B))
                return null;

            int descriptor = offset + RevDescriptorStart;
            if (descriptor + RevDescriptorLength > fileContents.Length)
                return null;

            int indexTime = ReadInt32LE(fileContents, descriptor);
            int fluxCount = ReadInt32LE(fileContents, descriptor + 4);
            int dataOffset = ReadInt32LE(fileContents, descriptor + 8);

            //Revolution 0 only. The other revolutions of the same band characterise weak bits,
            //which this drive has no way to act on.
            int fluxStart = offset + dataOffset;
            if (dataOffset == 0)
                fluxStart = descriptor + RevDescriptorsMax * RevDescriptorLength;
            if (fluxStart + fluxCount * FluxValueLength > fileContents.Length)
                return null;

            var values = new List<int>();
            long pending = 0;
            for (int i = 0; i < fluxCount; i++)
            {
                int at = fluxStart + i * FluxValueLength;
                int raw = (fileContents[at] << 8) | fileContents[at + 1];
                if (raw == 0)
                {
                    pending += SpacerUnits;
                    continue;
                }
                values.Add((int)(raw + pending));
                pending = 0;
            }

            return new TrackCapture
            {
                tableEntry = entry,
                trackNo = track,
                side = side,
                indexTimeUnits = indexTime,
                fluxCount = fluxCount,
                fluxValues = values.ToArray()
            };
        }

        private int ReadInt32LE(byte[] fileContents, int at)
        {
            return fileContents[at] | (fileContents[at + 1] << 8) | (fileContents[at + 2] << 16) | (fileContents[at + 3] << 24);
        }

        private int ReadUInt32LE(byte[] fileContents, int at)
        {
            return ReadInt32LE(fileContents, at);
        }
    }
}
