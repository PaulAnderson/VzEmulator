# Disk image formats: `.dsk` and `.scp`

What a disk image file holds, and what a flux capture file holds, as this program reads and
writes them. Both describe the same physical object — a disk in a drive — at different
resolutions, which is why one can be written from the other, and why that only works cleanly in
one direction.

Code: `Peripherals\Disk.cs` (the `.dsk`), `Peripherals\ScpImage.cs` (the `.scp`),
`Peripherals\FluxDisk.cs` (the decode), `Peripherals\DiskConverter.cs` (both directions).
The drive mechanism that reads either is described in `Tech Info\Disk Drive Emulation.md`.
How these formats relate to the emulator's other files — `.vz` programs, folder mounts, the
offline tools — is the map in `Tech Info\Format Map.md`.

---

## 1. The two files describe different things

| | `.dsk` | `.scp` |
|---|---|---|
| Holds | the **encoded bytes** already on the tape: the bit pairs the ROM wrote | the **time between magnetic transitions** |
| Knows about | nothing between the tracks | everything: gaps, half-step positions, weak bits |
| Positions | Track bands; geometry is read from the image, stock being 40 × 2480 B | 168 table entries, each one half-step position — 84 tracks of reach, past the 43 the drive steps to |
| Can be wrong about | the data checksum, the declared track number | nothing — it is raw |

A `.dsk` is a *decoded* disk: it is what you get after someone has already decided where the
sectors are. A `.scp` is the disk before that decision. Converting `.scp` → `.dsk` is making that
decision, and it can fail. Converting `.dsk` → `.scp` is undoing it, and it cannot.

---

## 2. The `.dsk` file

Stock geometry, from the VZ300 Technical Manual as `Disk.cs:13-17` records it:

| | Stock | Notes |
|---|---|---|
| Tracks | 40 | the drive's half-step stepping reaches past it; 43 tracks is PaulDos's own cap |
| Sectors per track | 16 | 18-sector tracks are the next step up; PaulDos caps at 24 |
| Bytes per track | 2480 | `SectorsPerTrack × 154 + 16`, the trailing gap the formatter leaves |
| File size | 99 200 bytes, no header, no footer | a 43 × 18 disk is 119 884 bytes |

The geometry is a fact about the image, not a constant. `LoadDiskImage` (`Disk.cs:307`) takes the
file as it lies and `FindSoftSectors` finds the sectors in it; `ApplyDetectedGeometry`
(`Disk.cs:176`) then reshapes the disk to what was found: SectorsPerTrack from the fullest track,
Tracks at least the stock forty and however far the sectors reach beyond it, TrackLength measured
from where the first sector of track 1 sits, and the interleave learned from the sectors actually
present (below). The result is read through `Disk.SectorsPerTrack` / `Tracks` / `TrackLength`;
`Reshape` (`Disk.cs:297`) sets a wide shape up front for a synthesised disk. Byte offset
`track * TrackLength` is the start of a track — there is no index and no gap map, so the shape
can only ever be as wide as the sectors found in the file make it.

### The sector record

`Disk.cs:20-24` states the record, and `Disk.cs:26-27` gives the byte patterns:

| Part | Bytes | Notes |
|---|---|---|
| GAP1 | 6 × `0x80`, 1 × `0x00` | the manual says 7 gap bytes; the ROM actually writes 6 |
| IDAM | `0xFE 0xE7 0x18 0xC3`, track, sector, checksum | the checksum byte is `(track + sector) & 0xFF` |
| GAP2 | 5 × `0x80`, `0x00`, then `0xC3 0x18 0xE7 0xFE` | the IDAM backwards, as an end marker |
| Data | 128 bytes | |
| Checksum | 2 bytes, little-endian | sum of the 128 data bytes mod 2¹⁶ |

