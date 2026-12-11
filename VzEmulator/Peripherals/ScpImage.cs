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
        //Table entry n is position n: track n/2 at half-step n%2. The odd entries are a second
        //head only when the header says both heads were used; otherwise they are the half-step
        //positions a copy-protected disk is written at, and they must be kept.

        public const int HeaderLength = 0x10;
        public const int TrackTableStart = 0x10;
        public const int TrackTableEntries = 168;
        public const int TrackTableEntryLength = 4;
        public const int TrackHeaderLength = 4;       // "TRK" + track number byte
        public const int RevDescriptorStart = 0x04;
        public const int RevDescriptorLength = 12;
        public const int RevDescriptorsMax = 8;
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
        public bool TwoSidesCaptured { get; }         // the odd table entries are a second head
        public int SidesPresent { get; }
        public int PositionsPresent { get; }              // distinct table entries holding flux
        public bool IndexAtCaptureStart { get; }
        public bool ChecksumValid { get; }
        public List<TrackCapture> Captures { get; }

        public struct TrackCapture
        {
            public int position;                      // table entry, the addressable half-step position
            public int halfStep;                      // position % 2, non-zero for data between tracks
            public int trackNo;                       // emulator track, position / 2
            public int side;                          // only meaningful when two heads were captured
            public int indexTimeUnits;                // declared length of one revolution
            public int fluxCount;                     // raw values in the file, before spacer folding
            public int[] fluxValues;                  // spacer-folded intervals, in resolution units
            public List<int[]> revolutionValues;      // one entry per revolution that holds flux; the first is fluxValues
            public List<int> revolutionDurations;     // declared length of each revolution, aligned with revolutionValues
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
            //Only a capture taken with both heads has a second side in the odd table entries.
            //Otherwise the odd entries are half-step positions, and dropping them would drop
            //the copy-protected data a .dsk has nowhere to put. Both heads are kept here; the
            //medium decides which one it holds.
            bool twoSidesCaptured = Heads == 0;
            TwoSidesCaptured = twoSidesCaptured;
            SidesPresent = 1;
            for (int position = 0; position < TrackTableEntries; position++)
            {
                int offset = ReadUInt32LE(fileContents, TrackTableStart + position * TrackTableEntryLength);
                if (offset == 0)
                    continue;
                int side = position % 2;
                if (twoSidesCaptured && side != PrimarySide)
                    SidesPresent = 2;
                ParseTrack(fileContents, offset, position, position / 2, side, RevolutionsPerTrack, found);
            }
            Captures = found;
            PositionsPresent = found.Count();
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

        private void ParseTrack(byte[] fileContents, int offset, int position, int track, int side, int revolutions, List<TrackCapture> found)
        {
            if (offset + TrackHeaderLength > fileContents.Length)
                return;
            if (!(fileContents[offset] == 0x54 & fileContents[offset + 1] == 0x52 & fileContents[offset + 2] == 0x4B))
                return;

            int descriptor = offset + RevDescriptorStart;
            if (descriptor + RevDescriptorLength > fileContents.Length)
                return;

            //Every revolution of the band, each at its own descriptor. The passes are repeats of
            //the same track, so a sector whose data failed the checksum on one pass can read
            //from another; a decoder that saw only the first pass would drop what the later
            //passes hold.
            var revolutionValues = new List<int[]>();
            var revolutionDurations = new List<int>();
            int[] firstRevolution = new int[0];
            int indexTime = 0;
            int fluxCount = 0;
            for (int rev = 0; rev < revolutions & rev < RevDescriptorsMax; rev++)
            {
                var revDescriptor = descriptor + rev * RevDescriptorLength;
                if (revDescriptor + RevDescriptorLength > fileContents.Length)
                    break;
                int revFluxCount = ReadInt32LE(fileContents, revDescriptor + 4);
                int dataOffset = ReadInt32LE(fileContents, revDescriptor + 8);
                if (rev == 0)
                {
                    indexTime = ReadInt32LE(fileContents, revDescriptor);
                    fluxCount = revFluxCount;
                }
                if (revFluxCount <= 0)
                    continue;

                int fluxStart = offset + dataOffset;
                if (dataOffset == 0)
                    fluxStart = descriptor + RevDescriptorsMax * RevDescriptorLength;
                if (fluxStart + revFluxCount * FluxValueLength > fileContents.Length)
                    continue;

                var values = new List<int>();
                long pending = 0;
                for (int i = 0; i < revFluxCount; i++)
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

                if (rev == 0)
                    firstRevolution = values.ToArray();
                revolutionValues.Add(values.ToArray());
                //The declared revolution length travels with the revolution it describes, so a
                //decoder can scale its timing to the actual speed of that pass.
                revolutionDurations.Add(ReadInt32LE(fileContents, revDescriptor));
            }

            found.Add(new TrackCapture
            {
                position = position,
                halfStep = position % 2,
                trackNo = track,
                side = side,
                indexTimeUnits = indexTime,
                fluxCount = fluxCount,
                fluxValues = firstRevolution,
                revolutionValues = revolutionValues,
                revolutionDurations = revolutionDurations
            });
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
