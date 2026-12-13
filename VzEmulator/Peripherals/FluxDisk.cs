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
        //A capture is FM encoded, so the bytes are recovered by finding the sectors among the
        //flux intervals - see RecoverSectors - and the track image is then built the way a .dsk
        //stores it. A capture written from a .dsk by DiskConverter.WriteFluxImage holds the same
        //FM encoding, and decodes the way a real one does.

        public int Size = 99200;
        public int TrackLength = 2480;
        public int Tracks = 40;
        //A .scp carries no sector count, so the count starts at the standard 16 and a track
        //that turns out to hold more re-shapes the medium (PaulDos allows up to 24).
        public int SectorsPerTrack = 16;
        public const int MaxSectorsPerTrack = 24;   // the discovery ceiling, matching PaulDos's DPB
        public int Positions = 80;                  // half-step positions, indexed as ScpImage table entries
        public int CellsPerTrack { get { return TrackLength * 8; } }   // one cell per encoded bit
        public const int MaxSaneRevolutionUnits = 100000000;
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
        public string SourceFormat { get; }
        public int PositionsCaptured { get; }

        private TrackFlux[] positionFlux;
        private readonly Dictionary<int, int[]> idamOffsets = new Dictionary<int, int[]>();
        private readonly Dictionary<int, int> idamBitCounts = new Dictionary<int, int>();

        public struct TrackFlux
        {
            public int[] fluxValues;                // spacer-folded intervals, in resolution units, first revolution
            public List<int[]> revolutionValues;    // spacer-folded intervals of every revolution that holds flux
            public List<int> revolutionDurations;   // declared length of each revolution, aligned with revolutionValues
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
            SidesPresent = image.SidesPresent;
            TwoSidesCaptured = image.TwoSidesCaptured;
            RevolutionsPerTrack = image.RevolutionsPerTrack;
            SourceFormat = "SuperCard Pro flux capture";
            var chosenSide = side < 0 ? image.PrimarySide : side;

            //The capture decides the medium's shape: a .scp has no track count of its own,
            //so the table's reach grows the geometry - up to 43 tracks and beyond, with the
            //positions a track needs to hold its flux. Sector count is not in the capture at
            //all and is discovered sector by sector during decoding instead.
            int maxPosition = Positions - 1;
            foreach (var capture in image.Captures)
            {
                var capturePosition = TwoSidesCaptured ? capture.trackNo * 2 : capture.position;
                if (capturePosition > maxPosition)
                    maxPosition = capturePosition;
            }
            Positions = Math.Max(Positions, maxPosition + 1);
            Tracks = Math.Max(Tracks, maxPosition / 2 + 1);
            Size = Math.Max(Size, Tracks * TrackLength);
            positionFlux = BuildEmptyPositions();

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
                positionFlux[position].revolutionDurations = capture.revolutionDurations ?? new List<int>();
                positionFlux[position].revolutionUnits = ResolveRevolutionUnits(capture.indexTimeUnits, capture.fluxValues);
                PositionsCaptured++;
            }
        }

        private TrackFlux[] BuildEmptyPositions()
        {
            var positions = new TrackFlux[Positions];
            for (int p = 0; p < Positions; p++)
            {
                positions[p] = new TrackFlux { fluxValues = new int[0], revolutionValues = new List<int[]>(), revolutionDurations = new List<int>(), revolutionUnits = 0, cells = null, fluxSuperseded = false };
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
            //A cache entry only answers while the shape it was decoded under still holds:
            //recovering a sector can raise the sector count - and with it the track length -
            //which moves every track's byte boundaries.
            if (flux.cells != null && flux.cells.Length == TrackLength)
                return flux.cells;

            //A band with no recoverable sector reads as zeroes. Flux intervals have no other
            //layout a track image could come from: the FM encoding is the format, not a
            //convenience view of one.
            var cells = new byte[TrackLength];
            if (flux.revolutionValues.Count > 0)
            {
                var recovered = RecoverSectors(position, flux);
                if (recovered != null)
                    cells = recovered;
                if (cells.Length != TrackLength)
                    cells = new byte[TrackLength];
            }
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
        //revolution holds is looked for there too. A sector still missing after all of that is
        //handed to the pair-sum slicer below, which reads the same flux under thresholds scaled
        //to the measured revolution and can recover a weak sector by voting between passes.
        private byte[] RecoverSectors(int position, TrackFlux flux)
        {
            var chosen = CollectZonedSectors(position, flux);
            if (chosen.Count < SectorsPerTrack)
                FillMissingFromSlicer(position, flux, chosen);
            if (chosen.Count == 0)
                return null;
            //The .scp carries no sector count, so a track holding more sectors than the
            //medium expects re-shapes it: the count is uniform across a disk, one verified
            //sector above the ceiling is enough to raise it. The track length rises with
            //the count - a track holds its slots and the formatter's trailing gap, the way
            //a .dsk does - and every track decoded so far was addressing a shape that no
            //longer exists, so their readings are dropped and decode again.
            var observed = SectorsPerTrack;
            foreach (var entry in chosen.Keys)
                observed = Math.Max(observed, entry + 1);
            if (observed > SectorsPerTrack)
            {
                SectorsPerTrack = observed;
                TrackLength = observed * SectorSlotLength + 16;
                Size = Math.Max(Size, Tracks * TrackLength);
                for (int p = 0; p < Positions; p++)
                    positionFlux[p].cells = null;
            }
            return BuildTrackCells(position / 2, chosen);
        }

        //The fixed-window pass: collect every candidate the zoned decoders can verify, then
        //choose the winner per sector. An empty result means the windows saw no sector of this
        //track at all: the zoned decoder emits one bit per non-window interval, a lossy run-
        //length view of the flux, and a capture whose cells are written clean - one made from a
        //.dsk by DiskConverter - produces output in which no sync can appear, leaving every
        //sector to the slicer.
        private Dictionary<byte, byte[]> CollectZonedSectors(int position, TrackFlux flux)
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
                return new Dictionary<byte, byte[]>();

            //A sector that spans the index of every revolution is still whole across the join
            //of two of them.
            bool allFound = true;
            for (int sector = 0; sector < SectorsPerTrack; sector++)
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
            return ChooseSectors(candidates);
        }

        //The slot a sector number occupies under this medium's interleave, -1 when the
        //sector number is beyond what this geometry knows. The table is regenerated when
        //the sector count changes, so an 18-sector capture lays out under PaulDos's
        //interleave rather than a nonsense identity mapping.
        private byte[] sectorOrder;
        public int SlotOfSector(int sectorNo)
        {
            if (sectorOrder == null || sectorOrder.Length != SectorsPerTrack)
                sectorOrder = Disk.KnownSectorOrder(SectorsPerTrack);
            for (int slot = 0; slot < sectorOrder.Length; slot++)
                if (sectorOrder[slot] == (byte)sectorNo) return slot;
            return -1;
        }

        //The other direction: the sector number a physical slot holds under this medium's
        //interleave. Sectors repeat past the end of the list, so the slot is taken modulo
        //the number of sectors per track, exactly as the .dsk disk's SectorOfSlot does.
        public int SectorOfSlot(int slot)
        {
            if (sectorOrder == null || sectorOrder.Length != SectorsPerTrack)
                sectorOrder = Disk.KnownSectorOrder(SectorsPerTrack);
            var wrapped = slot % sectorOrder.Length;
            if (wrapped < 0) wrapped += sectorOrder.Length;
            return sectorOrder[wrapped];
        }

        //The recovered track image is the .dsk shape: each sector in the slot its number
        //names through the interleave, with the checksums recalculated over the data.
        //The interleave follows this medium's own sector count - the 16-sector standard
        //table or PaulDos's 18-sector one - exactly as a .dsk's does.
        private byte[] BuildTrackCells(int wantTrack, Dictionary<byte, byte[]> chosen)
        {
            var cells = new byte[TrackLength];
            foreach (var entry in chosen)
            {
                int slot = SlotOfSector(entry.Key) * SectorSlotLength;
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

        //The pair-sum slicer, for the sectors the fixed windows could not read. A capture whose
        //cell pitch has drifted from the windows still reads when its thresholds are scaled to
        //the revolution that was actually measured: an interval shorter than the data cut pairs
        //with its neighbour, because a data transition splits one cell in two, an interval near
        //the pitch is a clock cell, and anything else leaves the bit undecided rather than
        //guessing. Seven threshold settings are tried in order of trust, over the revolutions
        //stitched into one stream as well as over each revolution alone, and a sector still
        //failing its checksum after all of them is voted between every bit slice ever taken of
        //it, one contested bit at a time.
        private static readonly (double Scale, double CdRatio)[] SlicerSweep =
        {
            (1.00, 0.58), (1.00, 0.52), (1.00, 0.64), (0.96, 0.58), (1.04, 0.58), (0.93, 0.55), (1.07, 0.62)
        };

        private const uint IdamSyncInt = 0xFEE718C3;    // FE E7 18 C3 as 32 bits, most significant bit first
        private const uint DataSyncInt = 0xC318E7FE;    // C3 18 E7 FE, the gap that introduces a sector's data
        private const int SyncErrorAllowance = 3;       // sync bits a noisy capture is allowed to lose
        private const int SectorBits = (128 + 2) * 8;   // data, checksum, and the bit the write gate cuts

        private struct SlicedStream
        {
            public int Duration;                // declared length of this stream's revolution, 0 when unknown
            public int[] Intervals;
        }

        //A sector the slicer found: its bytes, whether its checksum verified, and - for a sector
        //no reading has satisfied yet - the raw bit slices kept for the vote.
        private class SlicerFinding
        {
            public byte[] Payload;
            public bool CrcOk;
        }

        private void FillMissingFromSlicer(int position, TrackFlux flux, Dictionary<byte, byte[]> chosen)
        {
            if (flux.revolutionValues.Count == 0)
                return;
            int wantTrack = position / 2;
            var durations = flux.revolutionDurations;

            //The stitched stream is tried first: it is the one place a sector no revolution
            //holds whole can still be found. Every revolution follows with its own timing.
            int average = 0;
            for (int r = 0; r < durations.Count; r++)
                average += durations[r];
            if (durations.Count > 0)
                average /= durations.Count;
            var streams = new List<SlicedStream>
            {
                new SlicedStream { Duration = average, Intervals = StitchRevolutions(flux.revolutionValues, durations) }
            };
            for (int r = 0; r < flux.revolutionValues.Count; r++)
            {
                streams.Add(new SlicedStream
                {
                    Duration = r < durations.Count ? durations[r] : 0,
                    Intervals = flux.revolutionValues[r]
                });
            }

            var results = new Dictionary<byte, SlicerFinding>();
            var rawCandidates = new Dictionary<byte, List<sbyte[]>>();
            foreach (var setting in SlicerSweep)
            {
                foreach (var stream in streams)
                {
                    var bits = SliceIntervals(stream.Intervals, stream.Duration, setting.Scale, setting.CdRatio);
                    var found = ExtractSlicerSectors(bits, wantTrack, rawCandidates);
                    foreach (var entry in found)
                    {
                        SlicerFinding current;
                        if (!results.TryGetValue(entry.Key, out current) || (entry.Value.CrcOk & !current.CrcOk))
                            results[entry.Key] = entry.Value;
                    }
                    if (AllSectorsOk(results))
                        break;
                }
                if (AllSectorsOk(results))
                    break;
            }

            //The vote: every bit slice ever taken of a sector that still has no verified reading.
            foreach (var entry in rawCandidates)
            {
                SlicerFinding current;
                if (results.TryGetValue(entry.Key, out current) && current.CrcOk)
                    continue;
                var voted = MajorityVoteSectors(entry.Value);
                if (voted.CrcOk | !results.ContainsKey(entry.Key))
                    results[entry.Key] = voted;
            }

            //Only a verified reading is adopted; a sector the fixed windows already hold keeps
            //its reading, because a checksum does not fail by luck.
            foreach (var entry in results)
            {
                if (entry.Value.CrcOk & !chosen.ContainsKey(entry.Key))
                    chosen[entry.Key] = entry.Value.Payload;
            }
        }

        private bool AllSectorsOk(Dictionary<byte, SlicerFinding> results)
        {
            if (results.Count < SectorsPerTrack)
                return false;
            foreach (var entry in results)
            {
                if (!entry.Value.CrcOk)
                    return false;
            }
            return true;
        }

        //Revolutions of one pass are joined into a single stream. The pair of transitions a
        //sector writes across the index pulse is split in two by the pulse itself, so the tail
        //of a revolution - the time left until the pulse - is fused with the head of the next.
        private static int[] StitchRevolutions(List<int[]> revolutions, List<int> durations)
        {
            var stitched = new List<int>();
            for (int r = 0; r < revolutions.Count; r++)
            {
                if (revolutions[r].Length == 0)
                    continue;
                if (r > 0 && stitched.Count > 0 && r - 1 < durations.Count)
                {
                    long tail = durations[r - 1];
                    foreach (var v in revolutions[r - 1])
                        tail -= v;
                    if (tail > 0)
                    {
                        stitched.Add((int)(tail + revolutions[r][0]));
                        for (int i = 1; i < revolutions[r].Length; i++)
                            stitched.Add(revolutions[r][i]);
                        continue;
                    }
                }
                stitched.AddRange(revolutions[r]);
            }
            return stitched.ToArray();
        }

        //The thresholds scale with the revolution that was measured: a pass that ran long has
        //proportionally wide cells. The nominal cell width of a revolution is what the media
        //turns one cell into at this speed; a missing declared length falls back to the pitch a
        //nominal revolution holds.
        private static sbyte[] SliceIntervals(int[] intervals, int durationTicks, double scale, double cdRatio)
        {
            double nominal = durationTicks > 0
                ? durationTicks * 32.2e-6 * 85.0 / 60.0 * scale
                : 1288.0 * 85.0 / 294.4 * scale;
            double cdMax = nominal * cdRatio;
            double singleMin = nominal * 0.70;
            double singleMax = nominal * 1.45;
            double pairMin = nominal * 0.68;
            double pairMax = nominal * 1.60;

            var bits = new List<sbyte>(intervals.Length);
            int idx = 0;
            int n = intervals.Length;
            while (idx < n)
            {
                long t = intervals[idx];
                if (t < cdMax && idx + 1 < n)
                {
                    long pair = t + intervals[idx + 1];
                    if (pair >= pairMin && pair <= pairMax)
                    {
                        bits.Add(1);
                        idx += 2;
                        continue;
                    }
                }
                if (t >= singleMin && t <= singleMax)
                {
                    bits.Add(0);
                    idx++;
                    continue;
                }
                bits.Add(-1);
                idx++;
            }
            return bits.ToArray();
        }

        //Sectors are located by their IDAM and their data by the gap that introduces it, both
        //matched as 32-bit patterns with a few bits of error allowed, because weak bits lose
        //sync bits and a strict match throws the sector away. What decides a sector is its
        //checksum; a slice that fails it is kept for the vote rather than dropped.
        private Dictionary<byte, SlicerFinding> ExtractSlicerSectors(sbyte[] bits, int expectedTrack, Dictionary<byte, List<sbyte[]>> rawCandidates)
        {
            var found = new Dictionary<byte, SlicerFinding>();
            int n = bits.Length;
            uint win = 0;
            int i = 0;
            while (i < n - 24)
            {
                win = ((win << 1) | (uint)(bits[i] == 1 ? 1 : 0)) & 0xFFFFFFFF;
                if (i >= 31 && HammingDistance(win ^ IdamSyncInt) <= SyncErrorAllowance)
                {
                    int pos = i + 1;
                    int trk = ReadStrict(bits, pos);
                    int sec = ReadStrict(bits, pos + 8);
                    int hdrChk = ReadStrict(bits, pos + 16);

                    //The ceiling is the discovery cap, not the current expectation: a sector
                    //the medium has not met before is exactly what re-shapes it.
                    if (trk == expectedTrack && sec >= 0 && sec < MaxSectorsPerTrack && hdrChk == ((trk + sec) & 0xFF))
                    {
                        uint dWin = 0;
                        int scanStart = pos + 24;
                        int scanEnd = Math.Min(n - SectorBits, scanStart + 64 * 8);
                        for (int s = scanStart; s < scanEnd; s++)
                        {
                            dWin = ((dWin << 1) | (uint)(bits[s] == 1 ? 1 : 0)) & 0xFFFFFFFF;
                            if (s - scanStart < 31 || HammingDistance(dWin ^ DataSyncInt) > SyncErrorAllowance)
                                continue;
                            int dPos = s + 1;
                            if (dPos + SectorBits > n)
                                break;
                            var slice = new sbyte[SectorBits];
                            Array.Copy(bits, dPos, slice, 0, SectorBits);

                            //The write gate turns off at the last checksum bit, so a capture cut
                            //there loses it and nothing else; every other bit of the slice must
                            //have been read.
                            bool clean = true;
                            for (int b = 0; b < SectorBits - 1; b++)
                            {
                                if (slice[b] < 0)
                                {
                                    clean = false;
                                    break;
                                }
                            }
                            if (clean)
                            {
                                byte cLo, cHi;
                                var payload = AssembleSector(slice, out cLo, out cHi);
                                if (CheckSlicerChecksum(payload, cLo, cHi, slice[SectorBits - 1] < 0))
                                {
                                    SlicerFinding current;
                                    if (!found.TryGetValue((byte)sec, out current) || !current.CrcOk)
                                        found[(byte)sec] = new SlicerFinding { Payload = payload, CrcOk = true };
                                    i = dPos + SectorBits;
                                    win = 0;
                                    break;
                                }
                            }
                            AddRawCandidate(rawCandidates, (byte)sec, slice);
                            break;
                        }
                    }
                }
                i++;
            }
            return found;
        }

        //Every bit slice a sector produced is voted bit by bit, the undecided bits abstaining.
        //A vote that still fails its checksum is given one more chance: the contested bits, the
        //ones the passes disagreed about, are flipped one at a time, least confident first.
        private static SlicerFinding MajorityVoteSectors(List<sbyte[]> candidates)
        {
            var voted = new int[SectorBits];
            var contested = new List<(int Margin, int Bit)>();
            for (int b = 0; b < SectorBits; b++)
            {
                int ones = 0;
                int zeros = 0;
                foreach (var cand in candidates)
                {
                    if (cand[b] == 1)
                        ones++;
                    else if (cand[b] == 0)
                        zeros++;
                }
                voted[b] = ones >= zeros ? 1 : 0;
                if (ones > 0 && zeros > 0)
                    contested.Add((Math.Abs(ones - zeros), b));
            }
            contested.Sort((a, b) => a.Margin != b.Margin ? a.Margin - b.Margin : a.Bit - b.Bit);

            byte cLo, cHi;
            var payload = AssembleSector(voted, out cLo, out cHi);
            if (CheckSlicerChecksum(payload, cLo, cHi, true))
                return new SlicerFinding { Payload = payload, CrcOk = true };

            for (int c = 0; c < contested.Count && c < 64; c++)
            {
                voted[contested[c].Bit] ^= 1;
                payload = AssembleSector(voted, out cLo, out cHi);
                if (CheckSlicerChecksum(payload, cLo, cHi, true))
                    return new SlicerFinding { Payload = payload, CrcOk = true };
                voted[contested[c].Bit] ^= 1;
            }
            return new SlicerFinding { Payload = payload, CrcOk = false };
        }

        //1040 bits to a 128-byte payload plus its two checksum bytes, most significant bit
        //first. An undecided bit contributes a zero, matching what a vote treats it as.
        private static byte[] AssembleSector(sbyte[] bits, out byte cLo, out byte cHi)
        {
            var values = new int[bits.Length];
            for (int i = 0; i < bits.Length; i++)
                values[i] = bits[i] == 1 ? 1 : 0;
            return AssembleSector(values, out cLo, out cHi);
        }

        //130 bytes from 1040 bits, most significant bit first.
        private static byte[] AssembleSector(int[] bits, out byte cLo, out byte cHi)
        {
            var result = new byte[130];
            for (int b = 0; b < 130; b++)
            {
                int value = 0;
                for (int k = 0; k < 8; k++)
                    value = (value << 1) | bits[b * 8 + k];
                result[b] = (byte)value;
            }
            cLo = result[128];
            cHi = result[129];
            var payload = new byte[128];
            Array.Copy(result, payload, 128);
            return payload;
        }

        //The two checksum bytes follow the data in either order, and when the write gate cut
        //the last bit of the high byte, the flipped candidate is tried as well.
        private static bool CheckSlicerChecksum(byte[] payload, int cLo, int cHi, bool allowLastBitFlip)
        {
            int sum = 0;
            foreach (var b in payload)
                sum += b;
            sum &= 0xFFFF;
            for (int hi = 0; hi < (allowLastBitFlip ? 2 : 1); hi++)
            {
                int candidate = hi == 0 ? cHi : cHi ^ 1;
                if ((cLo | (candidate << 8)) == sum | ((cLo << 8) | candidate) == sum)
                    return true;
            }
            return false;
        }

        private static int HammingDistance(uint value)
        {
            int count = 0;
            while (value != 0)
            {
                value &= value - 1;
                count++;
            }
            return count;
        }

        //Eight bits to a byte, or -1 when any of them was left undecided: a sync pattern or
        //an ID field with a hole in it is not a sync pattern or an ID field.
        private static int ReadStrict(sbyte[] bits, int start)
        {
            int value = 0;
            for (int k = 0; k < 8; k++)
            {
                if (start + k >= bits.Length || bits[start + k] < 0)
                    return -1;
                value = (value << 1) | (bits[start + k] == 1 ? 1 : 0);
            }
            return value;
        }

        private static void AddRawCandidate(Dictionary<byte, List<sbyte[]>> candidates, byte sector, sbyte[] slice)
        {
            List<sbyte[]> list;
            if (!candidates.TryGetValue(sector, out list))
            {
                list = new List<sbyte[]>();
                candidates[sector] = list;
            }
            list.Add(slice);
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

        private List<Idam> FindIdams(bool[] bits, int wantTrack)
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
                //The sector byte needs a range check of its own: a damaged capture can
                //leave a checksum-consistent IDAM whose sector byte is 17 or more, and
                //a sector beyond the discovery cap has no interleave slot anywhere -
                //returning it would later index BuildTrackCells off the track array.
                if (checksum == ((track + sector) & 0xFF) & track == wantTrack & sector >= 0 & sector < MaxSectorsPerTrack)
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

        public byte[] PositionCells(int position)
        {
            return DecodePosition(position);
        }

        //Decode every position the capture holds. A track's decode can re-shape the medium -
        //a sector found above the expected count raises the sector count for the whole disk -
        //so anything that means to trust the medium's geometry decodes everything first and
        //reads the shape afterwards.
        public void DecodeAll()
        {
            for (int position = 0; position < Positions; position++)
                DecodePosition(position);
        }

        //Where each sector's IDAM actually sits on a captured track: the bit offset of its
        //sync byte from the start of a revolution, counted in the sliced cell bits the sector
        //recovery reads from, so the offsets and RevolutionBitCount share one scale. The
        //decoded view normalises every sector into its .dsk slot, so this is the only way to
        //see where a capture really placed them. Null when the track holds no flux left to
        //place a sector from - an overwritten track, or one no pass found an IDAM in - leaving
        //the caller to fall back to the normalised layout. The capture never changes under a
        //medium, so a track's answer is kept for the view's next repaint.
        public int[] SectorIdamOffsets(int track)
        {
            if (track < 0 | track >= Tracks)
                return null;
            int[] cached;
            if (idamOffsets.TryGetValue(track, out cached))
                return cached;
            var offsets = ScanIdamOffsets(track);
            idamOffsets[track] = offsets;
            return offsets;
        }

        //The first revolution of a capture, sliced under every threshold setting in order of
        //trust. The setting that locates the most IDAMs wins, and the length of the bits it
        //sliced to is kept beside its offsets: slice lengths vary between settings, so the
        //scale the angles are read against has to be the winner's own.
        private int[] ScanIdamOffsets(int track)
        {
            var flux = positionFlux[track * 2];
            if (flux.fluxSuperseded | flux.revolutionValues.Count == 0)
                return null;
            int[] intervals = flux.revolutionValues[0];
            int duration = flux.revolutionDurations.Count > 0 ? flux.revolutionDurations[0] : 0;
            int[] best = null;
            sbyte[] bestBits = null;
            int bestFound = 0;
            foreach (var setting in SlicerSweep)
            {
                var bits = SliceIntervals(intervals, duration, setting.Scale, setting.CdRatio);
                var offsets = new int[SectorsPerTrack];
                for (int i = 0; i < offsets.Length; i++)
                    offsets[i] = -1;
                int found = CountIdamOffsets(bits, track, offsets);
                if (found > bestFound)
                {
                    bestFound = found;
                    best = offsets;
                    bestBits = bits;
                }
                if (bestFound >= SectorsPerTrack)
                    break;
            }
            if (best == null)
                return null;
            idamBitCounts[track] = bestBits.Length;
            return best;
        }

        //The offset of each IDAM whose header verifies, written into the offsets array by
        //sector: the sync matched as the 32-bit pattern it is, with the same error allowance
        //the recovery pass uses, and the track, sector and header checksum all verified. A
        //sector already placed keeps its first reading.
        private int CountIdamOffsets(sbyte[] bits, int track, int[] offsets)
        {
            int found = 0;
            uint win = 0;
            int n = bits.Length;
            for (int i = 0; i < n - 24; i++)
            {
                win = ((win << 1) | (uint)(bits[i] == 1 ? 1 : 0)) & 0xFFFFFFFF;
                if (i < 31 | HammingDistance(win ^ IdamSyncInt) > SyncErrorAllowance)
                    continue;
                int pos = i + 1;
                int trk = ReadStrict(bits, pos);
                int sec = ReadStrict(bits, pos + 8);
                int hdrChk = ReadStrict(bits, pos + 16);
                if (trk != track | sec < 0 | sec >= SectorsPerTrack | hdrChk != ((trk + sec) & 0xFF))
                    continue;
                if (offsets[sec] < 0)
                {
                    offsets[sec] = i - 31;
                    found++;
                }
            }
            return found;
        }

        //The length of a revolution of a track in decoded bits, the scale SectorIdamOffsets
        //reads against. Zero when the track holds no flux.
        public int RevolutionBitCount(int track)
        {
            if (track < 0 | track >= Tracks)
                return 0;
            int count;
            if (idamBitCounts.TryGetValue(track, out count))
                return count;
            var flux = positionFlux[track * 2];
            if (flux.revolutionValues.Count > 0)
            {
                var setting = SlicerSweep[0];
                return SliceIntervals(flux.revolutionValues[0],
                    flux.revolutionDurations.Count > 0 ? flux.revolutionDurations[0] : 0,
                    setting.Scale, setting.CdRatio).Length;
            }
            return flux.fluxValues.Length;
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