The reader (`Disk.FindSoftSectors`, `Disk.cs:353`) accepts GAP1 of 4 to 6 gap bytes and a GAP2 at
either of two offsets, so a file written by the ROM and one written by the manual's layout are
both read. It reads a sector as 159 bytes at most, which is why the scan stops before the end of
the array (`Disk.cs:370`).

### Interleave

`Disk.standardSectorOrder` (`Disk.cs:25`) is `0, 11, 6, 1, 12, 7, 2, 13, 8, 3, 14, 9, 4, 15, 10, 5`
— the physical order around the disk for logical sectors 0…15. A `.dsk` stores sectors in that
physical order, so a file's byte order is not its logical order. `Disk.eighteenSectorOrder`
(`Disk.cs:30`) is the same idea for 18 sectors, taken from the T_INT18 table in PaulDos's own
formatter. `Disk.KnownSectorOrder(int)` (`Disk.cs:35`) returns the stock table for the sector
count asked for, or consecutive numbering for anything else.

`SlotOfSector` (`Disk.cs:65`) and `SectorOfSlot` (`Disk.cs:76`) translate between the two, per the
interleave the disk holds. On a loaded image that interleave is **learned**, not assumed:
`ApplyDetectedGeometry` reads off the sectors actually found on the fullest track which slot each
sector number sits in, so an image laid out any way round reloads as the way it was laid out —
an identity-ordered wide image does not get forced into an 18-sector interleave it was not
written in.

### What the writer emits

`Disk.WriteSectors` (`Disk.cs:255`) lays each track as one record per sector — **154 bytes**
(11 + 3 + 10 + 128 + 2) each — at `track * TrackLength + slot * 154`, in the disk's own
interleave, with the IDAM checksum and the data checksum regenerated. Stock: 16 × 154 = 2464,
so **16 bytes at the end of each track are left as whatever the array was initialised to** — the
trailing gap. That gap is what makes the geometry self-describing: a wide disk's
`TrackLength = SectorsPerTrack × 154 + 16` keeps 16 bytes of gap however many sectors the track
holds.

Note the discrepancy: the comment at `Disk.cs:15-16` says 155 bytes per sector, and 155 × 16 = 2480
fills a track exactly. The code writes 154. The extra byte is the seventh GAP1 byte the manual
describes and the ROM does not write. Nothing in the reader depends on the difference, but a
`.dsk` this program writes is not byte-identical to one the manual describes.

### What is not checked

There is no file-level header and no file-level checksum. A `.dsk` is identified only by its
length and by finding IDAMs in it (`MachinePresenter.LoadDiskImage`, `MachinePresenter.cs:297`,
branches on the `.scp` magic bytes instead).

---

## 3. The CP-M-DOS layout inside a `.dsk`

What the DOS on the machine expects to find on a formatted floppy — the VZDOS layout documented
in `VzDosRom.md`, plus the `'S'` subdirectory extension PaulDos adds (below). Confirmed against `Disk1.dsk` (files
on it), `SavedFiles\blank2.dsk` (blank, hardware capture), and the ROM disassembly
(`VzDisasm\bin\Debug\vzdos-doc.lst`: DIR at 0x4906, file finder at L5913, allocator at L58BF,
sector writer at L59A1, LOAD chain loop at 0x43F3). The ROM does *all* file I/O by scanning the
track for `FE` markers, so gap lengths and record order are tolerated — but the semantics below
are not negotiable, and the builder in `FolderDiskBuilder.cs` reproduces them exactly.

### Sector record framing: two forms in circulation

The IDAM is the same in both: `FE E7 18 C3`, track, sector, `(track + sector) & 0xFF`, preceded
by GAP1 (6 × `0x80`, then `0x00`). What differs is the tail.

**ROM-writer form** — what `Disk1.dsk` holds. Each record is a uniform 154 bytes with **no data
checksum field**, because the writer emits exactly 140 bytes per record (ROM L59A1 loads
`B = 0x8C`): 128 data + 12 gap tail (7 × `0x80`, `0x00`, `C3 18 E7 FE`). Data starts at `FE + 19`.

