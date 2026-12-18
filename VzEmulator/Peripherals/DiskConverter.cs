using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VzEmulator.Peripherals
{
    //A .dsk has one place for each track and nothing between the tracks, so a flux capture
    //can only be converted when every expected sector is found where it belongs and no
    //half-step position holds data. Everything else is reported, not dropped. The geometry
    //is the medium's own: a disk formatted for eighteen sectors or reaching past forty
    //tracks converts at that shape, not the stock one - except that a capture reaching
    //past the track count the disk parameter block on the disk itself declares is read as
    //over-read, and those extra tracks are dropped unless the block says the disk is
    //wider than the stock forty.
    //The other direction, a .dsk written out as flux, always works: the encoded bytes are
    //written back out as the FM transitions a real capture holds, and the capture written here
    //is a valid one, just not a copy of a real disk - see Tech Info\Disk Image Formats.md.

    public struct SectorPlacement
    {
        public int trackNo;                 // the track the sector header declares
        public int sectorNo;                // the sector number the header declares
        public int foundOffset;             // byte offset the sector starts at, -1 when absent
        public int foundBand;               // track band that offset actually sits in
        public string status;               // present | missing | duplicate | wrong track
    }

    public struct DiskConversionReport
    {
        public bool Writable;
        public string Summary;
        public string Problems;             // what is wrong, without the refusal wording
        public int TracksExpected;
        public int TracksWithFlux;
        public int CompleteTracks;
        public int TracksDropped;           // captured tracks past the disk's declared count, dropped as over-read
        public int SectorsFound;            // sectors the medium holds, whatever their state
        public List<SectorPlacement> Placements;   // one per expected track and sector number
        public List<SectorPlacement> Unexpected;   // sectors outside the expected numbering
        public List<int> HalfStepPositions;        // positions holding data a .dsk cannot hold
        public List<int> MarkAddresses;            // bytes to mark in the disk editor
    }

    public class DiskConverter
    {
        //The one analysis behind the "Convert disk image" menu item, the flux drive's save and
        //the layout view, so none of them can disagree about what a disk holds.

        //The layout of any medium: a disk image in a drive or a decoded flux capture.
        public static DiskConversionReport Layout(IMemoryAccessor medium)
        {
            return Layout(medium, null);
        }

        public static DiskConversionReport Analyse(FluxDisk medium)
        {
            return Layout(medium, medium);
        }

        //One implementation. A flux medium is asked whether each position holds flux, which is
        //what it knows; any other medium is read by what is in its bytes.
        private static DiskConversionReport Layout(IMemoryAccessor medium, FluxDisk fluxMedium)
        {
            var placements = new List<SectorPlacement>();
            var unexpected = new List<SectorPlacement>();
            var halfStepPositions = new List<int>();
            var markAddresses = new List<int>();
            var report = new DiskConversionReport
            {
                Writable = false,
                Summary = "",
                Problems = "",
                TracksExpected = 0,
                TracksWithFlux = 0,
                CompleteTracks = 0,
                TracksDropped = 0,
                SectorsFound = 0,
                Placements = placements,
                Unexpected = unexpected,
                HalfStepPositions = halfStepPositions,
                MarkAddresses = markAddresses
            };

            //The medium is read in full first: decoding a flux track can re-shape the medium
            //- a sector above the expected count raises the sector count for the whole disk -
            //so the candidate takes its geometry after the read, not before.
            var contents = medium.GetContents(0, medium.Size);
            var candidate = NewCandidate(medium);
            candidate.SetContents(0, contents);
            //Sectors are counted by where they are, not by whether their data checksum adds up:
            //a copy-protected or half-written track still holds its sectors, and the written
            //image gets regenerated checksums anyway.
            var sectors = candidate.FindSoftSectors(true).ToList();
            var trackLength = candidate.TrackLength;
            var sectorsPerTrack = candidate.SectorsPerTrack;

            //A capture that reached past the track count the disk parameter block declares
            //over-read the disk, and those tracks are not needed: the candidate is cut down
            //to the declared count - the stock forty unless the disk says wider - so the
            //analysis, the report and the image WriteDiskImage produces all describe the
            //same, narrower disk.
            if (fluxMedium != null)
            {
                var declared = DeclaredTracks(candidate);
                var keepTracks = Math.Min(declared > StockTrackCount ? declared : StockTrackCount, candidate.Tracks);
                if (keepTracks < candidate.Tracks)
                {
                    report.TracksDropped = candidate.Tracks - keepTracks;
                    var kept = new byte[keepTracks * trackLength];
                    Array.Copy(contents, 0, kept, 0, kept.Length);
                    candidate = new Disk();
                    candidate.Reshape(keepTracks, trackLength, sectorsPerTrack);
                    candidate.SetContents(0, kept);
                }
            }

            var bandHasData = new bool[candidate.Tracks];
            for (int track = 0; track < candidate.Tracks; track++)
            {
                if (fluxMedium != null)
                {
                    bandHasData[track] = fluxMedium.HasFlux(track * 2);
                    continue;
                }
                //A band holding only gap bytes was never written to. The gaps are 0x80 and 0x00.
                for (int at = track * trackLength; at < (track + 1) * trackLength; at++)
                {
                    if (contents[at] != 0x80 && contents[at] != 0x00)
                    {
                        bandHasData[track] = true;
                        break;
                    }
                }
            }

            if (fluxMedium != null && !fluxMedium.TwoSidesCaptured)
            {
                //Data between tracks is exactly what a .dsk has no room for. A two-sided capture
                //has a second head in those positions instead, which the medium has left out.
                //A half-step past the kept tracks belongs to the over-read that was dropped,
                //not to the disk, so it is not held against the conversion.
                for (int position = 0; position < fluxMedium.Positions; position++)
                {
                    if (position % 2 != 0 && position < candidate.Tracks * 2 && fluxMedium.HasFlux(position))
                        halfStepPositions.Add(position);
                }
            }

            for (int track = 0; track < candidate.Tracks; track++)
            {
                var bandStart = track * trackLength;
                var bandEnd = bandStart + trackLength;
                var hasFlux = bandHasData[track];
                if (hasFlux)
                    report.TracksWithFlux++;

                var inBand = sectors.Where(s => s.startIndex >= bandStart && s.startIndex < bandEnd).ToList();
                var present = 0;

                for (int sectorNo = 0; sectorNo < sectorsPerTrack; sectorNo++)
                {
                    var matches = inBand.Where(s => s.sectorNo == sectorNo).ToList();
                    var placement = new SectorPlacement
                    {
                        trackNo = track,
                        sectorNo = sectorNo,
                        foundOffset = -1,
                        foundBand = track,
                        status = "missing"
                    };
                    if (matches.Count() > 1)
                    {
                        placement.status = "duplicate";
                        placement.foundOffset = matches[0].startIndex;
                        present++;
                    }
                    else if (matches.Count() == 1)
                    {
                        placement.foundOffset = matches[0].startIndex;
                        //A sector header naming a different track than the band it was read from
                        //is the sign of a mis-aligned or copy-protected track.
                        if (matches[0].trackNo != track)
                            placement.status = "wrong track";
                        else
                        {
                            placement.status = "present";
                            present++;
                        }
                    }
                    placements.Add(placement);
                }

                foreach (var stray in inBand.Where(s => s.sectorNo < 0 || s.sectorNo >= sectorsPerTrack))
                {
                    unexpected.Add(new SectorPlacement
                    {
                        trackNo = stray.trackNo,
                        sectorNo = stray.sectorNo,
                        foundOffset = stray.startIndex,
                        foundBand = track,
                        status = "unexpected sector number"
                    });
                }

                if (present == sectorsPerTrack)
                    report.CompleteTracks++;

                if (hasFlux && present < sectorsPerTrack)
                {
                    //The bytes that are not part of any sector found in this band are the data
                    //that failed to decode, which is what the disk editor should show.
                    var covered = new bool[trackLength];
                    foreach (var sector in inBand)
                    {
                        for (int at = sector.startIndex; at < sector.startIndex + sector.length && at < bandEnd; at++)
                            covered[at - bandStart] = true;
                    }
                    for (int at = 0; at < trackLength; at++)
                    {
                        if (!covered[at])
                            markAddresses.Add(bandStart + at);
                    }
                }
            }

            report.TracksExpected = candidate.Tracks;
            //The report is a value type, so the wording comes back rather than being filled in
            //the caller's copy.
            return Describe(report, bandHasData, sectorsPerTrack);
        }

        //The stock track count, and the disk parameter block a formatted disk keeps in its
        //sixteenth sector: data byte 124 holds zero for the stock count and otherwise the
        //literal number of tracks on the disk, one to eighty-three. A disk formatted wider
        //is the one case where captured tracks past the stock count are part of the disk.
        private const int StockTrackCount = 40;
        private const int DpbSectorNumber = 15;    // the sixteenth sector, numbered from zero
        private const int DpbTracksByte = 124;     // tracks per side, in the sector's data

        //How many tracks the disk itself says it has, read from the disk parameter block
        //in track 0's sixteenth sector. Zero - an unformatted or unreadable track 0, or
        //the stock setting - means the stock forty.
        internal static int DeclaredTracks(Disk probe)
        {
            foreach (var sector in probe.FindSoftSectors(true))
            {
                if (sector.trackNo == 0 && sector.sectorNo == DpbSectorNumber)
                {
                    var tracks = sector.data[DpbTracksByte];
                    return tracks == 0 ? StockTrackCount : tracks;
                }
            }
            return StockTrackCount;
        }

        //A blank disk in the shape of the medium, so copying the medium's bytes into it
        //cannot truncate a disk that outgrew the stock geometry.
        private static Disk NewCandidate(IMemoryAccessor medium)
        {
            var candidate = new Disk();
            if (medium is FluxDisk flux)
                candidate.Reshape(flux.Tracks, flux.TrackLength, flux.SectorsPerTrack);
            else if (medium is Disk disk)
                candidate.Reshape(disk.Tracks, disk.TrackLength, disk.SectorsPerTrack);
            return candidate;
        }

        //What the user is told, worked out from what was found rather than carried alongside it,
        //so the wording cannot fall out step with the placements the layout view shows.
        private static DiskConversionReport Describe(DiskConversionReport report, bool[] bandHasData, int sectorsPerTrack)
        {
            var incompleteTracks = new List<string>();
            var wrongTrackDetails = new List<string>();
            var duplicateDetails = new List<string>();

            for (int track = 0; track < report.TracksExpected; track++)
            {
                var band = report.Placements.Where(p => p.trackNo == track).ToList();
                var present = band.Count(p => p.status == "present");
                foreach (var placement in band)
                {
                    if (placement.status == "duplicate")
                    {
                        duplicateDetails.Add($"track {track} sector {placement.sectorNo}");
                        present++;
                    }
                    if (placement.status == "wrong track")
                        wrongTrackDetails.Add($"track {track} sector {placement.sectorNo} read at 0x{placement.foundOffset:X4}");
                }
                if (present < sectorsPerTrack)
                {
                    incompleteTracks.Add(bandHasData[track]
                        ? $"track {track}: {present} of {sectorsPerTrack} sectors"
                        : $"track {track}: nothing written");
                }
            }

            var halfStepDetails = new List<string>();
            foreach (var position in report.HalfStepPositions)
                halfStepDetails.Add($"position {position}, track {position / 2} half step {position % 2}");

            report.SectorsFound = report.Placements.Count(p => p.foundOffset >= 0) + report.Unexpected.Count();

            var problems = new List<string>();
            if (incompleteTracks.Count() > 0)
                problems.Add($"{incompleteTracks.Count()} of {report.TracksExpected} tracks are not complete ({Join(incompleteTracks)})");
            if (wrongTrackDetails.Count() > 0)
                problems.Add($"{wrongTrackDetails.Count()} sectors name a different track than they were read from ({Join(wrongTrackDetails)})");
            if (duplicateDetails.Count() > 0)
                problems.Add($"{duplicateDetails.Count()} sector numbers appear more than once on a track ({Join(duplicateDetails)})");
            if (report.Unexpected.Count() > 0)
                problems.Add($"{report.Unexpected.Count()} sectors have a sector number outside 0 to {sectorsPerTrack - 1}");
            if (halfStepDetails.Count() > 0)
                problems.Add($"{halfStepDetails.Count()} positions hold data between tracks, which a disk image cannot hold ({Join(halfStepDetails)})");

            report.Writable = problems.Count() == 0;
            report.Problems = Join(problems);
            if (report.Writable)
                report.Summary = $"Converted {report.CompleteTracks} tracks, {report.SectorsFound} sectors." + DroppedNote(report.TracksDropped);
            else
                report.Summary = "This disk cannot be written as a disk image: " + report.Problems + DroppedNote(report.TracksDropped);
            return report;
        }

        //The over-read the disk parameter block allows the conversion to drop, said back
        //in the summary, so the tracks that are not there are not a mystery.
        private static string DroppedNote(int tracksDropped)
        {
            return tracksDropped > 0
                ? $" {tracksDropped} captured tracks past the disk's declared count were dropped as over-read."
                : "";
        }

        //Writes the medium out as a .dsk. The caller decides whether to: Analyse says whether
        //the result would be complete, and a partial write is the user's choice, stated back.
        public static int WriteDiskImage(FluxDisk medium, string dskFileName)
        {
            //The same clamping the layout analysis applied, read from the same block on the
            //same decoded bytes, so the report that cleared this write and the image it
            //produces describe the same disk: tracks past the count the disk parameter block
            //declares are over-read, and the image does not need them.
            var contents = medium.DecodedContents;
            var probe = new Disk();
            probe.Reshape(Math.Max(1, medium.Tracks), medium.TrackLength, medium.SectorsPerTrack);
            probe.SetContents(0, contents);
            var declared = DeclaredTracks(probe);
            var tracks = Math.Min(declared > StockTrackCount ? declared : StockTrackCount, medium.Tracks);

            var candidate = new Disk();
            //The candidate takes the medium's shape before its bytes go in: DecodedContents
            //is as long as the medium is, and the stock buffer would cut the tail off.
            candidate.Reshape(tracks, medium.TrackLength, medium.SectorsPerTrack);
            candidate.SetContents(0, contents);
            //The same sector search as the layout analysis, so a medium that was described as
            //holding sectors has every one of them here.
            var sectors = candidate.FindSoftSectors(true).ToList();
            new Disk(sectors).SaveDiskImage(dskFileName);
            return sectors.Count();
        }

        public static string PartialSummary(DiskConversionReport report, int sectorsWritten)
        {
            return $"Wrote {sectorsWritten} sectors of the {report.SectorsFound} the capture holds. "
                    + $"The disk is not complete: {report.Problems}" + DroppedNote(report.TracksDropped);
        }

        //The other direction. A disk image holds encoded bytes, so the flux written here is the
        //FM encoding of them - a clock transition in every bit cell and a data transition in the
        //middle of every 1 bit - in the timing the real captures show.
        public static void WriteFluxImage(string dskFileName, string scpFileName)
        {
            //The image's own geometry decides how much flux there is: a .dsk can hold more
            //sectors a track or more tracks than the stock disk, and only its length says
            //which it is. Loading it reads the geometry off the sectors it holds.
            var source = new Disk();
            source.LoadDiskImage(File.ReadAllBytes(dskFileName));
            var image = source.GetContents(0, source.Length);

            //The table entries that hold data, and their blocks, in table order.
            var presentEntries = new List<int>();
            var blocks = new List<byte[]>();
            var lastEntry = 0;
            for (int track = 0; track < source.Tracks; track++)
            {
                var values = FluxOfTrack(image, track * source.TrackLength, source.TrackLength);
                if (values.Count() == 0)
                    continue;
                presentEntries.Add(track * 2);
                blocks.Add(TrackBlock(track * 2, values));
                lastEntry = track * 2;
            }

            var tableLength = ScpImage.TrackTableEntries * ScpImage.TrackTableEntryLength;
            var dataLength = 0;
            foreach (var block in blocks)
                dataLength += block.Length;

            var file = new byte[ScpImage.HeaderLength + tableLength + dataLength];
            file[0] = (byte)'S';
            file[1] = (byte)'C';
            file[2] = (byte)'P';
            file[3] = 0x01;                       // specification version this reader accepts
            file[4] = 0x80;                       // manufacturer and disk type byte
            file[5] = 1;                          // one revolution per track
            file[6] = 0;                          // first track
            file[7] = (byte)lastEntry;            // last position, doubled as the table indexes it
            file[8] = (byte)ScpImage.FlagIndexMode; // the capture starts at the index pulse
            file[9] = 0;                          // 16 bit flux values
            file[10] = 1;                         // side 0 only
            file[11] = 0;                         // resolution byte, (0 + 1) * 25 ns per unit, as the real captures
            //The table holds the offset of each block, so the offsets are walked in the same
            //order the blocks are written in.
            var offset = ScpImage.HeaderLength + tableLength;
            for (int at = 0; at < presentEntries.Count(); at++)
            {
                WriteUInt32LE(file, ScpImage.TrackTableStart + presentEntries[at] * ScpImage.TrackTableEntryLength, offset);
                offset += blocks[at].Length;
            }
            offset = ScpImage.HeaderLength + tableLength;
            for (int at = 0; at < blocks.Count(); at++)
            {
                Array.Copy(blocks[at], 0, file, offset, blocks[at].Length);
                offset += blocks[at].Length;
            }
            //The header checksum covers the table and the track data, which is what the reader
            //accepts with or without a footer.
            WriteUInt32LE(file, 0x0C, SumFrom(file, ScpImage.HeaderLength, file.Length));
            File.WriteAllBytes(scpFileName, file);
        }

        private static List<int> FluxOfTrack(byte[] image, int trackStart, int trackLength)
        {
            //FM as the real captures hold it: every bit cell carries a clock transition, and a
            //1 bit adds a data transition near the middle of its cell. The intervals are whole
            //numbers of resolution units, so no rounding drifts across a revolution. A band of
            //zeroes was never written to and gets no flux.
            var hasData = false;
            for (int at = trackStart; at < trackStart + trackLength && !hasData; at++)
                hasData = image[at] != 0;
            if (!hasData)
                return new List<int>();

            var values = new List<int>();
            var previous = 0L;                   // the index pulse
            for (int cell = 0; cell < trackLength * 8; cell++)
            {
                var cellStart = (long)cell * CellUnits;
                if ((image[trackStart + cell / 8] & (0x80 >> (cell & 7))) != 0)
                {
                    //A 1 bit carries its data transition before the clock that closes its cell.
                    AppendSplit(values, (int)(cellStart + DataLeadUnits - previous));
                    previous = cellStart + DataLeadUnits;
                }
                AppendSplit(values, (int)((cell + 1) * (long)CellUnits - previous));
                previous = (cell + 1) * (long)CellUnits;
            }
            //The gap back to the index closes the revolution, however long it is. The .dsk model
            //fills a track with its whole length in cells; a real revolution is longer, and the
            //rest of it is gap, exactly as on a disk that was formatted to a fixed sector count.
            AppendSplit(values, (int)(RevolutionUnits - previous));
            return values;
        }

        //A flux value is 16 bit, so a longer interval is a run of zero values, each one adding
        //a whole spacer, followed by the remainder. An interval that is an exact number of
        //spacers would be one spacer too many, so the last value is left at the largest flux
        //value and the unit taken back is carried into the next interval.
        private static int AppendSplit(List<int> values, int interval)
        {
            var carry = 0;
            while (interval > 0xFFFF)
            {
                values.Add(0);
                interval -= ScpImage.SpacerUnits;
            }
            if (interval == 0)
            {
                values.RemoveAt(values.Count() - 1);
                interval = 0xFFFF;
                carry = -1;
            }
            values.Add(interval);
            return carry;
        }

        private static byte[] TrackBlock(int entry, List<int> values)
        {
            var descriptorLength = ScpImage.RevDescriptorsMax * ScpImage.RevDescriptorLength;
            var block = new byte[ScpImage.TrackHeaderLength + descriptorLength + values.Count() * ScpImage.FluxValueLength];
            block[0] = (byte)'T';
            block[1] = (byte)'R';
            block[2] = (byte)'K';
            block[3] = (byte)entry;
            //Only the first revolution is described. The others of a real capture characterise
            //weak bits, which this drive has no way to act on.
            WriteInt32LE(block, ScpImage.RevDescriptorStart, RevolutionUnits);
            WriteInt32LE(block, ScpImage.RevDescriptorStart + 4, values.Count());
            WriteInt32LE(block, ScpImage.RevDescriptorStart + 8, ScpImage.TrackHeaderLength + descriptorLength);
            for (int at = 0; at < values.Count(); at++)
            {
                var at2 = ScpImage.TrackHeaderLength + descriptorLength + at * ScpImage.FluxValueLength;
                //Flux values are big-endian, unlike the header and the table.
                block[at2] = (byte)(values[at] >> 8);
                block[at2 + 1] = (byte)(values[at] & 0xFF);
            }
            return block;
        }

        private static void WriteUInt32LE(byte[] target, int at, int value)
        {
            target[at] = (byte)(value & 0xFF);
            target[at + 1] = (byte)((value >> 8) & 0xFF);
            target[at + 2] = (byte)((value >> 16) & 0xFF);
            target[at + 3] = (byte)((value >> 24) & 0xFF);
        }

        private static void WriteInt32LE(byte[] target, int at, int value)
        {
            WriteUInt32LE(target, at, value);
        }

        private static int SumFrom(byte[] contents, int start, int end)
        {
            var sum = 0;
            for (int at = start; at < end; at++)
            {
                sum += contents[at];
            }
            return sum;
        }

        //FM timing, taken from the real captures in TestRawDiskImages: 25 ns units, a revolution
        //of about 8.15 million units (294.5 rpm), and a bit cell of 355 units. The real halves of
        //a 1 bit are uneven - about 136 and 219 - because the halves of a cell are not equal on
        //a real disk; the decode windows allow for that. Here the two halves differ by one unit.
        private const int CellUnits = 355;               // one bit cell, as the captures' clock intervals show
        private const int DataLeadUnits = 177;           // from the clock to the data transition of a 1 bit
        private const int RevolutionUnits = 8150000;     // one revolution, 25 ns units, as the captures run

        private static string Join(IEnumerable<string> items)
        {
            var text = "";
            var first = true;
            foreach (var item in items)
            {
                if (!first)
                    text += ", ";
                text += item;
                first = false;
            }
            return text;
        }
    }
}
