using System;
using System.Collections.Generic;
using System.Linq;
using VzEmulator.Debugger;

namespace VzEmulator.Peripherals
{
    //What a disk image validator checks and reports before an image is mounted. The
    //loader learns geometry from the data (Disk.ApplyDetectedGeometry) and scans for
    //soft sectors (Disk.FindSoftSectors), and a damaged image therefore mounts
    //half-emptied and then fails somewhere deep inside a load with a cryptic ROM
    //error. The validator reads the same bytes the loader will, against the format
    //rules the docs state, and tells the user what is wrong before the mount instead
    //of after it.
    //
    //The rules it encodes separate "actually broken" from "unusual but valid": wide
    //geometry (up to 43 tracks and 18 sectors, the parameter block's ceiling 24)
    //warns or informs instead of erroring, a reordered interleave is information
    //only, a partially formatted track is valid, and the tolerance windows (gap
    //lengths, gap2 offsets, header positions) are the rule rather than findings -
    //the same windows DiskSectorScanner reads at.
    //
    //A .dsk is read as it stands; a .scp is parsed, decoded and read from what the
    //decode produces. Neither path touches the file: repair returns rebuilt bytes
    //the caller may mount in memory, and never writes over the original.
    //
    //Recovery mode is what repair does for a .dsk that is too damaged to mount as
    //it stands: instead of trusting the geometry the records happen to sit in, it
    //sweeps the whole file for records that verify, and rebuilds the sectors they
    //name into a clean image - wherever they sit, in their slots or not - with
    //every slot nothing survived in written as a formatted-but-empty sector. The
    //report carries what was found so the user can choose before the rebuild.
    public enum DiskFindingSeverity
    {
        Informational,
        Warning,
        Error,
    }

    public enum DiskFindingKind
    {
        //A track byte or a band a record cannot belong to: past the widest disk, or
        //a header naming a different track than the band it sits in.
        TrackOutOfRange,
        //A hole in a formatted track: a slot between two occupied ones holds no record.
        MissingIdam,
        //The same sector number twice on one band.
        DuplicateSectorId,
        //An IDAM checksum that does not match track + sector.
        IdamChecksumFail,
        //A placed record whose data does not verify - the record the loader drops and
        //the source of the cryptic ROM errors a damaged image produces. Includes a
        //header whose data block cannot be read at all.
        DataChecksumFail,
        //A header with nowhere to go: a valid sector number beyond the track, a valid
        //header in the gap between slots, or one past the end of the disk.
        UnplaceableSector,
        //The image ends mid-track.
        TruncatedImage,
        //The image ends exactly where its last complete sector record ends: only
        //the formatter's trailing gap is missing. Nothing is lost - the mount pads
        //the image out to its full size - so this is a note, not an error.
        MissingTrailingGap,
        //A text-mode transfer left a CR before every LF (DiskImageImport's damage).
        CrDamageDetected,
        //17 to 24 sectors a track, or 41 to 43 tracks: wider than stock, but a real
        //geometry the format allows.
        WideTrackGeometry,
        //A permutation of the sector numbers that is not the order this app writes with.
        NonStandardInterleave,
        //Track 0 sector 15's parameter block confirms the image's track count.
        DpbConfirmsWidth,
        //Tracks present past the count the parameter block declares: over-read, droppable.
        OverReadTracks,
        //The .scp header itself: rejected by the parser, or a track range the table
        //cannot cover.
        ScpHeaderRejected,
        //The .scp header checksum does not match the file.
        ScpChecksumFail,
        //A table entry ScpImage silently gave up on: past the end of the file, or no
        //TRK magic where the table points.
        ScpTableEntryInvalid,
        //A sector the .scp decode could not recover, or a band that decoded to nothing.
        ScpSectorUnrecovered,
        //Positions between tracks holding data a .dsk has no slot for.
        ScpHalfStepData,
        //What recovery mode can do: one row per track that still holds sectors a
        //rebuild could carry. The totals are in the summary line; these rows name
        //the sectors.
        RecoverableSectors,
    }

    //One sector recovery mode could rebuild: what the sweep verified, and where
    //it sits relative to its own slot.
    public class RecoverableSector
    {
        public int TrackNo;
        public int SectorNo;
        public long Offset;      // offset of the record's FE sync byte
        public bool InSlot;      // sits in one of its track's sector slots
    }

    public class DiskFinding
    {
        public DiskFindingKind Kind;
        public DiskFindingSeverity Severity;
        public int TrackNo;
        public int SectorNo;
        public long Offset;
        public string Detail;
    }

    public class DiskValidationReport
    {
        public string Format = "dsk";
        public int Tracks;
        public int SectorsPerTrack;
        public int TrackLength;
        public List<DiskFinding> Findings = new List<DiskFinding>();
        //The sectors recovery mode could rebuild, deduped by track + sector.
        //Filled only when the image is damaged - a clean image needs no recovery.
        public List<RecoverableSector> RecoverableSectors = new List<RecoverableSector>();
        public string Summary;
        public bool RepairAvailable;

        public bool HasErrors
        {
            get { return Findings.Any(f => f.Severity == DiskFindingSeverity.Error); }
        }

        public DiskFindingSeverity WorstSeverity
        {
            get
            {
                var worst = DiskFindingSeverity.Informational;
                foreach (var f in Findings)
                    if (f.Severity > worst)
                        worst = f.Severity;
                return worst;
            }
        }
    }

    public static class DiskImageValidator
    {
        //The widest disk the format rules allow: 43 tracks by the Tech Info, and the
        //parameter block's ceiling on sectors a track - the same ceiling FluxDisk
        //decodes at.
        const int MaxTrackBytes = 43;
        const int MaxSectorsPerTrack = FluxDisk.MaxSectorsPerTrack;