**App-writer form** — what `Disk.WriteSectors` (`Disk.cs:255`), the disk editor, and
`FolderDiskBuilder` write. The VZ300 Technical Manual's shape: GAP2 of 5 × `0x80`, `0x00`,
`C3 18 E7 FE`, then 128 data bytes, then a **2-byte little-endian data checksum** (sum of the
data bytes). The record is still 154 bytes, but data starts at `FE + 17`.

`FolderDiskBuilder` writes the app-writer form on purpose. The emulator's own loader reads an
image through `FindSoftSectors()` **strictly** (`Disk.LoadDiskImage`, `Disk.cs:307`), and the
strict path demands a checksum field: without one, every sector fails the data-checksum test
(`Disk.cs:427`) and the mount dies on the first sector lookup. A folder mount must survive
`LoadDiskImage`, so the checksum form is not optional. `blank2.dsk` (real hardware, variable
gaps, GAP2 of 10, data at `FE + 17`) shows the ROM's scan tolerates both shapes, and the
checksum the app form adds is one the ROM can only accept — the ROM-writer form's missing
checksum field is the reason `Disk1.dsk` does not load through the strict path.

### Track 0: directory and allocation bitmap

Track 0 never appears in the allocator's scan, so it is permanently reserved — the directory and
the bitmap share it between them:

- **Sectors 0–14**: directory. Eight 16-byte records per sector, up to 120 slots, read in
  logical sector order — the scan locates each one's physical slot through the disk's interleave.
- **Sector 15**: the allocation bitmap (below).
- All other tracks are file data.

Each directory record:

| Offset | Meaning |
|---|---|
| 0 | type: `'T'` (0x54) = BASIC file record, `'B'` (0x42) = binary/memory-block record, `'D'` (0x44) = data file record, `'S'` (0x53) = subdirectory record (PaulDos extension — below), `0x00` = end of directory, `0x01` = skip marker (written over a record when the disk fills) |
| 1 | `':'` (0x3A) |
| 2–9 | file name, 8 characters, space-padded |
| 10 | start track |
| 11 | start sector |
| 12–13 | start address, little-endian |
| 14–15 | end address, little-endian |

The finder (L5913) scans records in order: type `0x00` ends the scan, type `0x01` is skipped,
otherwise it compares the name and returns the record's pointer fields (track, sector) to the
caller. The caller stores the record type it *expects* at IY+09 (the record type read back from
disk lands at IY+0A) and L43CA compares the two, error 0x0C on mismatch — and what it expects
depends on the command: LOAD stores `0x54` (ROM 0x4399), BLOAD `0x42` (0x48CC) and BRUN `0x42`
(0x48F7). The ROM's own writers match: SAVE writes `'T'` records (0x4469) and BSAVE writes
`'B'` records (0x4874). OPEN is the reader for data files: it finds the record via the finder
and requires type `'D'` (0x4646, error 0x0C otherwise); `IN# 8` then reads the file one
character at a time from the chained sectors — 126 payload bytes per sector, chain pointer at
+126/+127, EOF when that pair is `00 00` (the read returns 0x7F/DEL), each `IN# 8` call capped
at 199 characters and stopping early at a CR (0x0D). So for a mounted folder,
FolderDiskBuilder derives the record type from the file kind: `.vz` `fileType 0xF0` (BASIC) →
`'T'`, `.vz` `fileType 0xF1` (machine code) → `'B'`, `.txt` → `'D'` (lowercase folded to
uppercase at mount time — the VZ character set has no lowercase glyphs, font cells 0x60-0x7F
being a copy of 0x20-0x3F, so a lowercase byte read via `IN#` renders as the wrong symbol;
a CRLF text file stops cleanly at each CR when read through `IN#`).
Consequence on real ROM behaviour: `LOAD "name"` works on the 'T' records; the mounted machine-
code files need `BRUN` (or `BLOAD`) — a plain `LOAD` on a 'B' record returns error 0x0C.
The address pair is written by SAVE from the BASIC start/end pointers; the emulator's disk viewer
(`DiskSectorScanner`) reads the whole record — type, name, start track/sector and both address
words — so for a mounted folder the address pair still has to round-trip the `.vz` file's
`startaddr`, and the type byte now decides how the viewer interprets each claimed sector.

