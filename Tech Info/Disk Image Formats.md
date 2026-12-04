# Disk image formats: `.dsk` and `.scp`

What a disk image file holds, and what a flux capture file holds, as this program reads and
writes them. Both describe the same physical object — a disk in a drive — at different
resolutions, which is why one can be written from the other, and why that only works cleanly in
one direction.

Code: `Peripherals\Disk.cs` (the `.dsk`), `Peripherals\ScpImage.cs` (the `.scp`),
`Peripherals\FluxDisk.cs` (the decode), `Peripherals\DiskConverter.cs` (both directions).
The drive mechanism that reads either is described in `Tech Info\Disk Drive Emulation.md`.

---

## 1. The two files describe different things

| | `.dsk` | `.scp` |
|---|---|---|
| Holds | the **encoded bytes** already on the tape: the bit pairs the ROM wrote | the **time between magnetic transitions** |
| Knows about | nothing between the tracks | everything: gaps, half-step positions, weak bits |
| Positions | 40 tracks, fixed 2480-byte bands | 168 table entries, each one half-step position |
| Can be wrong about | the data checksum, the declared track number | nothing — it is raw |

A `.dsk` is a *decoded* disk: it is what you get after someone has already decided where the
sectors are. A `.scp` is the disk before that decision. Converting `.scp` → `.dsk` is making that
decision, and it can fail. Converting `.dsk` → `.scp` is undoing it, and it cannot.

---

## 2. The `.dsk` file

Geometry, from the VZ300 Technical Manual as `Disk.cs:13-17` records it:

| | |
|---|---|
| Tracks | 40 |
| Sectors per track | 16 |
| Bytes per track | 2480 |
| File size | 99 200 bytes, no header, no footer |

Byte offset `track * 2480` is the start of a track. There is no index, no gap map, and no way to
say anything about a position that is not one of these 40 bands.

### The sector record

`Disk.cs:20-24` states the record, and `Disk.cs:26-27` gives the byte patterns:

| Part | Bytes | Notes |
|---|---|---|
| GAP1 | 6 × `0x80`, 1 × `0x00` | the manual says 7 gap bytes; the ROM actually writes 6 |
| IDAM | `0xFE 0xE7 0x18 0xC3`, track, sector, checksum | the checksum byte is `(track + sector) & 0xFF` |
| GAP2 | 5 × `0x80`, `0x00`, then `0xC3 0x18 0xE7 0xFE` | the IDAM backwards, as an end marker |
| Data | 128 bytes | |
| Checksum | 2 bytes, little-endian | sum of the 128 data bytes mod 2¹⁶ |

The reader (`Disk.FindSoftSectors`, `Disk.cs:177`) accepts GAP1 of 4 to 6 gap bytes and a GAP2 at
either of two offsets, so a file written by the ROM and one written by the manual's layout are
both read. It reads a sector as 159 bytes at most, which is why the scan stops before the end of
the array (`Disk.cs:194`).

### Interleave

`Disk.standardSectorOrder` (`Disk.cs:25`) is `0, 11, 6, 1, 12, 7, 2, 13, 8, 3, 14, 9, 4, 15, 10, 5`
— the physical order around the disk for logical sectors 0…15. A `.dsk` stores sectors in that
physical order, so a file's byte order is not its logical order.

### What the writer emits

`Disk.WriteSectors` (`Disk.cs:100`) lays each track as 16 records of **154 bytes**
(11 + 3 + 10 + 128 + 2) at `track * 2480 + sector * 154`, in `standardSectorOrder`, with the
IDAM checksum and the data checksum regenerated. 16 × 154 = 2464, so **16 bytes at the end of
each track are left as whatever the array was initialised to** — the trailing gap.

Note the discrepancy: the comment at `Disk.cs:15-16` says 155 bytes per sector, and 155 × 16 = 2480
fills a track exactly. The code writes 154. The extra byte is the seventh GAP1 byte the manual
describes and the ROM does not write. Nothing in the reader depends on the difference, but a
`.dsk` this program writes is not byte-identical to one the manual describes.

### What is not checked

There is no file-level header and no file-level checksum. A `.dsk` is identified only by its
length and by finding IDAMs in it (`MachinePresenter.LoadDiskImage`, `MachinePresenter.cs:290`,
branches on the `.scp` magic bytes instead).

---

## 3. The `.scp` file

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

## 4. The grid both sides meet on

