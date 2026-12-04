using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VzEmulator.Peripherals
{
    //A .dsk has one place for each of 40 tracks of 16 sectors and nothing between the tracks,
    //so a flux capture can only be converted when every expected sector is found where it
    //belongs and no half-step position holds data. Everything else is reported, not dropped.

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
        public int TracksExpected;
        public int TracksWithFlux;
        public int CompleteTracks;
        public List<SectorPlacement> Placements;   // one per expected track and sector number
        public List<SectorPlacement> Unexpected;   // sectors outside the expected numbering
        public List<int> HalfStepPositions;        // positions holding data a .dsk cannot hold
        public List<int> MarkAddresses;            // bytes to mark in the disk editor
    }

    public class DiskConverter
    {
        //The one analysis behind both the "Convert disk image" menu item and the flux drive's
        //save, so the two cannot disagree about what may be written.

        public static DiskConversionReport Analyse(FluxDisk medium)
        {
            var placements = new List<SectorPlacement>();
            var unexpected = new List<SectorPlacement>();
            var halfStepPositions = new List<int>();
            var markAddresses = new List<int>();
            var report = new DiskConversionReport
            {
                Writable = false,
                Summary = "",
                TracksExpected = 0,
                TracksWithFlux = 0,
                CompleteTracks = 0,
                Placements = placements,
                Unexpected = unexpected,
                HalfStepPositions = halfStepPositions,
                MarkAddresses = markAddresses
            };

            //Sectors are counted by where they are, not by whether their data checksum adds up:
            //a copy-protected or half-written track still holds its sectors, and the written
            //image gets regenerated checksums anyway.
            var candidate = new Disk();
            candidate.SetContents(0, medium.DecodedContents);
            var sectors = candidate.FindSoftSectors(true).ToList();
            var trackLength = candidate.TrackLength;
            var sectorsPerTrack = Disk.SectorsPerTrack;
            var sectorLength = trackLength / sectorsPerTrack;

            //Data between tracks is exactly what a .dsk has no room for.
            for (int position = 0; position < FluxDisk.Positions; position++)
            {
                if (position % 2 != 0 && medium.HasFlux(position))
                    halfStepPositions.Add(position);
            }

            var incompleteTracks = new List<string>();
            var wrongTrackDetails = new List<string>();
            var duplicateDetails = new List<string>();
            var unexpectedDetails = new List<string>();

            for (int track = 0; track < candidate.Tracks; track++)
            {
                var bandStart = track * trackLength;
                var bandEnd = bandStart + trackLength;
                var hasFlux = medium.HasFlux(track * 2);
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
                        duplicateDetails.Add($"track {track} sector {sectorNo}");
                        present++;
                    }
                    else if (matches.Count() == 1)
                    {
                        placement.foundOffset = matches[0].startIndex;
                        //A sector header naming a different track than the band it was read from
                        //is the sign of a mis-aligned or copy-protected track.
                        if (matches[0].trackNo != track)
                        {
                            placement.status = "wrong track";
                            wrongTrackDetails.Add($"track {track} sector {sectorNo} read at 0x{placement.foundOffset:X4}");
                        }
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
                    unexpectedDetails.Add($"track {stray.trackNo} sector {stray.sectorNo} read at 0x{stray.startIndex:X4}");
                }

                if (present == sectorsPerTrack)
                    report.CompleteTracks++;
                else
                {
                    incompleteTracks.Add(hasFlux
                        ? $"track {track}: {present} of {sectorsPerTrack} sectors"
                        : $"track {track}: nothing written");
                }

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
            report.Writable = incompleteTracks.Count() == 0
                                && wrongTrackDetails.Count() == 0
                                && duplicateDetails.Count() == 0
                                && unexpected.Count() == 0
                                && halfStepPositions.Count() == 0;

            if (report.Writable)
            {
                report.Summary = $"Converted {report.CompleteTracks} tracks, {placements.Count()} sectors.";
                return report;
            }

            var problems = new List<string>();
            if (incompleteTracks.Count() > 0)
                problems.Add($"{incompleteTracks.Count()} of {report.TracksExpected} tracks are not complete ({Join(incompleteTracks)})");
            if (wrongTrackDetails.Count() > 0)
                problems.Add($"{wrongTrackDetails.Count()} sectors name a different track than they were read from ({Join(wrongTrackDetails)})");
            if (duplicateDetails.Count() > 0)
                problems.Add($"{duplicateDetails.Count()} sector numbers appear more than once on a track ({Join(duplicateDetails)})");
            if (unexpectedDetails.Count() > 0)
                problems.Add($"{unexpectedDetails.Count()} sectors have a sector number outside 0 to {sectorsPerTrack - 1} ({Join(unexpectedDetails)})");
            if (halfStepPositions.Count() > 0)
            {
                var halfStepDetails = new List<string>();
                foreach (var position in halfStepPositions)
                    halfStepDetails.Add($"position {position}, track {position / 2} half step {position % 2}");
                problems.Add($"{halfStepPositions.Count()} positions hold data between tracks, which a disk image cannot hold ({Join(halfStepDetails)})");
            }

            report.Summary = "Cannot convert this flux image to a disk image: " + Join(problems);
            return report;
        }

        //Writes the medium out as a .dsk. The caller checks Analyse first: the report is what
        //the user is shown when the conversion cannot be done, and the medium is what the
        //disk editor shows, so neither is read twice here.
        public static void WriteDiskImage(FluxDisk medium, string dskFileName)
        {
            //A disk image is the standard layout, so the sectors found are written back through
            //the same writer the reformat uses: regenerated headers and checksums.
            var candidate = new Disk();
            candidate.SetContents(0, medium.DecodedContents);
            //The same sector search as Analyse, so a medium Analyse called writable always has
            //every sector it was counted here.
            new Disk(candidate.FindSoftSectors(true)).SaveDiskImage(dskFileName);
        }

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