### Subdirectories (`'S'` records)

PaulDos adds a fourth record type: `'S'` (0x53) names a **subdirectory**, and the chain the
record points to holds directory records of the same 16-byte shape, linked by the same 126/127
chain pointers file data uses — and those records may themselves be `'S'` records, so directories
nest. Three rules distinguish a chained directory sector from a file-data sector:

- **The link occupies the record's place.** A chained sector's last two bytes are the next
  track/sector, so the sector holds at most **7 records**; an eighth record would overwrite the
  link. A sector holding all seven therefore always ends with a zero record.
- **A zero record ends only that sector's records, not the directory.** The zero link (`00 00`)
  is what ends the chain. (The root directory is the exception: its sectors are read in order,
  0–14 of track 0, no link followed, and a zero record ends the whole directory.)
- **Expansion is recursive and loop-safe.** The emulator's viewer opens every `'S'` record from
  the root, deduplicates a directory reached by more than one path, and reports a circular
  reference — a subdirectory whose records point back into a directory it is itself inside — as
  an alert rather than following it forever (`DiskSectorScanner.DirectoryLoops`).

VZDOS's own commands do not walk `'S'` chains: its `DIR` is a fixed loop over the root's 15
sectors and its finder reads root records only, so on stock VZDOS a subdirectory's contents are
invisible. The viewer's recursive read is what surfaces them.

### The allocation bitmap

Track 0, sector 15: **80 meaningful bytes**, rest zero. The allocator (L58BF) walks the bitmap in
2-byte groups where **group *g* is track *g* + 1** — bytes 0–1 describe track 1, bytes 78–79
track 40 — and within a group the **first byte's bit *b* is sector *b*, the second byte's bit *b*
is sector *b* + 8** (the RRC scan at L58CE tests 8 bits of each byte in turn). Allocation is
first-fit from sector 0 of track 1 upward; disk full surfaces as A = 0x07.

On a disk holding more than sixteen sectors a track, PaulDos lays the bitmap out wider: **3 bytes
per track** (sectors 16 and up in the third byte), and if the whole bitmap no longer fits the one
sector it **spills into the next track-0 sector** (`(BitmapSector + 1) % SectorsPerTrack`). Both
forms are handled by the readers that parse the bitmap — `DiskSectorScanner.ParseBitmap` picks
the bytes-per-track from the sector count and follows the spill. (At PaulDos's 43-track cap the
wide form is 126 bytes and still fits one sector; the spill covers images that reach further.)

The critical consequence: **every SAVE re-initialises the in-RAM bitmap from the on-disk copy** of
this sector (L58B region: reads track 0 sector 15, `LDIR`s 0x50 = 80 bytes into the bitmap at
IY+34). The on-disk bitmap is authoritative for free space. Anything the builder places on disk
must have its bits set in this sector, or the machine's next SAVE will happily hand out sectors
that are already in use.

Evidence: `Disk1.dsk`'s bitmap starts `01 00 00 ...` — group 0 (track 1), bit 0 (sector 0) used,
which is where `HELLO`'s single-sector file lives.

### Data sectors and chain pointers

Each of the 128 data bytes of a data sector holds 126 payload bytes plus a **chain pointer**:
byte 126 = next track, byte 127 = next sector. `00 00` ends the file. The payload area is
zero-padded (the `HELLO` data area contains 100 leading zeros and no `0x7E` bytes — the padding
is 0x00, not 0x7E).