        //The tolerance windows a record's structure may sit at, matching
        //DiskSectorScanner's: a header within this many bytes of the stock spot in its
        //slot, and the gap2 marker starting up to GapBefore bytes before and GapAfter
        //bytes after the stock spot relative to the header.
        const int SlotLength = 154;
        const int HeaderWindow = 4;
        const int GapBefore = 4;
        const int GapAfter = 16;

        //The track length a track's worth of records implies when nothing else says:
        //one sector plus the formatter's trailing gap. The upper bound keeps a wild
        //first-sector offset from inventing a geometry the rest of the checks cannot
        //mean anything with.
        const int MinTrackLength = SlotLength + 16;
        const int MaxTrackLength = MaxSectorsPerTrack * SlotLength + 64;

        //What one FE E7 18 C3 marker parses to. Geometry is derived after the sweep,
        //so a record carries what it says about itself and nothing else.
        struct SweepRecord
        {
            public int Offset;           // offset of the FE sync byte
            public int TrackNo;          // the track byte the header names
            public int SectorNo;         // the sector byte the header names
            public bool IdChecksumOk;    // (track + sector) & 0xFF matches the checksum byte
            public bool Gap2Found;       // a gap2 marker sits in the tolerated window
            public bool DataVerifies;    // the 128 data bytes and their checksum verify
            public int DataAt;           // offset of the 128 data bytes, -1 when none

            public bool Clean
            {
                get { return IdChecksumOk && Gap2Found && DataVerifies; }
            }
        }

        public static DiskValidationReport Validate(byte[] fileContents, string fileName)
        {
            var report = new DiskValidationReport();
            try
            {
                if (fileContents == null || fileContents.Length == 0)
                {
                    report.Findings.Add(Finding(DiskFindingKind.TruncatedImage, DiskFindingSeverity.Error, -1, -1, 0, "the file is empty"));
                    report.Summary = "No content to validate: the file is empty";
                    return report;
                }
                if (ScpImage.IsScpFormat(fileContents))
                    ValidateScp(fileContents, report);
                else
                    ValidateDsk(fileContents, report);
            }
            catch (Exception ex)
            {
                //A validator that throws is worse than one that stays quiet: the mount
                //proceeds and the summary carries the note instead.
                if (report.Summary == null)
                    report.Summary = "Validation could not complete: " + ex.Message;
            }
            return report;
        }

        //Rebuilt bytes for the mount to use instead of the file: the standard image
        //the records that parse and verify cleanly describe. Null when nothing
        //verifies, so the caller knows there is nothing to offer. The original file
        //is never written to; the caller mounts the result in memory.
        public static byte[] Repair(byte[] fileContents, string fileName)
        {
            try
            {
                return RepairCore(fileContents);
            }
            catch
            {
                return null;
            }
        }

        //---- the .dsk path ----

        static void ValidateDsk(byte[] fileContents, DiskValidationReport report)
        {
            report.Format = "dsk";

            //A text-mode transfer that ran the file's CRLFs through an editor left a
            //CR before every LF. The stream after removing those is what the disk
            //actually holds, so that is what gets validated.
            var crCount = DiskImageImport.DetectCrlfInsertions(fileContents);
            var stream = fileContents;
            if (crCount.HasValue)
            {
                report.Findings.Add(Finding(DiskFindingKind.CrDamageDetected, DiskFindingSeverity.Warning, -1, -1, 0,
                    $"a text-mode transfer inserted {crCount.Value} CR bytes; the image is validated as the repaired stream"));
                int removed;
                var repaired = DiskImageImport.RemoveCrlfInsertions(fileContents, out removed);
                if (repaired != null)
                    stream = repaired;
            }

            var records = Sweep(stream);
            var clean = records.Where(r => r.Clean).ToList();

            int tracks, sectorsPerTrack, trackLength;
            DeriveGeometry(clean, stream.Length, out tracks, out sectorsPerTrack, out trackLength);
            report.Tracks = tracks;
            report.SectorsPerTrack = sectorsPerTrack;
            report.TrackLength = trackLength;

            ClassifyDsk(records, tracks, sectorsPerTrack, trackLength, stream.Length, report.Findings);
            CrossCheckWithLayout(stream, tracks, sectorsPerTrack, trackLength, report.Findings);
            CheckGeometryNotes(stream, tracks, sectorsPerTrack, trackLength, report);
            CheckInterleave(clean, sectorsPerTrack, trackLength, report.Findings);

            if (records.Count == 0)
                report.Findings.Add(Finding(DiskFindingKind.MissingIdam, DiskFindingSeverity.Warning, -1, -1, 0,
                    "no sector record structure was found anywhere in the image"));
            else if (tracks == 0)
                report.Findings.Add(Finding(DiskFindingKind.TruncatedImage, DiskFindingSeverity.Error, -1, -1, 0,
                    "the image is shorter than one track"));
            else if (stream.Length % trackLength != 0)
            {
                //A track is its slots plus the formatter's trailing gap, so an image
                //ending inside that last gap holds every complete record the format
                //allows: the writer that produced these images simply stopped after
                //the final sector. Nothing is missing but filler, the mount pads the
                //gap out, and the note says so instead of refusing the image.
                int intoTrack = stream.Length % trackLength;
                int trailingGap = trackLength - sectorsPerTrack * SlotLength;
                if (trailingGap > 0 && trackLength - intoTrack <= trailingGap)
                    report.Findings.Add(Finding(DiskFindingKind.MissingTrailingGap, DiskFindingSeverity.Informational, -1, -1, stream.Length,
                        $"the image ends {trackLength - intoTrack} bytes short of a full track - only the formatter gap after the last sector record is missing; every sector is intact and the mount pads it to full size"));
                else
                    report.Findings.Add(Finding(DiskFindingKind.TruncatedImage, DiskFindingSeverity.Error, -1, -1, stream.Length,
                        $"the image ends {intoTrack} bytes into track {stream.Length / trackLength}"));
            }

            //Recovery mode: the sectors a rebuild could carry, however scattered.
            //They are reported only when the image is damaged - a clean image
            //mounts as it stands and needs no offer.
            var recoverable = FindRecoverable(clean, sectorsPerTrack, trackLength);
            if (report.Findings.Any(f => f.Severity >= DiskFindingSeverity.Warning))
            {
                report.RecoverableSectors = recoverable;
                AddRecoveryFindings(report, recoverable);
            }

            report.RepairAvailable = crCount.HasValue || recoverable.Count > 0;
            report.Summary = BuildSummary(report, clean.Count);
        }

