using System;
using System.Collections.Generic;
using VzEmulator.Peripherals;

namespace VzEmulator.Tests.Support
{
    // Builds synthetic sector records and slot-framed images that follow the
    // emulator's own framing, so tests can hand production code exactly what a
    // formatted disk would contain.
    internal static class DiskImageFactory
    {
        public const int RecordSize = 154;
        public const int TrackLength = 2480;
        public const int SectorsPerTrack = 16;
        public const int DataAt = 24;
        public const int DataLength = 128;

        public static readonly byte[] StandardOrder = Disk.KnownSectorOrder(SectorsPerTrack);

        public static int SlotOfSector(int sectorNo)
        {
            return Array.IndexOf(StandardOrder, (byte)sectorNo);
        }

        // Data bytes live in the 0x80..0xBF range: never zero, never a directory
        // record type, never a control character - and every sector's sum is
        // the same, so no checksum byte can pose as a CR or LF either.
        public static byte[] Pattern(int seed)
        {
            var data = new byte[DataLength];
            for (var i = 0; i < DataLength; i++)
                data[i] = (byte)(0x80 + ((seed * 16 + i) & 0x3F));
            return data;
        }

        public static int DataChecksum(byte[] data)
        {
            var sum = 0;
            for (var i = 0; i < data.Length; i++)
                sum += data[i];
            return sum & 0xFFFF;
        }

        // One complete sector record: gap 1, IDAM marker, track/sector/checksum,
        // gap 2, 128 bytes of data, and a little-endian data checksum. Null data
        // yields a formatted-but-empty record (valid header, zero data).
        public static byte[] BuildRecord(int trackNo, int sectorNo, byte[] data)
        {
            var record = new byte[RecordSize];
            for (var i = 0; i < 6; i++) record[i] = 0x80;           // gap 1
            record[6] = 0x00;
            record[7] = 0xFE; record[8] = 0xE7;                     // IDAM marker
            record[9] = 0x18; record[10] = 0xC3;
            record[11] = (byte)trackNo;
            record[12] = (byte)sectorNo;
            record[13] = (byte)((trackNo + sectorNo) & 0xFF);
            for (var i = 0; i < 5; i++) record[14 + i] = 0x80;      // gap 2
            record[19] = 0x00; record[20] = 0xC3;
            record[21] = 0x18; record[22] = 0xE7; record[23] = 0xFE;
            if (data != null)
            {
                Array.Copy(data, 0, record, DataAt, DataLength);
                var checksum = DataChecksum(data);
                record[152] = (byte)(checksum & 0xFF);
                record[153] = (byte)(checksum >> 8);
            }
            return record;
        }

        // A full slot-framed image where every track of the given count holds
        // all sixteen sectors at the standard interleave.
        public static byte[] BuildSlotImage(int trackCount)
        {
            var image = new byte[trackCount * TrackLength];
            for (var track = 0; track < trackCount; track++)
                for (var sector = 0; sector < SectorsPerTrack; sector++)
                {
                    var offset = track * TrackLength + SlotOfSector(sector) * RecordSize;
                    Array.Copy(BuildRecord(track, sector, Pattern(track * SectorsPerTrack + sector)),
                               0, image, offset, RecordSize);
                }
            return image;
        }

        // Same framing, but every sector formatted with zero data: valid headers
        // the scanner reads as "Formatted" rather than "Written".
        public static byte[] BuildFormattedSlotImage(int trackCount)
        {
            var image = new byte[trackCount * TrackLength];
            for (var track = 0; track < trackCount; track++)
                for (var sector = 0; sector < SectorsPerTrack; sector++)
                {
                    var offset = track * TrackLength + SlotOfSector(sector) * RecordSize;
                    Array.Copy(BuildRecord(track, sector, null), 0, image, offset, RecordSize);
                }
            return image;
        }

        // One record per track (sector 0 only) as a contiguous 154-byte stream:
        // the shape the CR-repair and record-stream tests need.
        public static byte[] BuildSingleSectorStream(int trackCount)
        {
            var stream = new byte[trackCount * RecordSize];
            for (var track = 0; track < trackCount; track++)
                Array.Copy(BuildRecord(track, 0, Pattern(track)), 0, stream, track * RecordSize, RecordSize);
            return stream;
        }

        // Data whose every byte but the last is a line feed: no carriage return
        // anywhere in the record, so inserting 0x0D before each 0x0A is exactly
        // reversible. The sum is 0x0516, so the checksum bytes are 0x16/0x05 -
        // never a CR or LF of their own.
        public static byte[] CrlfData()
        {
            var data = new byte[DataLength];
            for (var i = 0; i < DataLength - 1; i++) data[i] = 0x0A;
            data[DataLength - 1] = 0x20;
            return data;
        }

        // 32 records - tracks 0..31, sector 0 - with CR/LF-repairable data: the
        // shape DiskImageImport.RepairCrlfImage accepts.
        public static byte[] BuildCrlfRepairStream()
        {
            var stream = new byte[32 * RecordSize];
            for (var track = 0; track < 32; track++)
                Array.Copy(BuildRecord(track, 0, CrlfData()), 0, stream, track * RecordSize, RecordSize);
            return stream;
        }