LOAD (0x43F3–0x4430) reads the sector into its buffer, copies the 126-byte payload to the RAM
destination, loads the two pointer bytes, and loops while the pointer is nonzero. So a mounted
file is written payload-first, chained sector by sector from the directory's start position, with
the last sector's pointer set to `00 00`.

### How this was checked

The layout facts come from the disassembly and were verified against the two reference images by
a scratch console probe (`C:\Users\PaulR\scratch\vz-folder-disk-probe`, geometry-agnostic IDAM
scan plus track-0 dumps). The record framing above is `Disk1.dsk`'s own; the interleaved physical
order was confirmed by walking every record on Disk1 track 1. The subdirectory rules were verified
against `TestRawDiskImages\test7.dsk`, whose PAUL directory spans T1 S12 → T4 S3: the first chain
sector holds seven records plus the link, and its files only appear once the zero link — not the
zero record — ends a directory sector's walk.

---

## 4. The `.scp` file

SuperCard Pro flux image, "SuperCard Pro Image File Specification" v2.5 (`ScpImage.cs:10`).
**The header and the table are little-endian; the flux values themselves are big-endian.** That
mix-up is the easiest way to read a capture wrongly.

### Header, 16 bytes

| Offset | Meaning | Read at |
|---|---|---|
| 0–2 | `S` `C` `P` | `IsScpFormat`, `ScpImage.cs:64` |
| 3 | specification version | accepted, not acted on |
| 4 | disk type / manufacturer | `DiskType` |
| 5 | revolutions per track | must be 1…5 |
| 6 | first track | `StartTrack` |
| 7 | last track | `EndTrack` — **not used to bound the walk**, which always covers all 168 entries |
| 8 | flags: bit 0 index mode, bit 5 footer, bit 6 extended | extended mode is refused |
| 9 | cell width: 0 = 16-bit flux | non-zero is refused |
| 10 | heads: 0 both, 1 side 0, 2 side 1 | decides half-steps vs second side, see below |
| 11 | resolution byte | time per flux unit = `(byte + 1) × 25` ns |
| 12–15 | header checksum | sum of the file from 0x10 to the end |

### Track table, 168 entries of 4 bytes

Entry *n* is a byte offset into the file, 0 meaning "not captured". **Entry *n* is track *n*/2 at
half-step *n*%2** — the odd entries are positions between the tracks.

Whether an odd entry is a half-step position or a second head is decided by the heads byte
(`ScpImage.cs:114`): with `Heads == 0` both heads were captured and the odd entries are side 1;
otherwise they are half-step positions and must be kept, because copy protection is often written
there and a `.dsk` has nowhere to put it.

### Track block

| Part | Bytes |
|---|---|
| `T` `R` `K` + position byte | 4 |
| 5 revolution descriptors × 12 | each: index time (units), flux count, offset to flux data |
| flux data | 2 bytes per value, big-endian |

A flux value of **0 is not a zero-length interval**: it continues the previous one, adding 65536
units (`ScpImage.SpacerUnits`, folded at `ScpImage.cs:183`). Only revolution 0 is decoded; the
others characterise weak bits, which this drive has no way to act on.

---

## 5. The FM encoding both sides meet on

Both directions meet on the encoding a real disk actually holds, and nothing else:

- One track revolution = **19 840 bit cells** for a stock track, one cell per encoded bit
  (`FluxDisk.CellsPerTrack`, an instance property: `TrackLength × 8`), 8 cells per byte of
  whatever length the track band is. This is the ROM's own grid: it reads bit pairs off the
  tape at a fixed rate.
- **FM, as the real captures hold it**: every cell carries a clock transition, and a 1 bit adds a
  data transition near the middle of its cell. A 0 bit is a single clock interval; a 1 bit is two
  intervals that sum to one cell. The decoder accepts either interval pattern — the zoned windows
  (`FluxDisk.ZoneLow/ZoneHigh`) and the pair-sum slicer both key on exactly these shapes.