        //The recovery sweep's answer: the clean records, deduped by track + sector
        //so a damaged duplicate cannot shadow a readable one (the first copy in
        //file order claims the sector), filtered to what the format can hold.
        //Placement is recorded, not enforced - a record outside any slot is
        //recoverable, it just lands in its proper slot in the rebuild.
        static List<RecoverableSector> FindRecoverable(List<SweepRecord> clean, int sectorsPerTrack, int trackLength)
        {
            var bySector = new Dictionary<int, RecoverableSector>();
            foreach (var r in clean.OrderBy(r => r.Offset))
            {
                if (r.TrackNo > MaxTrackBytes || r.SectorNo > MaxSectorsPerTrack)
                    continue;
                int key = r.TrackNo * 256 + r.SectorNo;
                if (bySector.ContainsKey(key))
                    continue;
                int band = r.Offset / trackLength;
                bool inSlot = band == r.TrackNo &&
                    SlotOfOffset(r.Offset - band * trackLength, sectorsPerTrack) >= 0;
                bySector[key] = new RecoverableSector
                {
                    TrackNo = r.TrackNo,
                    SectorNo = r.SectorNo,
                    Offset = r.Offset,
                    InSlot = inSlot,
                };
            }
            return bySector.Values.ToList();
        }

        //The recovery verdict in the findings list, so the dialog shows what the
        //user can get out of the file: per track, the sector numbers a rebuild
        //would carry, and how many of them sit outside their slots today. One
        //warning when nothing verifies - the button still offers a rebuild only
        //when something does, so the note says why it is empty.
        //Called only when the image is damaged - the caller gates on it.
        static void AddRecoveryFindings(DiskValidationReport report, List<RecoverableSector> recoverable)
        {
            if (recoverable.Count == 0)
            {
                report.Findings.Add(Finding(DiskFindingKind.RecoverableSectors, DiskFindingSeverity.Warning, -1, -1, 0,
                    "recovery mode found no sector that verifies cleanly, so a rebuild would hold nothing"));
                return;
            }

            foreach (var track in recoverable.GroupBy(r => r.TrackNo).OrderBy(g => g.Key))
            {
                var sectors = track.OrderBy(r => r.SectorNo).ToList();
                int outside = sectors.Count(r => !r.InSlot);
                report.Findings.Add(Finding(DiskFindingKind.RecoverableSectors, DiskFindingSeverity.Informational, track.Key, -1, 0,
                    $"recovery mode can rebuild track {track.Key} from {sectors.Count} verified " +
                    $"sectors: {string.Join(", ", sectors.Select(r => r.SectorNo.ToString()))}" +
                    (outside > 0 ? $" - {outside} sit outside their slots today" : "")));
            }
        }

        //One pass collecting every FE E7 18 C3 marker, the way FindSoftSectors reads
        //them: a record with a valid ID and a gap2 in its window occupies the whole
        //record, and the scan moves on past it; anything else moves one byte. The
        //data checksum uses the sum-and-mask idiom, not the modulo one the hot path
        //carries - in principle wrong there, and there is no reason to copy it here.
        static List<SweepRecord> Sweep(byte[] image)
        {
            var records = new List<SweepRecord>();
            int at = 0;
            //A record needs seven header bytes to be read at all; every deeper read
            //is guarded where it happens. Stopping a record short of the last slots
            //would lose it to recovery - and an image missing only the formatter's
            //trailing bytes holds a complete final record - so the scan reaches the
            //last header in the file.
            while (at + 7 <= image.Length)
            {
                if (image[at] != 0xFE || image[at + 1] != 0xE7 || image[at + 2] != 0x18 || image[at + 3] != 0xC3)
                {
                    at++;
                    continue;
                }
                var record = new SweepRecord
                {
                    Offset = at,
                    TrackNo = image[at + 4],
                    SectorNo = image[at + 5],
                    IdChecksumOk = (byte)((image[at + 4] + image[at + 5]) & 0xFF) == image[at + 6],
                    DataAt = -1,
                };
                //The gap2 search window DiskSectorScanner tolerates, relative to the
                //header: from 3 bytes ahead to 23 bytes ahead of the FE. The first
                //candidate whose data verifies wins; otherwise the first candidate
                //merely occupies the slot.
                for (int d = 7 - GapBefore; d <= 7 + GapAfter; d++)
                {
                    int marker = at + d;
                    if (!Gap2At(image, marker))
                        continue;
                    int dataAt = marker + 10;
                    if (dataAt + 130 <= image.Length && DataChecksumMatches(image, dataAt))
                    {
                        record.Gap2Found = true;
                        record.DataAt = dataAt;
                        record.DataVerifies = true;
                        break;
                    }
                    if (!record.Gap2Found)
                    {
                        record.Gap2Found = true;
                        record.DataAt = dataAt + 130 <= image.Length ? dataAt : -1;
                    }
                }
                records.Add(record);

                if (record.IdChecksumOk && record.Gap2Found)
                    at += record.DataAt >= 0 ? record.DataAt + 130 - record.Offset : 24;
                else
                    at++;
            }
            return records;
        }