The decode and the writer share one coordinate system, which is what makes a round trip exact:

- One track revolution = **19 840 cells**, one cell per encoded bit (`FluxDisk.CellsPerTrack`),
  8 cells per byte of the 2480-byte band. This is the ROM's own grid: it reads bit pairs off the
  tape at a fixed rate.
- `DiskConverter` writes flux at **100 ns per cell** (resolution byte 3 → `(3+1)×25`), so every
  interval is a whole number of units and the decode lands on whole cells with no rounding to
  drift across 19 840 of them.
- Cell boundaries in the decode are exact fractions of the declared revolution length
  (`FluxDisk.cs:117`), not a running float.
- The index pulse is a reference point, not a transition (`FluxDisk.cs:130`); a short revolution
  wraps (`MaxWrappedPasses`).

---

## 5. Why the conversion fails one way

`.scp` → `.dsk` is only faithful when the capture's decisions fit the `.dsk`'s fixed shape. The
check is `DiskConverter.Layout` (`Peripherals\DiskConverter.cs`), and the expectation is not
guessed — it is the reference in this repo (`SavedFiles\blank2.dsk`, `Disk1.dsk`: all 640 IDAMs,
tracks 0–39, sector numbers 0–15, in `standardSectorOrder`). It reports:

- a track that does not hold all 16 sector numbers — "track 17: 14 of 16 sectors", or
  "track 31: nothing written";
- a sector whose header names a different track than the band it was read from — the sign of a
  mis-aligned or copy-protected track;
- a sector number repeated on a track, or outside 0…15;
- a half-step position holding flux — data a `.dsk` has no room for.

Any of those means the program refuses and writes nothing, or, from the "write what was found"
menu item, writes the sectors that were found and lists what was dropped. The bytes that are not
part of any sector found are shown marked in the disk editor (`frmMemoryView.MarkAddresses`).

`.dsk` → `.scp` has nothing to fail: the bytes of a disk image *are* the encoded tape, so the
transitions are read off them (`DiskConverter.FluxOfTrack`) and the result is a valid capture —
just not a copy of a real disk, since it has the gaps this program chose, not the ones a real
drive left.

---

## 6. Round trip

`.dsk` → `.scp` → `.dsk` through this code returns the same 640 sectors and the same data, because
the writer and the reader share the grid above. What does not survive is anything the `.dsk`
format cannot name: the gap lengths, the phase of a track relative to the index, and any weak bit.
A `.scp` that was refused in the first direction stays refused after a round trip, which is the
point of the pair: it makes the loss visible rather than silent.

---

## 7. Where each is implemented

| | |
|---|---|
| Read a `.dsk` | `Disk.LoadDiskImage`, `Disk.cs:132` |
| Write a `.dsk` | `Disk.SaveDiskImage` (`:156`), re-laid by `Disk.WriteSectors` (`:100`) |
| Find sectors in bytes | `Disk.FindSoftSectors` (`:177`) |
| Read a `.scp` | `ScpImage(byte[])`, `ScpImage.cs:72` |
| Flux → cells | `FluxDisk.DecodePosition`, `FluxDisk.cs:102` |
| Cells → flux | `DiskConverter.FluxOfTrack`, `DiskConverter.cs:340` |
| Whole `.scp` → `.dsk` | `DiskConverter.WriteDiskImage` (`:258`), analysis `Analyse` (`:50`) |
| Whole `.dsk` → `.scp` | `DiskConverter.WriteFluxImage` (`:277`) |
| Menu entry points | `frmMain.cs` `ConvertDiskImage`, `ConvertDiskImagePartial`; layout from the Debug menu via `ShowDiskLayout` |

### How this was checked

No test framework exists. The checks were run from a scratch console project at
`C:\Users\PaulR\scratch\vzconvert-test` (copies of `Disk.cs`, `FluxDisk.cs`, `ScpImage.cs`,
`DiskConverter.cs` plus a `Program.cs` driver) and fixtures generated by
`C:\Users\PaulR\AppData\Local\Temp\scp_fixture_work\make_scp_fixture.py`. The clean fixture is
made by this program's own writer, because the reference `.dsk` files in the repo are not
self-consistent: `blank2.dsk` and `Disk1.dsk` each hold 36 sectors without the GAP2 end marker and
4 with a wrong IDAM checksum, which is why reading them with `ignoreCheckSumErrors` is deliberate
in the analysis.
