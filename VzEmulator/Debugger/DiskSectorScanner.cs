using VzEmulator.Peripherals;

namespace VzEmulator.Debugger
{
    //What a sector of a loaded image looks like: whether it was ever written to, and whether
    //what is there still verifies. The drive watcher paints a sector map from this.
    public enum SectorFillState
    {
        //No record structure at all: the track was never formatted.
        Blank,
        //A valid sector header and checksum, but the data is all zeroes.
        Formatted,
        //A valid sector header and checksum, with data in it.
        Written,
        //A header or a data checksum does not verify, or data is there with no header to
        //explain it: the sector is not trustworthy.
        Damaged,
    }

    //Reads a disk image and classifies every sector of every track, the way the sector maps
    //of real disk tools do. The .dsk layout it reads is the one both Drive and FluxDisk hold
    //their media in: 40 tracks of 2480 bytes, sixteen 154-byte slots a track - seven bytes
    //of gap, the FE E7 18 C3 header with track, sector and checksum, ten bytes of gap, the
    //128 data bytes and the two-byte checksum that follows them.
    //
    //The scan is done once per image and kept until the image changes or a write lands on
    //the track, so a window redrawing thirty times a second never rescans.
    public class DiskSectorScanner
    {
        public const int TrackLength = 2480;
        public const int SectorSlotLength = 154;
        public const int SectorsPerTrack = 16;
        public const int TrackCount = 40;

        private const int HeaderAt = 7;        // FE E7 18 C3 within a slot
        private const int DataAt = 24;         // the 128 data bytes within a slot
        private const int ChecksumAt = 152;    // the two checksum bytes within a slot

        private IMemoryAccessor media;
        private bool valid;
        private readonly SectorFillState[] sectorStates = new SectorFillState[TrackCount * SectorsPerTrack];
        private readonly bool[] trackHasRecords = new bool[TrackCount];
        private readonly bool[] trackHasData = new bool[TrackCount];

        //How the slot reads: its state, and whether any of its 128 data bytes is non-zero.
        private struct SlotReading
        {
            public SectorFillState State;
            public bool HasData;
        }

        //Point the scanner at a medium and mark everything stale. A medium that is replaced
        //under the same reference - a reload of the same image - must be rescanned too, so
        //the caller says when the image changed rather than the scanner trying to notice.
        public void Scan(IMemoryAccessor medium)
        {
            media = medium;
            valid = false;
        }

        //Drop any cached reading, so the next question rescans. Used when a write lands.
        public void Invalidate()
        {
            valid = false;
        }

        public SectorFillState StateOf(int track, int slot)
        {
            EnsureScanned();
            return sectorStates[track * SectorsPerTrack + slot];
        }

        //True when any sector of the track holds data rather than only zeroes.
        public bool TrackHasData(int track)
        {
            EnsureScanned();
            return trackHasData[track];
        }

        //True when any sector of the track has a readable record structure.
        public bool TrackHasRecords(int track)
        {
            EnsureScanned();
            return trackHasRecords[track];
        }

        private void EnsureScanned()
        {
            if (valid)
                return;
            valid = true;
            if (media == null)
                return;
            for (int track = 0; track < TrackCount; track++)
                ScanTrack(track);
        }

        private void ScanTrack(int track)
        {
            trackHasRecords[track] = false;
            trackHasData[track] = false;
            for (int slot = 0; slot < SectorsPerTrack; slot++)
            {
                var reading = ScanSlot(track, slot);
                int index = track * SectorsPerTrack + slot;
                sectorStates[index] = reading.State;
                if (reading.State != SectorFillState.Blank)
                    trackHasRecords[track] = true;
                if (reading.HasData)
                    trackHasData[track] = true;
            }
        }

        private SlotReading ScanSlot(int track, int slot)
        {
            int at = track * TrackLength + slot * SectorSlotLength;
            var reading = new SlotReading { State = SectorFillState.Blank };

            //The header, when it is there at all, tells us whether the slot can be trusted
            //before the hundred-odd data bytes are read.
            bool headerFound = media[at + HeaderAt] == 0xFE
                & media[at + HeaderAt + 1] == 0xE7
                & media[at + HeaderAt + 2] == 0x18
                & media[at + HeaderAt + 3] == 0xC3;

            bool headerOk = false;
            if (headerFound)
            {
                int idamTrack = media[at + HeaderAt + 4];
                int idamSector = media[at + HeaderAt + 5];
                int idamChecksum = media[at + HeaderAt + 6];
                headerOk = idamTrack == track && idamChecksum == ((track + idamSector) & 0xFF);
            }

            int sum = 0;
            for (int i = 0; i < 128; i++)
            {
                int b = media[at + DataAt + i];
                sum += b;
                if (b != 0)
                    reading.HasData = true;
            }
            sum &= 0xFFFF;
            int storedChecksum = media[at + ChecksumAt] | (media[at + ChecksumAt + 1] << 8);
            bool dataOk = sum == storedChecksum;

            if (!headerFound)
                reading.State = reading.HasData ? SectorFillState.Damaged : SectorFillState.Blank;
            else if (!headerOk || !dataOk)
                reading.State = SectorFillState.Damaged;
            else if (reading.HasData)
                reading.State = SectorFillState.Written;
            else
                reading.State = SectorFillState.Formatted;
            return reading;
        }
    }
}