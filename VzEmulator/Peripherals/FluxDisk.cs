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

        public int Size = 99200;
        public int TrackLength = 2480;
        public int Tracks = 40;
        public const int CellsPerTrack = 19840;     // TrackLength * 8, one cell per encoded bit
        public const int MaxSaneRevolutionUnits = 100000000;
        public const int MaxWrappedPasses = 4;

        public int SidesPresent { get; }
        public int RevolutionsPerTrack { get; }
        public bool IndexAtCaptureStart { get; }
        public string SourceFormat { get; }
        public int TrackCount { get; }

        private TrackFlux[] trackFlux;

        public struct TrackFlux
        {
            public int[] fluxValues;                // spacer-folded intervals, in resolution units
            public long revolutionUnits;            // one revolution, same units
            public byte[] cells;                    // decoded bitmap, 8 cells per byte, null until decoded
            public bool fluxSuperseded;             // set once the drive has written over this track
        }

        public FluxDisk()
        {
            trackFlux = BuildEmptyTracks();
        }

        public FluxDisk(ScpImage image)
        {
            trackFlux = BuildEmptyTracks();
            SidesPresent = image.SidesPresent;
            RevolutionsPerTrack = image.RevolutionsPerTrack;
            IndexAtCaptureStart = image.IndexAtCaptureStart;
            SourceFormat = "SuperCard Pro flux capture";
            foreach (var capture in image.Captures)
            {
                if (capture.trackNo < 0 | capture.trackNo >= Tracks)
                    continue;
                trackFlux[capture.trackNo].fluxValues = capture.fluxValues;
                trackFlux[capture.trackNo].revolutionUnits = ResolveRevolutionUnits(capture.indexTimeUnits, capture.fluxValues);
                TrackCount++;
            }
        }

        private TrackFlux[] BuildEmptyTracks()
        {
            var tracks = new TrackFlux[Tracks];
            for (int t = 0; t < Tracks; t++)
            {
                tracks[t] = new TrackFlux { fluxValues = new int[0], revolutionUnits = 0, cells = null, fluxSuperseded = false };
            }
            return tracks;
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

        private byte[] DecodeTrack(int track)
        {
            var flux = trackFlux[track];
            if (flux.cells != null)
                return flux.cells;

            var cells = new byte[TrackLength];
            if (flux.fluxValues.Length == 0 | flux.revolutionUnits <= 0)
            {
                trackFlux[track].cells = cells;
                return cells;
            }

            //Cell boundaries are exact fractions of the revolution, so no rounding drifts across 19840 cells.
            long revUnits = flux.revolutionUnits;
            //A capture that did not start at the index has the index pulse one revolution-time in.
            long indexPos = IndexAtCaptureStart ? 0 : revUnits;

            long position = 0;
            int pass = 0;
            while (position < revUnits & pass < MaxWrappedPasses)
            {
                foreach (var interval in flux.fluxValues)
                {
                    position += interval;
                    if (position >= revUnits)
                        //The index is a reference point, not a magnetic transition.
                        break;
                    long relative = (position - indexPos) % revUnits;
                    if (relative < 0)
                        relative += revUnits;
                    int cell = (int)(relative * CellsPerTrack / revUnits);
                    if (cell >= CellsPerTrack)
                        cell = CellsPerTrack - 1;
                    cells[cell / 8] |= (byte)(0x80 >> (cell & 7));
                }
                pass++;
            }

            trackFlux[track].cells = cells;
            return cells;
        }

        public bool TransitionAt(int track, int cell)
        {
            if (track < 0 | track >= Tracks)
                return false;
            cell = ((cell % CellsPerTrack) + CellsPerTrack) % CellsPerTrack;
            var cells = DecodeTrack(track);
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

        public bool HasFlux(int track)
        {
            if (track < 0 | track >= Tracks)
                return false;
            var flux = trackFlux[track];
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
            return DecodeTrack(address / TrackLength)[address % TrackLength];
        }

        private void WriteDecodedByte(int address, byte value)
        {
            if (address < 0 | address >= Size)
                return;
            int track = address / TrackLength;
            //The drive writes encoded bytes, so a write replaces the flux that was there.
            //From here on that track is held as cells; only unwritten tracks keep their flux.
            trackFlux[track].cells = DecodeTrack(track);
            trackFlux[track].cells[address % TrackLength] = value;
            trackFlux[track].fluxSuperseded = true;
        }

        public byte[] DecodedContents {
            get
            {
                var all = new byte[Size];
                for (int t = 0; t < Tracks; t++)
                {
                    DecodeTrack(t).CopyTo(all, t * TrackLength);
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