        static bool Gap2At(byte[] image, int at)
        {
            if (at < 0 || at + 10 > image.Length)
                return false;
            return image[at] == 0x80 && image[at + 1] == 0x80 && image[at + 2] == 0x80
                && image[at + 3] == 0x80 && image[at + 4] == 0x80 && image[at + 5] == 0x00
                && image[at + 6] == 0xC3 && image[at + 7] == 0x18 && image[at + 8] == 0xE7
                && image[at + 9] == 0xFE;
        }

        static bool DataChecksumMatches(byte[] image, int at)
        {
            int sum = 0;
            for (int i = 0; i < 128; i++)
                sum += image[at + i];
            sum &= 0xFFFF;
            return sum == (image[at + 128] | (image[at + 129] << 8));
        }

        //The geometry the loader would learn from the same bytes: the fullest track
        //says how many sectors a track holds, the highest track says how many there
        //are, the first track-1 record says how long a track is. Mirrors
        //ApplyDetectedGeometry, with sanity bounds the loader does not need but a
        //validator reporting on damaged data does.
        static void DeriveGeometry(List<SweepRecord> clean, int imageLength, out int tracks, out int sectorsPerTrack, out int trackLength)
        {
            tracks = 40;
            sectorsPerTrack = 16;
            trackLength = 2480;
            if (clean.Count == 0)
                return;

            var perTrack = clean.GroupBy(r => r.TrackNo).ToList();
            sectorsPerTrack = perTrack.Max(g => g.Count());
            tracks = Math.Max(40, perTrack.Max(g => g.Key) + 1);

            //The first record on track 1 begins one whole track in - measured from its
            //GAP1, which starts seven bytes before the header's FE.
            var firstOnTrack1 = clean.Where(r => r.TrackNo == 1).OrderBy(r => r.Offset).FirstOrDefault();
            trackLength = firstOnTrack1.Offset > 7 ? firstOnTrack1.Offset - 7 : sectorsPerTrack * SlotLength + 16;
            if (trackLength < MinTrackLength || trackLength > MaxTrackLength)
                trackLength = sectorsPerTrack * SlotLength + 16;

            if (tracks * trackLength > imageLength)
            {
                //A track is its slots plus the formatter's trailing gap, so an
                //image ending inside that last gap still holds a whole final band
                //of records: keep the full track count and let the truncation note
                //explain the missing filler. A shorter shortfall really does end
                //mid-record, and the band there is clamped away as always.
                int trailingGap = trackLength - sectorsPerTrack * SlotLength;
                bool endsInGap = trailingGap > 0 && trackLength - imageLength % trackLength <= trailingGap;
                tracks = endsInGap ? tracks : imageLength / trackLength;
            }
        }

        static void ClassifyDsk(List<SweepRecord> records, int tracks, int sectorsPerTrack, int trackLength,
            int imageLength, List<DiskFinding> findings)
        {
            //Which slots on each band hold a record with a readable ID: the map the
            //hole check and the slot-window tests read.
            var occupied = new Dictionary<int, HashSet<int>>();
            foreach (var r in records)
            {
                //A record whose ID checksum failed but whose structure stands still
                //occupies its slot: it is a damaged sector, not an empty one.
                if (!r.IdChecksumOk && !r.Gap2Found)
                    continue;
                int band = r.Offset / trackLength;
                if (band < 0 || band >= tracks)
                    continue;
                int slot = SlotOfOffset(r.Offset - band * trackLength, sectorsPerTrack);
                if (slot < 0)
                    continue;
                if (!occupied.ContainsKey(band))
                    occupied[band] = new HashSet<int>();
                occupied[band].Add(slot);
            }

            foreach (var r in records)
            {
                int band = r.Offset / trackLength;
                bool inSlot = band >= 0 && band < tracks &&
                    SlotOfOffset(r.Offset - band * trackLength, sectorsPerTrack) >= 0;

                if (!r.IdChecksumOk)
                {
                    //A header that fails its own checksum cannot be trusted, so the
                    //record is only reported when it is nonetheless readable, or when
                    //it sits where a sector of a formatted band belongs - otherwise it
                    //is probably random bytes and is skipped as noise.
                    bool formattedBand = occupied.ContainsKey(band);
                    if (r.DataVerifies || (inSlot && formattedBand))
                        findings.Add(Finding(DiskFindingKind.IdamChecksumFail, DiskFindingSeverity.Error, r.TrackNo, r.SectorNo, r.Offset,
                            $"the IDAM checksum does not match track {r.TrackNo} sector {r.SectorNo}"));
                    continue;
                }

                if (r.TrackNo > MaxTrackBytes)
                    findings.Add(Finding(DiskFindingKind.TrackOutOfRange, DiskFindingSeverity.Error, r.TrackNo, r.SectorNo, r.Offset,
                        $"track byte {r.TrackNo} is past the widest disk the format allows ({MaxTrackBytes} tracks)"));
                if (r.SectorNo >= sectorsPerTrack)
                    findings.Add(Finding(DiskFindingKind.UnplaceableSector, DiskFindingSeverity.Error, r.TrackNo, r.SectorNo, r.Offset,
                        $"sector {r.SectorNo} is past the {sectorsPerTrack}-sector track this image uses"));
                if (band >= tracks)
                {
                    //The track count was clamped to the file's length, so a record
                    //of the truncated tail band sits past the derived end of the
                    //disk - but the truncation finding says exactly what happened
                    //to it, and flagging every one of its sectors as unplaceable on
                    //top would only bury that message.
                    if (imageLength % trackLength != 0 && r.Offset + 159 <= imageLength)
                        continue;
                    findings.Add(Finding(DiskFindingKind.UnplaceableSector, DiskFindingSeverity.Error, r.TrackNo, r.SectorNo, r.Offset,
                        $"the record sits past the end of the disk ({tracks} tracks)"));
                    continue;
                }
                if (band != r.TrackNo)
                {
                    findings.Add(Finding(DiskFindingKind.TrackOutOfRange, DiskFindingSeverity.Error, band, r.SectorNo, r.Offset,
                        $"the header names track {r.TrackNo} but sits in band {band}"));
                    continue;
                }

                //The header names the band it sits in. Now the data.
                if (r.Gap2Found && r.DataVerifies)
                {
                    if (!inSlot)
                        findings.Add(Finding(DiskFindingKind.UnplaceableSector, DiskFindingSeverity.Error, r.TrackNo, r.SectorNo, r.Offset,
                            "a valid sector sits where no sector slot is"));
                }
                else if (r.Gap2Found)
                    findings.Add(Finding(DiskFindingKind.DataChecksumFail, DiskFindingSeverity.Error, r.TrackNo, r.SectorNo, r.Offset,
                        "the data checksum does not match the 128 bytes that follow it"));
                else if (inSlot)
                    findings.Add(Finding(DiskFindingKind.DataChecksumFail, DiskFindingSeverity.Error, r.TrackNo, r.SectorNo, r.Offset,
                        "no GAP2 and data block can be read where the slot's data should be"));
                else
                    findings.Add(Finding(DiskFindingKind.UnplaceableSector, DiskFindingSeverity.Error, r.TrackNo, r.SectorNo, r.Offset,
                        "a valid header sits where no sector slot is"));
            }

            //Holes: an unoccupied slot between two occupied ones on a band that holds
            //at least one record. Slots trailing the occupied ones are valid partial
            //formatting and are not reported.
            foreach (var entry in occupied)
            {
                var slots = entry.Value.OrderBy(s => s).ToList();
                for (int slot = slots[0]; slot <= slots[slots.Count - 1]; slot++)
                {
                    if (entry.Value.Contains(slot))
                        continue;
                    findings.Add(Finding(DiskFindingKind.MissingIdam, DiskFindingSeverity.Warning, entry.Key, -1, entry.Key * trackLength + slot * SlotLength,
                        $"no sector record in slot {slot}, between formatted sectors"));
                }
            }

            //Duplicates: the same sector number twice on one band.
            foreach (var group in records.Where(r => r.IdChecksumOk).GroupBy(r => new { Band = r.Offset / trackLength, r.SectorNo }))
            {
                if (group.Count() <= 1)
                    continue;
                foreach (var extra in group.OrderBy(r => r.Offset).Skip(1))
                    findings.Add(Finding(DiskFindingKind.DuplicateSectorId, DiskFindingSeverity.Error, extra.TrackNo, extra.SectorNo, extra.Offset,
                        $"sector {extra.SectorNo} appears more than once on band {group.Key.Band}"));
            }
        }

