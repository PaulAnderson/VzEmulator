using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VzEmulator.Peripherals
{
    public class FluxDisk : IMemoryAccessor
    {
        //A disk held as magnetic flux rather than as encoded bytes.
        //The drive asks this medium for a transition at a cell; the cell grid is the same
        //one the VZ ROM decodes bit pairs from, so a flux capture and a .dsk describe
        //the same medium at different resolutions.
        //Flux is held per half-step position, because that is where a real disk holds it.
        //The byte view stays the 40-track .dsk shape: a half-step position is reachable
        //through PositionCells, not through an address, because a .dsk has no slot for it.
        //
        //A real capture is FM encoded, so the bytes are recovered by finding the sectors
        //among the flux intervals - see RecoverSectors - and the track image is then built
        //the way a .dsk stores it. A capture written from a .dsk by DiskConverter.WriteFluxImage
        //holds the cell grid directly, and when no sectors are found the grid is read back
        //the way it was written.

        public int Size = 99200;
        public int TrackLength = 2480;
        public int Tracks = 40;
        public const int Positions = 80;   // Tracks * 2, half-step positions indexed as ScpImage table entries
        public const int CellsPerTrack = 19840;     // TrackLength * 8, one cell per encoded bit
        public const int MaxSaneRevolutionUnits = 100000000;
        public const int MaxWrappedPasses = 4;
        public const int SectorSlotLength = 154;    // what one sector occupies in a .dsk: gap, IDAM, gap, data, checksum

        //The data window of the FM encoding varies with the radius a track sits at - the clock
        //intervals of an outer track are close together and its data intervals sit at the top
        //of the range, while an inner track's data sits low - so a capture is decoded under
        //several windows and every window gets its vote. A narrow window reads fewer false
        //transitions, so it comes first in the list.
        private static readonly int[] ZoneLow = { 94, 70, 65 };
        private static readonly int[] ZoneHigh = { 157, 180, 185 };

        //The IDAM sync byte FE and the three bytes that follow it, E7 18 C3, as the 32 bits
        //the encoding writes them, most significant bit first.
        private static readonly bool[] IdamSync =
        {
            true, true, true, true, true, true, true, false,
            true, true, true, false, false, true, true, true,
            false, false, false, true, true, false, false, false,
            true, true, false, false, false, false, true, true
        };
        private static readonly byte[] Gap1 = { 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x00 };
        private static readonly byte[] IdamPrefix = { 0xFE, 0xE7, 0x18, 0xC3 };
        private static readonly byte[] Gap2 = { 0x80, 0x80, 0x80, 0x80, 0x80, 0x00, 0xC3, 0x18, 0xE7, 0xFE };

        public int SidesPresent { get; }
        public bool TwoSidesCaptured { get; }         // the odd table entries are a second head
        public int RevolutionsPerTrack { get; }
        public bool IndexAtCaptureStart { get; }
        public string SourceFormat { get; }
        public int PositionsCaptured { get; }

        private TrackFlux[] positionFlux;

        public struct TrackFlux
        {
            public int[] fluxValues;                // spacer-folded intervals, in resolution units, first revolution
            public List<int[]> revolutionValues;    // spacer-folded intervals of every revolution that holds flux
            public long revolutionUnits;            // one revolution, same units
            public byte[] cells;                    // decoded bitmap, 8 cells per byte, null until decoded
            public bool fluxSuperseded;             // set once the drive has written over this track
        }

        public FluxDisk()
        {
            positionFlux = BuildEmptyPositions();
        }

        //A capture taken with both heads holds a second surface in the table. A .dsk and the
        //drive have one surface, so the medium holds the side it was asked for, which is the
        //primary side when none was asked for.
        public FluxDisk(ScpImage image, int side = -1)
        {
            positionFlux = BuildEmptyPositions();
            SidesPresent = image.SidesPresent;
            TwoSidesCaptured = image.TwoSidesCaptured;
            RevolutionsPerTrack = image.RevolutionsPerTrack;
            IndexAtCaptureStart = image.IndexAtCaptureStart;
            SourceFormat = "SuperCard Pro flux capture";
            var chosenSide = side < 0 ? image.PrimarySide : side;
            foreach (var capture in image.Captures)
            {
                if (TwoSidesCaptured && capture.side != chosenSide)
                    continue;
                //The chosen surface of a two-sided capture is recorded at the position of its
                //other half, which is where the table puts it; the .dsk view and the drive
                //address it by track. A single-sided capture keeps its own positions, because
                //data between tracks is real data on a real disk.
                var position = TwoSidesCaptured ? capture.trackNo * 2 : capture.position;
                if (position < 0 | position >= Positions)
                    continue;
                positionFlux[position].fluxValues = capture.fluxValues;
                positionFlux[position].revolutionValues = capture.revolutionValues;
                positionFlux[position].revolutionUnits = ResolveRevolutionUnits(capture.indexTimeUnits, capture.fluxValues);
                PositionsCaptured++;
            }
        }

        private TrackFlux[] BuildEmptyPositions()
        {
            var positions = new TrackFlux[Positions];
            for (int p = 0; p < Positions; p++)
            {
                positions[p] = new TrackFlux { fluxValues = new int[0], revolutionValues = new List<int[]>(), revolutionUnits = 0, cells = null, fluxSuperseded = false };
            }
            return positions;
        }

        private long ResolveRevolutionUnits(int indexTimeUnits, int[] fluxValues)
        {
            //Prefer the declared revolution length: it is what a real drive takes for one pass,
            //and it is what makes the captured band line up with the ROM's read loop.
            if (indexTimeUnits > 0 & indexTimeUnits <= MaxSaneRevolutionUnits)
                return indexTimeUnits;
            //Some captures leave it zero. Then the captured flux is one revolution.
            long sum = 0;
            foreach (var v in fluxValues)
            {
                sum += v;
            }
            return sum;
        }

        private byte[] DecodePosition(int position)
        {
            if (position < 0 | position >= Positions)
                return new byte[TrackLength];
            var flux = positionFlux[position];
            if (flux.cells != null)
                return flux.cells;

            byte[] cells = null;
            if (flux.revolutionValues.Count > 0)
                cells = RecoverSectors(position, flux);
            if (cells == null)
                cells = CellGridDecode(flux);
            positionFlux[position].cells = cells;
            return cells;
        }

        //One revolution of a capture, decoded under one data window: the bits, the IDAMs found
        //in them, and the bit offsets at which a 128-byte window verifies against its checksum.
        private struct RevStream
        {
            public bool[] Bits;
            public List<Idam> Idams;
            public List<int> Windows;
        }

        private struct Idam
        {
            public int At;                       // bit offset of the sync byte
            public byte Sector;
        }

        private struct SectorCandidate
        {
            public char Method;                  // 'A' verified against its gap, 'B' verified against a checksum window
            public byte[] Data;
        }

        //A real capture is FM encoded with one bit per flux interval, and its sectors are found
        //by their IDAMs rather than by where the gaps fall. Every revolution is decoded under
        //every data window, the candidates for a sector are collected across all of them, and
        //the winner is the reading that checksums. A sector that straddles the index of one
        //revolution is whole across the join of two adjacent revolutions, so a sector no single
        //revolution holds is looked for there too.
        private byte[] RecoverSectors(int position, TrackFlux flux)
        {
            int wantTrack = position / 2;
            int revCount = flux.revolutionValues.Count;
            var candidates = new Dictionary<byte, List<SectorCandidate>>();
            var streams = new RevStream[revCount, ZoneLow.Length];

            for (int rev = 0; rev < revCount; rev++)
            {
                for (int zone = 0; zone < ZoneLow.Length; zone++)
                {
                    var bits = FmDecode(flux.revolutionValues[rev], ZoneLow[zone], ZoneHigh[zone]);
                    var idams = FindIdams(bits, wantTrack);
                    if (idams.Count == 0)
                        continue;
                    streams[rev, zone] = new RevStream { Bits = bits, Idams = idams, Windows = ChecksumWindows(bits) };
                    CollectCandidates(streams[rev, zone], candidates);
                }
            }
            if (candidates.Count == 0)
                return null;

            //A sector that spans the index of every revolution is still whole across the join
            //of two of them.
            bool allFound = true;
            for (int sector = 0; sector < 16; sector++)
            {
                if (!candidates.ContainsKey((byte)sector))
                {
                    allFound = false;
                    break;
                }
            }
            if (!allFound & revCount > 1)
            {
                for (int zone = 0; zone < ZoneLow.Length; zone++)
                {
                    for (int rev = 0; rev < revCount; rev++)
                    {
                        if (streams[rev, zone].Bits == null)
                            continue;
                        var next = streams[(rev + 1) % revCount, zone];
                        if (next.Bits == null)
                            continue;
                        var joined = new RevStream
                        {
                            Bits = Join(streams[rev, zone].Bits, next.Bits)
                        };
                        joined.Idams = FindIdams(joined.Bits, wantTrack);
                        if (joined.Idams.Count == 0)
                            continue;
                        joined.Windows = ChecksumWindows(joined.Bits);
                        CollectCandidates(joined, candidates);
                    }
                }
            }

            var chosen = ChooseSectors(candidates);
            if (chosen.Count == 0)
                return null;

            //The recovered track image is the .dsk shape: each sector in the slot its number
            //names through the interleave, with the checksums recalculated over the data.
            var cells = new byte[TrackLength];
            foreach (var entry in chosen)
            {
                int slot = Disk.SlotOfSector(entry.Key) * SectorSlotLength;
                Array.Copy(Gap1, 0, cells, slot, Gap1.Length);
                Array.Copy(IdamPrefix, 0, cells, slot + Gap1.Length, IdamPrefix.Length);
                cells[slot + Gap1.Length + IdamPrefix.Length] = (byte)wantTrack;
                cells[slot + Gap1.Length + IdamPrefix.Length + 1] = entry.Key;
                cells[slot + Gap1.Length + IdamPrefix.Length + 2] = (byte)((wantTrack + entry.Key) & 0xFF);
                Array.Copy(Gap2, 0, cells, slot + Gap1.Length + IdamPrefix.Length + 3, Gap2.Length);
                Array.Copy(entry.Value, 0, cells, slot + Gap1.Length + IdamPrefix.Length + 3 + Gap2.Length, 128);
                int sum = 0;
                foreach (var b in entry.Value)
                {
                    sum = (sum + b) % 0xFFFF;
                }
                cells[slot + SectorSlotLength - 2] = (byte)(sum & 0xFF);
                cells[slot + SectorSlotLength - 1] = (byte)(sum >> 8);
            }
            return cells;
        }

        //One bit per flux interval: an interval inside the data window means a transition
        //follows it, which the encoding writes as one; everything else is a clock cell.
        private static bool[] FmDecode(int[] intervals, int zoneLow, int zoneHigh)
        {
            var bits = new List<bool>(intervals.Length);
            bool dataSeen = false;
            foreach (var interval in intervals)
            {
                if (interval >= zoneLow & interval <= zoneHigh)
                    dataSeen = true;
                else
                {
                    bits.Add(dataSeen);
                    dataSeen = false;
                }
            }
            return bits.ToArray();
        }

        private static List<Idam> FindIdams(bool[] bits, int wantTrack)
        {
            var found = new List<Idam>();
            for (int i = 0; i + 56 <= bits.Length; i++)
            {
                if (!bits[i])
                    continue;
                bool sync = true;
                for (int k = 0; k < IdamSync.Length; k++)
                {
                    if (bits[i + k] != IdamSync[k])
                    {
                        sync = false;
                        break;
                    }
                }
                if (!sync)
                    continue;
                int track = ReadByte(bits, i + 32);
                int sector = ReadByte(bits, i + 40);
                int checksum = ReadByte(bits, i + 48);
                if (checksum == ((track + sector) & 0xFF) & track == wantTrack)
                    found.Add(new Idam { At = i, Sector = (byte)sector });
            }
            return found;
        }

        //The bytes of a data region verify against the two-byte sum that follows them. Windows
        //are found for every bit phase and a sector is located by its window rather than by
        //its gap, because a gap that failed to decode can still leave the data itself intact.
        private static List<int> ChecksumWindows(bool[] bits)
        {
            var windows = new List<int>();
            for (int phase = 0; phase < 8; phase++)
            {
                int count = (bits.Length - phase - 8) / 8;
                if (count < 130)
                    continue;
                var bytes = new byte[count];
                for (int i = 0; i < count; i++)
                    bytes[i] = ReadByte(bits, phase + 8 * i);
                var prefix = new int[count + 1];
                for (int i = 0; i < count; i++)
                    prefix[i + 1] = (prefix[i] + bytes[i]) % 0xFFFF;
                for (int i = 0; i + 130 <= count; i++)
                {
                    int sum = (prefix[i + 128] - prefix[i]) % 0xFFFF;
                    if (sum < 0)
                        sum += 0xFFFF;
                    if (sum != 0 & sum == (bytes[i + 128] | (bytes[i + 129] << 8)))
                        windows.Add(phase + 8 * i);
                }
            }
            windows.Sort();
            return windows;
        }

        private static void CollectCandidates(RevStream stream, Dictionary<byte, List<SectorCandidate>> candidates)
        {
            foreach (var idam in stream.Idams)
            {
                var data = TryGap2Data(stream.Bits, idam.At + 56);
                if (data != null)
                {
                    AddCandidate(candidates, idam.Sector, new SectorCandidate { Method = 'A', Data = data });
                    continue;
                }
                int low = idam.At + 56;
                int high = idam.At + 1300;
                foreach (var window in stream.Windows)
                {
                    if (window < low)
                        continue;
                    if (window > high)
                        break;
                    AddCandidate(candidates, idam.Sector, new SectorCandidate { Method = 'B', Data = ReadBytes(stream.Bits, window, 128) });
                    break;
                }
            }
        }

        //A sector whose IDAM decoded is checked in place: the gap that must follow it, the 128
        //data bytes, and the sum of those bytes. A few bits of jitter shift the gap, so the
        //nearby shifts are tried.
        private static byte[] TryGap2Data(bool[] bits, int idamEnd)
        {
            for (int shift = -4; shift <= 4; shift++)
            {
                int gap2 = idamEnd + shift;
                if (gap2 < 0 || gap2 + 1120 > bits.Length)
                    continue;
                bool gap2Match = true;
                for (int k = 0; k < Gap2.Length; k++)
                {
                    if (ReadByte(bits, gap2 + 8 * k) != Gap2[k])
                    {
                        gap2Match = false;
                        break;
                    }
                }
                if (!gap2Match)
                    continue;
                var data = ReadBytes(bits, gap2 + 80, 128);
                int sum = 0;
                foreach (var b in data)
                {
                    sum = (sum + b) % 0xFFFF;
                }
                int stored = ReadByte(bits, gap2 + 1104) | (ReadByte(bits, gap2 + 1112) << 8);
                if (sum == stored)
                    return data;
            }
            return null;
        }

        //The winner per sector: a reading verified against its gap outranks every window, and
        //among window-only readings two independent finds are needed, because a window that
        //verifies by chance is common enough across thousands of positions to reach one vote.
        private static Dictionary<byte, byte[]> ChooseSectors(Dictionary<byte, List<SectorCandidate>> candidates)
        {
            var chosen = new Dictionary<byte, byte[]>();
            foreach (var entry in candidates)
            {
                var verified = entry.Value.Where(c => c.Method == 'A').Select(c => c.Data).ToList();
                if (verified.Count > 0)
                {
                    byte[] winner;
                    MajorityCount(verified, out winner);
                    chosen[entry.Key] = winner;
                    continue;
                }
                var windowed = entry.Value.Where(c => c.Method == 'B').Select(c => c.Data).ToList();
                byte[] data;
                if (MajorityCount(windowed, out data) >= 2)
                    chosen[entry.Key] = data;
            }
            return chosen;
        }

        //The most common reading; a tie is settled by the first to find it, so the result
        //cannot depend on dictionary or hash order.
        private static int MajorityCount(IList<byte[]> readings, out byte[] winner)
        {
            winner = null;
            int best = 0;
            for (int i = 0; i < readings.Count; i++)
            {
                int count = 0;
                for (int j = 0; j < readings.Count; j++)
                {
                    if (SameBytes(readings[i], readings[j]))
                        count++;
                }
                if (count > best)
                {
                    best = count;
                    winner = readings[i];
                }
            }
            return best;
        }

        private static void AddCandidate(Dictionary<byte, List<SectorCandidate>> candidates, byte sector, SectorCandidate candidate)
        {
            List<SectorCandidate> list;
            if (!candidates.TryGetValue(sector, out list))
            {
                list = new List<SectorCandidate>();
                candidates[sector] = list;
            }
            list.Add(candidate);
        }

        private static bool[] Join(bool[] first, bool[] second)
        {
            var joined = new bool[first.Length + second.Length];
            Array.Copy(first, 0, joined, 0, first.Length);
            Array.Copy(second, 0, joined, first.Length, second.Length);
            return joined;
        }

        private static bool SameBytes(byte[] a, byte[] b)
        {
            if (a.Length != b.Length)
                return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i])
                    return false;
            }
            return true;
        }

        private static byte ReadByte(bool[] bits, int start)
        {
            int value = 0;
            for (int k = 0; k < 8; k++)
            {
                value = (value << 1) | (bits[start + k] ? 1 : 0);
            }
            return (byte)value;
        }

        private static byte[] ReadBytes(bool[] bits, int start, int count)
        {
            var result = new byte[count];
            for (int i = 0; i < count; i++)
            {
                result[i] = ReadByte(bits, start + 8 * i);
            }
            return result;
        }

        //The cell grid a capture written from a .dsk holds: cell boundaries are exact fractions
        //of the revolution, so no rounding drifts across 19840 cells.
        private byte[] CellGridDecode(TrackFlux flux)
        {
            var cells = new byte[TrackLength];
            if (flux.fluxValues.Length == 0 | flux.revolutionUnits <= 0)
            {
                return cells;
            }

            long revUnits = flux.revolutionUnits;
            //A capture that did not start at the index has the index pulse one revolution-time in.
            long indexPos = IndexAtCaptureStart ? 0 : revUnits;

            long cursor = 0;
            int pass = 0;
            while (cursor < revUnits & pass < MaxWrappedPasses)
            {
                foreach (var interval in flux.fluxValues)
                {
                    cursor += interval;
                    if (cursor >= revUnits)
                        //The index is a reference point, not a magnetic transition.
                        break;
                    long relative = (cursor - indexPos) % revUnits;
                    if (relative < 0)
                        relative += revUnits;
                    int cell = (int)(relative * CellsPerTrack / revUnits);
                    if (cell >= CellsPerTrack)
                        cell = CellsPerTrack - 1;
                    cells[cell / 8] |= (byte)(0x80 >> (cell & 7));
                }
                pass++;
            }
            return cells;
        }

        public byte[] PositionCells(int position)
        {
            return DecodePosition(position);
        }

        public bool TransitionAt(int position, int cell)
        {
            if (position < 0 | position >= Positions)
                return false;
            cell = ((cell % CellsPerTrack) + CellsPerTrack) % CellsPerTrack;
            var cells = DecodePosition(position);
            return (cells[cell / 8] & (0x80 >> (cell & 7))) != 0;
        }

        public byte this[int address] {
            get
            {
                return DecodedByteAt(address);
            }
            set
            {
                WriteDecodedByte(address, value);
            }
        }

        byte IIndexer.this[int address] {
            get
            {
                return DecodedByteAt(address);
            }
            set
            {
                WriteDecodedByte(address, value);
            }
        }

        int IMemoryAccessor.Size => Size;

        public int Length { get { return Size; } }

        public bool HasFlux(int position)
        {
            if (position < 0 | position >= Positions)
                return false;
            var flux = positionFlux[position];
            if (flux.fluxSuperseded)
                return true;
            return flux.fluxValues.Length > 0;
        }

        public byte[] GetContents(int startAddress, int length)
        {
            var result = new byte[length];
            for (int i = 0; i < length; i++)
            {
                result[i] = DecodedByteAt(startAddress + i);
            }
            return result;
        }

        public void SetContents(int startAddress, byte[] contents, int startIndex = 0, int? length = null)
        {
            int count = length ?? contents.Length - startIndex;
            for (int i = 0; i < count; i++)
            {
                WriteDecodedByte(startAddress + i, contents[startIndex + i]);
            }
        }

        private byte DecodedByteAt(int address)
        {
            if (address < 0 | address >= Size)
                return 0;
            //The byte view is the .dsk shape, so an address reaches the full-step position of its track.
            return DecodePosition((address / TrackLength) * 2)[address % TrackLength];
        }

        private void WriteDecodedByte(int address, byte value)
        {
            if (address < 0 | address >= Size)
                return;
            int position = (address / TrackLength) * 2;
            //The drive writes encoded bytes, so a write replaces the flux that was there.
            //From here on that position is held as cells; only unwritten positions keep their flux.
            positionFlux[position].cells = DecodePosition(position);
            positionFlux[position].cells[address % TrackLength] = value;
            positionFlux[position].fluxSuperseded = true;
        }

        public byte[] DecodedContents {
            get
            {
                var all = new byte[Size];
                for (int t = 0; t < Tracks; t++)
                {
                    DecodePosition(t * 2).CopyTo(all, t * TrackLength);
                }
                return all;
            }
        }

        public void Reset()
        {
            //do nothing
        }
    }
}