        // The damage a text-mode copy left behind: a carriage return in front of
        // every line feed.
        public static byte[] InsertCrlf(byte[] stream)
        {
            var damaged = new List<byte>();
            foreach (var b in stream)
            {
                if (b == 0x0A) damaged.Add(0x0D);
                damaged.Add(b);
            }
            return damaged.ToArray();
        }

        // A minimal SCP capture: valid header (one revolution, one head, index
        // mode, no checksum) over an empty track table.
        public static byte[] ScpHeader(int revolutions = 1, byte flags = ScpImage.FlagIndexMode,
                                       int startTrack = 0, int endTrack = 0,
                                       int heads = 1, byte cellWidth = 0)
        {
            var capture = new byte[ScpImage.HeaderLength +
                                    ScpImage.TrackTableEntries * ScpImage.TrackTableEntryLength];
            capture[0] = (byte)'S'; capture[1] = (byte)'C'; capture[2] = (byte)'P';
            capture[3] = 1;                                       // version
            capture[4] = 0x80;                                    // disk type
            capture[5] = (byte)revolutions;
            capture[6] = (byte)startTrack;
            capture[7] = (byte)endTrack;
            capture[8] = flags;
            capture[9] = cellWidth;
            capture[10] = (byte)heads;
            capture[11] = 0;                                      // resolution unit
            // bytes 12..15 (checksum) stay zero: zero means "no checksum".
            return capture;
        }

        // An SCP whose one table entry points at a track block holding a single
        // revolution: "TRK", the track byte, the 12-byte revolution descriptor,
        // and big-endian flux values at block offset 100 (a data offset of 0
        // means "right after the descriptor").
        public static byte[] ScpWithSingleTrack(int position, int trackNo, int[] fluxValues,
                                                int indexTimeUnits = 8150000)
        {
            var block = new byte[100 + fluxValues.Length * 2];
            block[0] = (byte)'T'; block[1] = (byte)'R'; block[2] = (byte)'K';
            block[3] = (byte)trackNo;
            WriteInt32LE(block, 4, indexTimeUnits);               // descriptor: index time
            WriteInt32LE(block, 8, fluxValues.Length);            // descriptor: flux count
            // The descriptor's data offset stays 0: flux starts at descriptor + 96.
            WriteFlux(block, 100, fluxValues);

            //The table entry points just past the table, where the block sits -
            //so the file is the header and table plus room for the block.
            var blockOffset = ScpImage.HeaderLength + ScpImage.TrackTableEntries * ScpImage.TrackTableEntryLength;
            var capture = new byte[blockOffset + block.Length];
            Array.Copy(ScpHeader(revolutions: 1, startTrack: trackNo / 2, endTrack: trackNo / 2),
                       0, capture, 0, blockOffset);
            WriteInt32LE(capture, ScpImage.TrackTableStart + position * ScpImage.TrackTableEntryLength, blockOffset);
            Array.Copy(block, 0, capture, blockOffset, block.Length);
            return capture;
        }

        // An SCP whose one table entry points at a track block holding two
        // revolutions: the first revolution's flux sits at block offset 100
        // (data offset 0), the second at 110 (the descriptor says so).
        public static byte[] ScpWithTwoRevolutions(int position, int trackNo,
                                                   int[] firstRevolution, int[] secondRevolution,
                                                   int firstIndexTimeUnits, int secondIndexTimeUnits)
        {
            var block = new byte[Math.Max(110 + secondRevolution.Length * 2,
                                            100 + firstRevolution.Length * 2)];
            block[0] = (byte)'T'; block[1] = (byte)'R'; block[2] = (byte)'K';
            block[3] = (byte)trackNo;
            WriteInt32LE(block, 4, firstIndexTimeUnits);          // revolution 0 descriptor
            WriteInt32LE(block, 8, firstRevolution.Length);
            WriteInt32LE(block, 16, secondIndexTimeUnits);        // revolution 1 descriptor
            WriteInt32LE(block, 20, secondRevolution.Length);
            WriteInt32LE(block, 24, 110);                         // its flux sits at block + 110
            WriteFlux(block, 100, firstRevolution);
            WriteFlux(block, 110, secondRevolution);

            //The table entry points just past the table, where the block sits.
            var blockOffset = ScpImage.HeaderLength + ScpImage.TrackTableEntries * ScpImage.TrackTableEntryLength;
            var capture = new byte[blockOffset + block.Length];
            Array.Copy(ScpHeader(revolutions: 2, startTrack: trackNo / 2, endTrack: trackNo / 2),
                       0, capture, 0, blockOffset);
            WriteInt32LE(capture, ScpImage.TrackTableStart + position * ScpImage.TrackTableEntryLength, blockOffset);
            Array.Copy(block, 0, capture, blockOffset, block.Length);
            return capture;
        }

        private static void WriteFlux(byte[] block, int offset, int[] values)
        {
            for (var i = 0; i < values.Length; i++)
            {
                block[offset + i * 2] = (byte)(values[i] >> 8);   // flux values are big-endian
                block[offset + i * 2 + 1] = (byte)(values[i] & 0xFF);
            }
        }

        private static void WriteInt32LE(byte[] target, int offset, int value)
        {
            target[offset] = (byte)(value & 0xFF);
            target[offset + 1] = (byte)((value >> 8) & 0xFF);
            target[offset + 2] = (byte)((value >> 16) & 0xFF);
            target[offset + 3] = (byte)((value >> 24) & 0xFF);
        }
    }
}