        //The second opinion: the placement analysis the disk layout view runs, on the
        //same bytes at the same geometry. Its duplicate / wrong track placements and
        //its unexpected-number list feed the same finding kinds as the sweep, deduped
        //by kind, track and sector, so the two passes cannot disagree.
        static void CrossCheckWithLayout(byte[] stream, int tracks, int sectorsPerTrack, int trackLength, List<DiskFinding> findings)
        {
            try
            {
                var probe = BuildProbe(stream, tracks, sectorsPerTrack, trackLength);
                var conversion = DiskConverter.Layout(probe);
                foreach (var p in conversion.Placements)
                {
                    if (p.status == "duplicate")
                        AddIfNew(findings, DiskFindingKind.DuplicateSectorId, p.trackNo, p.sectorNo, p.foundOffset,
                            $"sector {p.sectorNo} appears more than once on band {p.trackNo}");
                    else if (p.status == "wrong track")
                        AddIfNew(findings, DiskFindingKind.TrackOutOfRange, p.trackNo, p.sectorNo, p.foundOffset,
                            $"the header names a different track than band {p.trackNo}");
                }
                foreach (var p in conversion.Unexpected)
                    AddIfNew(findings, DiskFindingKind.UnplaceableSector, p.trackNo, p.sectorNo, p.foundOffset,
                        $"sector {p.sectorNo} is past the {sectorsPerTrack}-sector track this image uses");
            }
            catch
            {
                //The cross-check is a second opinion; its absence never fails a mount.
            }
        }

        //The "unusual but valid" notes: geometry wider than stock, the parameter
        //block confirming it or over-reading past it, and a reordered interleave.
        static void CheckGeometryNotes(byte[] stream, int tracks, int sectorsPerTrack, int trackLength, DiskValidationReport report)
        {
            if (tracks == 0)
                return;

            if ((sectorsPerTrack > 16 && sectorsPerTrack <= MaxSectorsPerTrack) || (tracks > 40 && tracks <= MaxTrackBytes))
                report.Findings.Add(Finding(DiskFindingKind.WideTrackGeometry, DiskFindingSeverity.Warning, -1, -1, 0,
                    $"{tracks} tracks × {sectorsPerTrack} sectors a track is wider than the stock 40 × 16 disk"));

            var declared = DiskConverter.DeclaredTracks(BuildProbe(stream, tracks, sectorsPerTrack, trackLength));
            if (declared < 1 || declared > 83)
                declared = 40;   //a parameter block past its own ceiling is not a statement
            if (declared != 40 && declared == tracks)
                report.Findings.Add(Finding(DiskFindingKind.DpbConfirmsWidth, DiskFindingSeverity.Informational, -1, -1, 0,
                    $"the parameter block on track 0 declares {declared} tracks, confirming the image's width"));
            int declaredFloor = declared > 40 ? declared : 40;
            if (tracks > declaredFloor)
                report.Findings.Add(Finding(DiskFindingKind.OverReadTracks, DiskFindingSeverity.Warning, declaredFloor, -1, 0,
                    $"{tracks - declaredFloor} tracks sit past the {declaredFloor} the parameter block (or the stock format) allows; they are over-read"));
        }

