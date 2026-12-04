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

        public int Size = 99200;
        public int TrackLength = 2480;
        public int Tracks = 40;
        public const int Positions = 80;   // Tracks * 2, half-step positions indexed as ScpImage table entries
        public const int CellsPerTrack = 19840;     // TrackLength * 8, one cell per encoded bit
        public const int MaxSaneRevolutionUnits = 100000000;
        public const int MaxWrappedPasses = 4;

        public int SidesPresent { get; }
        public bool TwoSidesCaptured { get; }         // the odd table entries are a second head
        public int RevolutionsPerTrack { get; }
        public bool IndexAtCaptureStart { get; }
        public string SourceFormat { get; }
        public int PositionsCaptured { get; }

        private TrackFlux[] positionFlux;

        public struct TrackFlux
        {
            public int[] fluxValues;                // spacer-folded intervals, in resolution units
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
                positionFlux[position].revolutionUnits = ResolveRevolutionUnits(capture.indexTimeUnits, capture.fluxValues);
                PositionsCaptured++;
            }
        }

        private TrackFlux[] BuildEmptyPositions()
        {
            var positions = new TrackFlux[Positions];
            for (int p = 0; p < Positions; p++)
            {
                positions[p] = new TrackFlux { fluxValues = new int[0], revolutionUnits = 0, cells = null, fluxSuperseded = false };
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

            var cells = new byte[TrackLength];
            if (flux.fluxValues.Length == 0 | flux.revolutionUnits <= 0)
            {
                positionFlux[position].cells = cells;
                return cells;
            }

            //Cell boundaries are exact fractions of the revolution, so no rounding drifts across 19840 cells.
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

            positionFlux[position].cells = cells;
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