- The writer's timing comes from the real captures in `TestRawDiskImages`: **25 ns units**
  (resolution byte 0), a revolution of **8 150 000 units** (≈ 294.5 rpm, what the captures run),
  a bit cell of **355 units** (the captures' clock intervals), and the data half of a 1 bit at
  177 units. The real halves are uneven — about 136 and 219 — because the two halves of a cell
  are not equal on a real disk; the decode windows allow for that, and here they differ by one
  unit (`DiskConverter.CellUnits`, `DataLeadUnits`, `RevolutionUnits`).
- The capture starts at the index pulse (index mode). The first interval is one whole cell, so no
  transition sits on the index itself, and the last interval is the gap back to the index — the
  `.dsk` model fills a track with `TrackLength × 8` cells while a real revolution is longer, and
  the rest of it is gap, exactly as on a disk formatted to a fixed sector count.
- A band of zeroes was never written to and gets no flux; every other band gets the full complement
  of clocks whether or not its bits are set, because that is what a written track looks like.

---

## 6. Why the conversion fails one way

`.scp` → `.dsk` is only faithful when the capture's decisions fit the `.dsk`'s fixed shape. The
check is `DiskConverter.Layout` (`Peripherals\DiskConverter.cs:51`), and the shape is **the
medium's, not a stock constant**: a `FluxDisk` is decoded in full first — decoding can raise the
sector count or track length when a sector is found the capture's table did not predict — and
the candidate geometry Layout builds is the one that medium detected. Against it, Layout reports:

- a track that does not hold all of the track's sector numbers — "track 17: 14 of 18 sectors", or
  "track 31: nothing written";
- a sector whose header names a different track than the band it was read from — the sign of a
  mis-aligned or copy-protected track;
- a sector number repeated on a track, or outside 0…(SectorsPerTrack − 1);
- a half-step position holding flux — data a `.dsk` has no room for.

The reference captures in this repo (`SavedFiles\blank2.dsk`, `Disk1.dsk`: all 640 IDAMs,
tracks 0–39, sector numbers 0–15, in `standardSectorOrder`) are what a stock-shape capture looks
like; a wide capture is judged against the width it decodes to. `FluxDisk` caps a track at 24
sectors — beyond that the decode refuses rather than guessing.

A capture can also reach past the physical end of the disk: a drive that overshoots steps beyond
the last track and reads what is there, and the capture of that read holds the extra tracks. Those
tracks are dropped on the way to a `.dsk` unless the disk itself says it is wider. Track 0, sector
16 carries the Disk Parameter Block, and its byte 124 (`DiskConverter.DeclaredTracks`) is the
track count per side — 0x00 meaning the stock forty, any other value a literal count. A capture
past the declared count loses those tracks, and the conversion summary says how many were dropped
as over-read; a block declaring forty tracks or fewer never shrinks the image, so a doubtful byte
can only ever keep data, never discard it. The rule applies to flux conversions only: a `.dsk`
has no over-read to drop, and the disk editor's layout view shows the capture as it was recorded.

Any of those means the program refuses and writes nothing, or, from the "write what was found"
menu item, writes the sectors that were found and lists what was dropped. The bytes that are not
part of any sector found are shown marked in the disk editor (`frmMemoryView.MarkAddresses`).

`.dsk` → `.scp` has nothing to fail: the bytes of a disk image *are* the encoded tape, so they
are written back out in the FM the real captures hold (`DiskConverter.FluxOfTrack`) and the result
is a valid capture that decodes through the same path a real capture does — just not a copy of a
real disk, since it has the gaps this program chose, not the ones a real drive left.

---

## 7. Round trip

`.dsk` → `.scp` → `.dsk` through this code returns the same 640 sectors and the same data — and
the same geometry, too: a wide disk comes back wide, with its interleave intact, because the
recovered sectors' own numbers and positions teach the rebuild the shape. The writer emits the FM
encoding and the reader recovers sectors from it by the same rules a real capture is recovered
by — IDAMs found in the flux, sectors checksummed, the track image built the way a `.dsk` stores
it. What does not survive is anything the `.dsk` format cannot name: the gap
lengths, the phase of a track relative to the index, and any weak bit. A `.scp` that was refused
in the first direction stays refused after a round trip, which is the point of the pair: it makes
the loss visible rather than silent.

---

## 8. Where each is implemented

| | |
|---|---|
| Read a `.dsk` | `Disk.LoadDiskImage`, `Disk.cs:307` (file-name overload `:287`) |
| Write a `.dsk` | `Disk.SaveDiskImage` (`:332`), re-laid by `Disk.WriteSectors` (`:255`) |
| Find sectors in bytes | `Disk.FindSoftSectors` (`:353`) |
| Learn / set the medium's shape | `Disk.ApplyDetectedGeometry` (`:176`), `Disk.Reshape` (`:297`), `SlotOfSector` / `SectorOfSlot` (`:65` / `:76`) |
| Read a `.scp` | `ScpImage(byte[])`, `ScpImage.cs:74` |
| Flux → sectors → cells | `FluxDisk.DecodePosition` (`:152`) → `RecoverSectors` (`:208`) |
| `.dsk` bytes → FM flux | `DiskConverter.FluxOfTrack`, `DiskConverter.cs:432` |
| Whole `.scp` → `.dsk` | `DiskConverter.WriteDiskImage` (`:337`), analysis `Layout` (`:51`) / `Analyse` (`:56`) |
| Whole `.dsk` → `.scp` | `DiskConverter.WriteFluxImage` (`:371`) |
| Sector maps for the editor / visualiser | `DiskSectorScanner`, `Debugger\DiskSectorScanner.cs` |
| Folder of `.vz` → `.dsk` bytes | `FolderDiskBuilder.BuildImage`, `FolderDiskBuilder.cs` |
| Menu entry points | `frmMain.cs` `ConvertDiskImage`, `ConvertDiskImagePartial`; layout from the Debug menu via `ShowDiskLayout` |

### How this was checked

No test framework exists. The checks were run from a scratch console project at
`C:\Users\PaulR\scratch\vzconvert-test` (copies of `Disk.cs`, `FluxDisk.cs`, `ScpImage.cs`,
`DiskConverter.cs` plus a `Program.cs` driver). The driver writes the reference image with this
program's own writer, because the reference `.dsk` files in the repo are not self-consistent:
`blank2.dsk` and `Disk1.dsk` each hold 36 sectors without the GAP2 end marker and 4 with a wrong
IDAM checksum, which is why reading them with `ignoreCheckSumErrors` is deliberate in the analysis.
It then round-trips that image through `WriteFluxImage` and back and compares the bytes: all 640
sectors come back identical. Every capture's intervals sum to exactly the revolution the header
declares, with no value outside the three the encoder emits. A real capture (`PaulsDisk.scp`) still
decodes - it is a partly damaged disk, and 30 incomplete tracks is its state, not a decoder
regression. A track whose intervals carry no FM shape reads as zeroes rather than garbage.

The other direction is `disktools/vzscp2img2.py`, an FM slicer that shares no code with the
emulator. Run on a capture this program wrote, it reports 640/640 OK, 0 BAD CRC, 0 MISSING, and
every one of the 640 sector payloads in the 81,920-byte flat image it writes equals the payload in
the `.dsk` that produced the capture. Before `WriteFluxImage` emitted real FM it reported 0/16 OK
on every track, because the writer was laying out a synthetic cell grid rather than flux transitions.

A third check covers the wide geometries: the scratch harness at `C:\Users\PaulR\scratch\vzread-test`
builds a 43-track × 18-sector disk (2788-byte tracks, PaulDos's 18-sector interleave), saves it
`.dsk` and `.scp`, reloads both, and verifies the geometry, the interleave and the sector states
survive the round trip in both media — all checks pass.