        //The interleave the loader would learn, checked against the order this app
        //writes with: a permutation of the sector numbers is valid, just not stock.
        static void CheckInterleave(List<SweepRecord> clean, int sectorsPerTrack, int trackLength, List<DiskFinding> findings)
        {
            if (clean.Count == 0)
                return;
            var fullest = clean.GroupBy(r => r.TrackNo).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First();
            if (fullest.Count() != sectorsPerTrack)
                return;
            var bySlot = new int[sectorsPerTrack];
            for (int i = 0; i < sectorsPerTrack; i++)
                bySlot[i] = -1;
            foreach (var r in fullest.OrderBy(r => r.Offset))
            {
                int slot = (r.Offset % trackLength) / SlotLength;
                if (slot < 0 || slot >= sectorsPerTrack || bySlot[slot] >= 0)
                    return;
                bySlot[slot] = r.SectorNo;
            }
            if (!IsPermutation(bySlot))
                return;
            var stock = Disk.KnownSectorOrder(sectorsPerTrack);
            bool sameOrder = bySlot.Length == stock.Length;
            for (int i = 0; sameOrder && i < bySlot.Length; i++)
                if (bySlot[i] != stock[i])
                    sameOrder = false;
            if (sameOrder)
                return;
            findings.Add(Finding(DiskFindingKind.NonStandardInterleave, DiskFindingSeverity.Informational, -1, -1, 0,
                "the fullest track is interleaved " + string.Join(", ", bySlot) + " rather than the order this app writes with (" + string.Join(", ", stock) + ")"));
        }

        static bool IsPermutation(int[] values)
        {
            var seen = new HashSet<int>();
            foreach (var v in values)
            {
                if (v < 0 || v >= values.Length || !seen.Add(v))
                    return false;
            }
            return true;
        }

        //---- the .scp path ----

        static void ValidateScp(byte[] fileContents, DiskValidationReport report)
        {
            report.Format = "scp";

            ScpImage image;
            try
            {
                image = new ScpImage(fileContents);
            }
            catch (Exception ex)
            {
                report.Findings.Add(Finding(DiskFindingKind.ScpHeaderRejected, DiskFindingSeverity.Error, -1, -1, 0,
                    "the .scp header was rejected: " + ex.Message));
                report.Summary = "The .scp capture could not be read";
                return;
            }

            if (image.StartTrack > ScpImage.TrackTableEntries || image.EndTrack > ScpImage.TrackTableEntries)
                report.Findings.Add(Finding(DiskFindingKind.ScpHeaderRejected, DiskFindingSeverity.Error, -1, -1, 0,
                    $"the header's track range {image.StartTrack}..{image.EndTrack} is past the {ScpImage.TrackTableEntries} positions the table covers"));
            else if (image.EndTrack < image.StartTrack)
                report.Findings.Add(Finding(DiskFindingKind.ScpHeaderRejected, DiskFindingSeverity.Error, -1, -1, 0,
                    $"the header's end position {image.EndTrack} is before its start position {image.StartTrack}"));

            if (image.PositionsPresent == 0)
                report.Findings.Add(Finding(DiskFindingKind.ScpTableEntryInvalid, DiskFindingSeverity.Error, -1, -1, 0,
                    "the track table holds no usable entries"));

            if (!image.ChecksumValid)
                report.Findings.Add(Finding(DiskFindingKind.ScpChecksumFail, DiskFindingSeverity.Error, -1, -1, 0,
                    "the header checksum does not match the file"));

            CheckScpTable(fileContents, report.Findings);

            if (image.PositionsPresent == 0)
            {
                report.Summary = BuildSummary(report, 0);
                return;
            }

            try
            {
                var flux = new FluxDisk(image, image.PrimarySide);
                flux.DecodeAll();
                report.Tracks = flux.Tracks;
                report.SectorsPerTrack = flux.SectorsPerTrack;
                report.TrackLength = flux.TrackLength;

                //What the sector scan itself could not read, so the placement pass
                //below does not report the same sectors twice.
                var damaged = new HashSet<string>();
                var scanner = new DiskSectorScanner();
                scanner.Scan(flux);
                scanner.EnsureScanned();
                for (int track = 0; track < flux.Tracks; track++)
                    for (int slot = 0; slot < flux.SectorsPerTrack; slot++)
                        if (scanner.StateOf(track, slot) == SectorFillState.Damaged)
                        {
                            int sector = flux.SectorOfSlot(slot);
                            damaged.Add(track + ":" + sector);
                            report.Findings.Add(Finding(DiskFindingKind.ScpSectorUnrecovered, DiskFindingSeverity.Warning, track, sector, 0,
                                "the sector did not decode to a record that verifies"));
                        }

                var conversion = DiskConverter.Analyse(flux);
                foreach (var p in conversion.Placements)
                {
                    if (p.status == "duplicate")
                        report.Findings.Add(Finding(DiskFindingKind.DuplicateSectorId, DiskFindingSeverity.Error, p.trackNo, p.sectorNo, 0,
                            $"sector {p.sectorNo} appears more than once on band {p.trackNo}"));
                    else if (p.status == "wrong track")
                        report.Findings.Add(Finding(DiskFindingKind.TrackOutOfRange, DiskFindingSeverity.Error, p.trackNo, p.sectorNo, 0,
                            $"the header names a different track than band {p.trackNo}"));
                    else if (p.status == "missing" && flux.HasFlux(p.trackNo * 2) && !damaged.Contains(p.trackNo + ":" + p.sectorNo))
                        report.Findings.Add(Finding(DiskFindingKind.ScpSectorUnrecovered, DiskFindingSeverity.Warning, p.trackNo, p.sectorNo, 0,
                            "the band was captured but the sector did not decode"));
                }
                foreach (var p in conversion.Unexpected)
                    report.Findings.Add(Finding(DiskFindingKind.UnplaceableSector, DiskFindingSeverity.Error, p.trackNo, p.sectorNo, 0,
                        $"sector {p.sectorNo} is past the {flux.SectorsPerTrack}-sector track"));

                //A band that holds flux but decoded to nothing at all is a whole-track
                //loss, not a weak sector.
                var missingByBand = new Dictionary<int, int>();
                foreach (var p in conversion.Placements)
                    if (p.status == "missing" && flux.HasFlux(p.trackNo * 2))
                        missingByBand[p.trackNo] = missingByBand.TryGetValue(p.trackNo, out int n) ? n + 1 : 1;
                foreach (var entry in missingByBand)
                    if (entry.Value >= flux.SectorsPerTrack)
                        report.Findings.Add(Finding(DiskFindingKind.ScpSectorUnrecovered, DiskFindingSeverity.Error, entry.Key, -1, 0,
                            $"band {entry.Key} holds flux but not a single sector decoded from it"));

                if (conversion.HalfStepPositions.Count > 0)
                    report.Findings.Add(Finding(DiskFindingKind.ScpHalfStepData, DiskFindingSeverity.Informational, -1, -1, 0,
                        $"{conversion.HalfStepPositions.Count} positions between tracks hold data a .dsk has no slot for"));

                //What a rebuild would keep: the records that parse and verify cleanly,
                //however loosely the rest of the capture decoded.
                var probe = BuildProbe(flux.GetContents(0, flux.Size), flux.Tracks, flux.SectorsPerTrack, flux.TrackLength);
                report.RepairAvailable = probe.FindSoftSectors(false, 0, null, true).Any();
                report.Summary = BuildSummary(report, conversion.SectorsFound);
            }
            catch (Exception ex)
            {
                //The header checks above still stand; the note explains why the
                //decode-based checks never ran.
                report.Findings.Add(Finding(DiskFindingKind.ScpSectorUnrecovered, DiskFindingSeverity.Error, -1, -1, 0,
                    "the capture could not be decoded: " + ex.Message));
                report.Summary = "The .scp capture could not be decoded";
            }
        }

        //The table-vs-file pass over the entries ScpImage itself silently gives up on:
        //a position past the end of the file, or no TRK magic where the table points.
        //The reported track is the position's track (position / 2), the same naming
        //the table's half-steps use.
        static void CheckScpTable(byte[] fileContents, List<DiskFinding> findings)
        {
            for (int entry = 0; entry < ScpImage.TrackTableEntries; entry++)
            {
                int tableAt = ScpImage.TrackTableStart + entry * ScpImage.TrackTableEntryLength;
                if (tableAt + ScpImage.TrackTableEntryLength > fileContents.Length)
                    break;
                long position = BitConverter.ToUInt32(fileContents, tableAt);
                if (position == 0)
                    continue;   // a position the capture never reached
                int track = (int)(position / 2);
                if (position >= fileContents.Length)
                {
                    findings.Add(Finding(DiskFindingKind.ScpTableEntryInvalid, DiskFindingSeverity.Error, track, -1, position,
                        $"the table entry for position {position} points past the end of the file"));
                    continue;
                }
                if (fileContents[position] != (byte)'T' || fileContents[position + 1] != (byte)'R' || fileContents[position + 2] != (byte)'K')
                {
                    findings.Add(Finding(DiskFindingKind.ScpTableEntryInvalid, DiskFindingSeverity.Error, track, -1, position,
                        $"the track header at position {position} does not start with TRK"));
                    continue;
                }
                if (position + ScpImage.TrackHeaderLength + ScpImage.RevDescriptorLength + ScpImage.FluxValueLength > fileContents.Length)
                {
                    findings.Add(Finding(DiskFindingKind.ScpTableEntryInvalid, DiskFindingSeverity.Error, track, -1, position,
                        $"the track at position {position} runs past the end of the file"));
                }
            }
        }

        //---- repair ----

        static byte[] RepairCore(byte[] fileContents)
        {
            if (fileContents == null || fileContents.Length == 0)
                return null;
            if (ScpImage.IsScpFormat(fileContents))
                return RepairScp(fileContents);
            return RepairDsk(fileContents);
        }

        static byte[] RepairDsk(byte[] fileContents)
        {
            //CR damage has a repair that already exists and is known good.
            var crCount = DiskImageImport.DetectCrlfInsertions(fileContents);
            if (crCount.HasValue)
            {
                var repacked = DiskImageImport.RepairCrlfImage(fileContents);
                if (repacked != null)
                    return repacked;
            }
            return RebuildRecoveryImage(fileContents);
        }

        //The recovery rebuild. Every record that parses and verifies cleanly goes
        //into a clean image wherever it sits - in its slot, in a gap, on the wrong
        //band - and the rebuilt geometry comes from the sector NUMBERS the records
        //name, not the slots they happen to occupy or how many records survived
        //per track: a rebuild that counted survivors would claim a track holds
        //fifteen sectors the moment fifteen survived, and the sectors it found
        //would drop out of the image it wrote. Every slot the geometry has but
        //recovery does not fill is written as a formatted-but-empty sector: a
        //zero-filled sector's checksum is zero, so it verifies, and a program that
        //reads it sees an empty file rather than a hole the loader stumbles over.
        static byte[] RebuildRecoveryImage(byte[] image)
        {
            var clean = Sweep(image).Where(r => r.Clean).ToList();
            if (clean.Count == 0)
                return null;

            //A record outside the format's reach would rebuild into a geometry the
            //disk cannot hold, so it is dropped rather than carried. First copy in
            //file order claims a (track, sector); later duplicates are shadowed.
            var keep = clean
                .Where(r => r.TrackNo <= MaxTrackBytes && r.SectorNo <= MaxSectorsPerTrack)
                .OrderBy(r => r.Offset)
                .ToList();
            var claimed = new Dictionary<int, SweepRecord>();
            foreach (var r in keep)
            {
                int key = r.TrackNo * 256 + r.SectorNo;
                if (!claimed.ContainsKey(key))
                    claimed[key] = r;
            }

            //The stock floor keeps a rebuild from claiming a disk narrower than
            //standard even when recovery found little: a directory needs its
            //sectors back where the system looks for them.
            int sectorsPerTrack = Math.Max(DiskImageImport.SectorsPerTrack, claimed.Keys.Max(k => k & 0xFF) + 1);
            int tracks = Math.Max(DiskImageImport.Tracks, keep.Max(r => r.TrackNo) + 1);
            int trackLength = sectorsPerTrack * SlotLength + 16;
            var stockOrder = Disk.KnownSectorOrder(sectorsPerTrack);

            var sectors = new List<Disk.Sector>();
            for (int trackNo = 0; trackNo < tracks; trackNo++)
            {
                for (int slot = 0; slot < sectorsPerTrack; slot++)
                {
                    int sectorNo = stockOrder[slot];
                    int start = trackNo * trackLength + slot * SlotLength;
                    SweepRecord record;
                    byte[] data;
                    if (claimed.TryGetValue(trackNo * 256 + sectorNo, out record))
                        data = CopyOf(image, record.DataAt, 128);
                    else
                        data = new byte[128];
                    sectors.Add(new Disk.Sector
                    {
                        trackNo = trackNo,
                        sectorNo = sectorNo,
                        startIndex = start,
                        dataStartIndex = start + 24,
                        dataLength = 128,
                        length = SlotLength,   // the whole record
                        data = data,
                    });
                }
            }

            //The same principle as ReformatAndSaveDiskImage: rebuilding through Disk
            //regenerates every checksum the rebuilt sectors describe.
            var rebuilt = new Disk(sectors);
            return rebuilt.GetContents(0, rebuilt.Length);
        }

        static byte[] RepairScp(byte[] fileContents)
        {
            var image = new ScpImage(fileContents);
            var flux = new FluxDisk(image, image.PrimarySide);
            flux.DecodeAll();
            var probe = BuildProbe(flux.GetContents(0, flux.Size), flux.Tracks, flux.SectorsPerTrack, flux.TrackLength);
            var readable = probe.FindSoftSectors(false, 0, null, true).ToList();
            if (readable.Count == 0)
                return null;
            var rebuilt = new Disk(readable);
            return rebuilt.GetContents(0, rebuilt.Length);
        }

        //---- small helpers ----

        //The loader's own view of these bytes at the geometry the validator derived:
        //what the cross-check, the parameter block read and the repair all run on.
        static Disk BuildProbe(byte[] stream, int tracks, int sectorsPerTrack, int trackLength)
        {
            var probe = new Disk();
            probe.Reshape(Math.Max(1, tracks), trackLength, sectorsPerTrack);
            probe.SetContents(0, stream);
            return probe;
        }

        static DiskFinding Finding(DiskFindingKind kind, DiskFindingSeverity severity, int trackNo, int sectorNo, long offset, string detail)
        {
            return new DiskFinding
            {
                Kind = kind,
                Severity = severity,
                TrackNo = trackNo,
                SectorNo = sectorNo,
                Offset = offset,
                Detail = detail,
            };
        }

        static void AddIfNew(List<DiskFinding> findings, DiskFindingKind kind, int trackNo, int sectorNo, long offset, string detail)
        {
            foreach (var f in findings)
                if (f.Kind == kind && f.TrackNo == trackNo && f.SectorNo == sectorNo)
                    return;
            findings.Add(Finding(kind, DiskFindingSeverity.Error, trackNo, sectorNo, offset, detail));
        }

        //Which slot a record's header position belongs to, or -1 when it sits in a
        //gap no slot covers.
        static int SlotOfOffset(int withinTrack, int sectorsPerTrack)
        {
            for (int slot = 0; slot < sectorsPerTrack; slot++)
                if (Math.Abs(withinTrack - (slot * SlotLength + 7)) <= HeaderWindow)
                    return slot;
            return -1;
        }

        static string BuildSummary(DiskValidationReport report, int sectorsRead)
        {
            int errors = 0, warnings = 0, notes = 0;
            foreach (var f in report.Findings)
            {
                if (f.Severity == DiskFindingSeverity.Error)
                    errors++;
                else if (f.Severity == DiskFindingSeverity.Warning)
                    warnings++;
                else
                    notes++;
            }
            string geometry = report.Tracks + " tracks × " + report.SectorsPerTrack + " sectors";
            //The recovery line rides on the damaged-image branch: what a rebuild
            //would hold, next to what is wrong today.
            string recovery = report.RecoverableSectors.Count > 0
                ? ", recovery mode can rebuild " + report.RecoverableSectors.Count + " sectors"
                : "";
            if (errors == 0 && warnings == 0)
                return notes == 0
                    ? $"No problems found: {geometry}, {sectorsRead} sectors readable"
                    : $"No problems found ({notes} note" + (notes > 1 ? "s" : "") + $"): {geometry}";
            return errors + " error" + (errors > 1 ? "s" : "") + ", " + warnings + " warning" + (warnings > 1 ? "s" : "") + ": " + geometry + recovery;
        }

        static byte[] CopyOf(byte[] source, int at, int count)
        {
            var data = new byte[count];
            Array.Copy(source, at, data, 0, count);
            return data;
        }
    }
}