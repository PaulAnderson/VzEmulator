# The Disk Drive Emulator

Sources: `Peripherals\Drive.cs`, `Peripherals\Disk.cs`, `Peripherals\DriveStatusChange.cs`,
`IDriveWatcher.cs`, `Debugger\frmDriveWatcher.cs`, `StatusUpdater.cs`, `MachinePresenter.cs`
(`EditDisk`, `LoadDiskImage`, `SaveDiskImage`), `Machine.cs` (`AttachDriveWatcher`), the author's
notes in `Tech Info\Disk Drive.txt`, and — for what the watcher paints — `Debugger\TrackRingsView.cs`,
`Debugger\DiskSectorScanner.cs` and `Debugger\SectorActivityTracker.cs`.

This document describes **what the code does**, then what that implies about the real drive and
the person operating it. The two are kept apart deliberately: the first half is a specification of
the emulator, the second half is inference, and the last half is where the model stops being
faithful.

---

## 1. Two objects, one mechanism

The drive is split the way the real hardware is split — a controller and a medium:

| Object | Role | State it holds |
|---|---|---|
| `Drive` (`IPeripheral`, `IClockSynced`) | The **drive mechanism and its controller register**. Claims I/O ports `0x10`–`0x1F` and one memory address, `0x4B08`. | head position (`diskPosition` — the raw step counter, `diskCurrentTrack` derived from it, `diskLocationOntrack`), which drive is active, write state, a clock counter |
| `Disk` (`IMemoryAccessor`, *not* an `IPeripheral`) | The **medium**: the raw encoded bytes of one disk. | a 99 200-byte array, plus geometry (`Tracks`, `TrackLength`, `SectorsPerTrack`) |

`Drive` holds two of them — `Disk[] diskContent = { new Disk(), new Disk() }`, exposed as
`Disk0`/`Disk1` — so the machine models two physical drives.

`Disk` implements `IMemoryAccessor` rather than `IPeripheral` because it is never addressed by the
CPU. It is addressed by the *user*: implementing the indexer interface is what lets the generic
memory viewer open a disk as if it were memory, which is how the disk editor works.

---

## 2. The controller register (port `0x10`)

Every write to port `0x10` is decoded in `Drive.HandlePortWrite`. The bit meanings match
`Tech Info\Disk Drive.txt`:

| Bits | Meaning | Code |
|---|---|---|
| 0–3 | Stepper motor position | `byte stepNo = value & 0x0F; Step(stepNo);` |
| 4 | Drive 1 active (1 = active) | `if ((value & 0x10) == 0x10) activeDrive = 0;` |
| 5 | Write data bit | read inside `Write()` as `(value & 0x20) >> 5` |
| 6 | Write request — **inverted** (0 = writing) | `bool isWriteEnable = !((value & 0x40) == 0x40);` |
| 7 | Drive 2 active (1 = active) | `else if ((value & 0x80) == 0x80) activeDrive = 1;` |

Two details worth noting:

- Drive selection is **sticky**. `activeDrive` is kept until something changes it; a write that
  mentions neither drive bit leaves the selection alone. Changing it raises
  `ActiveDriveChanged`, which the UI surfaces.
- The nibble and the write control are fed to `Step()` and `Write()` on **every** port write,
  including writes that are only about drive selection. The state machines inside those methods are
  what make repeated identical writes harmless.

### The other ports

| Port | Handler | Behaviour |
|---|---|---|
| `0x11` | read | Returns the byte currently under the head: `fileIndex = diskCurrentTrack * TrackLength + diskLocationOntrack / 8`, clamped to the array. Also clears `inDosInitRoutine`. |
| `0x12` | read | A **bit-ready flag**. The returned value is `lastVal`, XORed with `0x80` whenever at least 35 T-states have passed since the last read of `0x12`. When the new value is `0x80` and the drive is not writing, `diskLocationOntrack++` (wrapping at `TrackLength * 8`). |
| `0x13` | read | Write-protect: `0x80` if `writeProtect`, else `0x00`. |
| `0x10` | write | The controller register above. |
| `0x14`–`0x1F` | — | Claimed by the range but unhandled: reads return `null`, writes are ignored. |

The memory claim at `0x4B08` is not part of the drive hardware. `HandleMemoryRead` at that single
address sets `inDosInitRoutine = true` — it is a hook on the **DOS `INIT` routine's address**, used
to recognise when the software is re-initialising the disk so that the head position can be
re-anchored to the start of the file.

---

## 3. Head position

The model of position is deliberately minimal, and it is the heart of the design. The head is held
in **steps**, not tracks — the code's own comment states why: the ROM writes the stepper several
times to move one track, so a step is a fraction of a track and the track is derived from it:

```
diskPosition        : the head, counted in raw stepper steps, 0 .. Tracks*StepsPerTrack - 1
diskCurrentTrack    : diskPosition / StepsPerTrack   (StepsPerTrack = 4)
diskLocationOntrack : bit offset along the current track, 0 .. TrackLength*8 - 1
fileIndex           = diskCurrentTrack * TrackLength + diskLocationOntrack / 8
```

`diskCurrentTrack` is never moved directly. `ClampHeadPosition()` is the only place it is written:
after every step, `diskPosition` is clamped to `[0, Tracks × StepsPerTrack − 1]` (40 × 4 = 0…159,
so the derived track stays inside `[0, Tracks − 1]`) and the track is recomputed from it.

Three consequences of that representation:

1. **A track is a closed loop.** `diskLocationOntrack` wraps rather than stopping, because a real
   platter keeps spinning past the end of its data. The head passes the same bytes again on the
   next revolution.
2. **Position is counted, never addressed.** Nothing in the code can say "go to track 12". The only
   movement primitive is one step of the stepper, and the track is whatever counting lands on —
   with `StepsPerTrack = 4`, the ROM's documented eight-step homing walk crosses two tracks.
3. **The starting position is deliberately wrong.** `diskCurrentTrack = 5` is not track 0. The
   emulator begins with the head somewhere in the middle of the pack so that the ROM's own homing
   sequence has to run before anything is read. (The initial value of `diskPosition` no longer
   agrees with this — see §10.)

`OnTrackUpdated()` also resets `diskLocationOntrack = 0`, with the comment "Nice to keep the tracks
aligned in the DSK file" — an alignment convenience the real drive could not guarantee.

### Stepper detection

`Step(stepNo)` does not read the nibble as a position. The ROM drives the stepper motor through a
**Gray-code cycle**, and the code records the cycle directly:

```
stepCycle = { 1, 9, 8, 12, 4, 6, 2, 3 }   // index in the array = state in the cycle
```

Those are the low nibbles of `71, 79, 78, 7C, 74, 76, 72, 73` — the homing walk `Tech Info\Disk
Drive.txt` records, one nibble per motor step. Recognising the whole cycle rather than fixed
three-value sequences is what lets a continuous walk be counted step by step. When a port write's
nibble matches one of the eight values, `StepCycleIndexOf` returns its index; if that index differs
from `lastStepIndex`, one step of the head has been taken, and the direction is the sign of the
index difference. Three details make the direction right:

- **Wraparound.** The cycle wraps, so the two transitions across the seam (`index 0 → 7` and
  `7 → 0`) are the only non-adjacent differences. The code corrects `delta == ±7` to `∓1`; every
  other non-zero difference is already a single step either way. (An earlier, generic
  shortest-way-round normalisation is still in the file, commented out beside its replacement.)
- **The difference is taken last-minus-current** (`lastStepIndex - stateIndex`). The cycle is
  ordered in the homing direction — towards track 0 — so stepping that way must *decrease*
  `diskPosition`; the subtraction order is what ties the cycle's order to the track counter's
  direction.
- **Out-of-cycle nibbles are ignored entirely** — `Step` returns without touching
  `lastStepIndex`, so a stray value cannot corrupt the remembered state. A repeated write of the
  same in-cycle value is likewise a no-op, which is what makes the drive-selection writes that
  also carry a nibble harmless (§2).

Each applied step then runs `ClampHeadPosition()` (deriving `diskCurrentTrack` from `diskPosition`)
and `OnTrackUpdated()` (resetting `diskLocationOntrack = 0` and reporting the new track).

With this detector the documented startup sequence in `Tech Info\Disk Drive.txt` — nibbles
`1,9,8,C,4,6,2,3`, described as eight single steps to home the head — is recognised in full: every
transition in the walk is an adjacent index change, and the whole homing run moves `diskPosition`
by seven steps (two tracks at `StepsPerTrack = 4`).

---

## 4. Reading a disk

The read path is a conversation between two ports, and the ROM drives it:

1. The ROM reads `0x12`. The emulator flips bit 7 every ≥35 T-states, so the ROM sees a fresh
   "a bit is available" signal.
2. On each signal that becomes ready, the head advances one bit.
3. The ROM reads `0x11` once per ready bit and gets the byte at the current position. The comment
   in the code states the shortcut: *"a more accurate emulation would shift the value in one bit at
   a time but this is enough for now"* — the whole byte is handed over at once, and the ROM is
   expected to consume it one bit at a time.

Because the flag toggles every other read, **16 reads of port `0x12` move the head across one byte**
(8 advances of `diskLocationOntrack`). That is the same 16-slot rhythm the write path uses per byte,
which is why read and write stay in step.

`Drive` also keeps a debug trace (`DebugEnabled`) that prints the file index and value of each read,
run-length-collapsed, and a `diskReadsDebugged` counter that breaks the line every 15 reads.

---

## 5. Writing a disk

Writing is where the physical medium does the most work, and the code shows it:

- Writing is **engaged, not momentary**: `prevWriteEnable` tracks the on/off state of bit 6, and
  the code distinguishes "started a write" from "continuing a write".
- On engagement, the head is advanced past the next byte boundary plus a fixed slack:
  `diskLocationOntrack = (ceil(location / 8) + writeOffset) * 8`, with `writeOffset = 2`
  commented as *"How many bytes skipped in the time to switch from reading to writing"*. If the
  DOS `INIT` routine is in progress, the position is instead reset to 0 — the alignment path.
- Each data bit is taken from bit 5 of port `0x10`, and **each bit is written twice**
  (`writeBitNo` runs 0…15 for one byte). The pair is combined by XOR:

  ```
  firstHalfBit ^ thisHalfBit  -> 1 means a transition, 0 means no transition
  shifted into position (7 - writeBitNo / 2)   // bytes are written MSB first
  ```

  So a `1` in the data is recorded as a **change** in the encoded stream and a `0` as **no change**.
  The medium already carries encoded data; the drive can only say "put a transition here" or
  "don't", and the ROM writes each bit twice to be sure it overwrites what was already there.
- After 16 slots the assembled byte is stored at the current `fileIndex`, the head advances 8 bits,
  and the byte is appended to `writeLog`.
- On disengagement, the code reports the write. If exactly **140 bytes** were logged it treats the
  write as one sector: it searches the written range with `FindSoftSectors`, takes the first sector
  found, and raises a `DataWrite` event carrying the track, sector, bytes and start position. The
  `140` is a hard-coded stand-in for "one sector" (128 data + gaps + checksums); the comment marks
  multiple-sector writes as unfinished.

---

## 6. The medium itself (`Disk`)

The `.dsk` file is not a list of sectors — it is the **raw encoded track data**, exactly as it
would be laid down on a physical disk. The stock geometry, quoted from the VZ-300 technical manual:

```
40 tracks × 16 sectors; 155 bytes per sector → 2480 bytes per track → 99 200 bytes per disk
```

That is the default, not a limit: `Disk` carries the shape as fields (`Tracks`,
`SectorsPerTrack`, `TrackLength`), and a loaded image fills them from itself — wide disks up to
18 sectors a track and 43 tracks are held and read in the same 154-byte-slot shape, just wider
(`Disk Image Formats.md` §2).

A sector on the track:

```
GAP1 : 0x80 ×6 + 0x00                      (7 in the manual, 6 actually written by the ROM)
IDAM : 0xFE 0xE7 0x18 0xC3  track  sector  (track+sector)
GAP2 : 0x80 ×5  0x00 0xC3 0x18 0xE7 0xFE
DATA : 128 bytes
SUM  : 2 bytes, 16-bit additive
```

Two operations matter:

- **`FindSoftSectors()`** scans the byte stream for GAP1/IDAM/GAP2, tolerating gap lengths of 5–7
  bytes, verifies the ID checksum (`track + sector`) and the 16-bit data checksum, and returns the
  sectors it finds — with their byte offsets. Sectors are therefore **found by content, not by
  position**.
- **`WriteSectors()`** re-lays sectors into a fresh array using the disk's interleaving table —
  the hardware's `{0, 11, 6, 1, 12, 7, 2, 13, 8, 3, 14, 9, 4, 15, 10, 5}` for a stock disk, the
  18-sector table for a wide one, or one learned from the image — the physical order in which the
  sectors sit around the track, deliberately not sequential.

`ReformatAndSaveDiskImage()` is `WriteSectors(FindSoftSectors())` followed by a save: it rebuilds
the track layout from whatever sectors can be recovered. `LoadDiskImage()` takes the file as it
lies and then **re-derives the geometry from the disk itself** — sector count from the fullest
track, track length from `firstSector.startIndex` for track 1. The geometry is learned from the
medium, not assumed.

Editing a disk goes through the indexer: `MachinePresenter.EditDisk(driveNo)` opens
`frmMemoryView` over `Drive.Disk0`/`Disk1`, and writing a byte through `Disk`'s indexer
recomputes the enclosing sector's checksum (`reCalculateChecksum` → `UpdateSectorDataChecksum`), so
hand-edits keep the disk self-consistent.

---

## 7. What the user sees

The drive is the one peripheral in the emulator that reports its own activity upward:

```
Drive.DriveStatusChangeEvent(DriveStatusChange)
   ├─ frmDriveWatcher  (IDriveWatcher) → TrackLabel.Text = current track
   └─ StatusUpdater    (IDriveWatcher) → ToolStrip text:
        "Changed Active Drive: n"
        "Disk Write: Drive n Track t, Sector s, N bytes written. You must save disk image to persist changes"
```

Wired by `Machine.AttachDriveWatcher` / `MachinePresenter.AttachDriveWatcher`. `DataRead` is
raised by both drives as a read crosses each sector slot (`NotifySectorRead`, one event per slot
passed, carrying the track, the logical sector and the slot's data location); the watcher feeds
reads and writes into `SectorActivityTracker` for its activity-glow and heat-map colour modes, and
`DiskSectorScanner` reads the medium into the sector map, file legend and hover cards.
`WriteProtectRead` is the one change type still declared but never raised.

Disk state is **not** part of the machine snapshot: snapshots capture registers and memory, and the
`StatusUpdater` text is the program's way of saying that disk edits live in the `.dsk` file only
when you save it.

---

## 8. Timing that is modelled, and timing that is not

`Drive` implements `IClockSynced` and keeps `currentClockCycles` (wrapping at
`ClockFrequency × 10⁶`). That counter has exactly one use: deciding when port `0x12`'s ready bit
flips.

- The flip threshold is 35 T-states ≈ 9.9 µs at `ClockFrequencyMhz = 3.5469`, i.e. a nominal
  ~101 kbit/s.
- The physical rotation in `Tech Info\Disk Drive.txt` is 85 rpm → ~706 ms per revolution, and
  a stock track's 2480 bytes = 19 840 bits → ~28 kbit/s (a wider track band scales with it).

So the emulator's bit clock is **not tied to the platter**. The code's comment says why:
*"The emulated hardware simply toggles 0x12 between 0x80 and 0x00, ie every time the emulated
software checks, it sees a new bit available."* The ROM is never made to wait for the medium. The
700 ms-per-revolution figure in the notes describes the real drive; nothing in the code enforces
it. Head advance is driven by the ROM's polling of `0x12`, not by elapsed time.

`Machine.SetupDevices` sets `((IClockSynced)drive).ClockSyncEnabled = false`, but
`Machine.Z80OnAfterInstructionExecution` calls `ProcessClockCycles` on the drive unconditionally —
the flag is honoured only by `AudioOut`. So the drive's clock counter runs in every mode.

---

## 9. What the code implies about the real drive and its operator

These are inferences, marked with the evidence that produces them. The valuable ones are the things
the code had to *reconstruct* rather than read — that is what tells us about the physical machine.

| Evidence in the code | What it implies |
|---|---|
| Position is counted from **single steps** of the stepper nibble's Gray-code cycle, and the head starts at track 5 on purpose | The real drive had **no track counter and no way to ask where the head was**. The only control was "step", and the operator or software had to walk the head to an end and count. The ROM's documented startup is a fixed run of single steps to home the head — an action a person would have to repeat every time they changed disks. |
| `diskLocationOntrack` wraps; sectors are found by scanning for headers | The platter is a **continuous, un-indexed loop**. Nothing clamps a track to a fixed angular position, so a sector is wherever it happens to be under the head when the ROM looks. A real operator never had to "align" the disk — and could not. |
| The drive keeps spinning while the active bit is set; the head is not moved by rotation | Rotation is **motor-driven and independent of the head**. The operator's only job regarding motion was to put a disk in and select a drive; nothing was cranked, held, or fed. |
| Drive selection is a sticky bit, and switching raises an `ActiveDriveChanged` event the UI reports | The panel had a **two-position selector that stayed where it was left** — a switch or lever, not a momentary button — and two drives side by side, either of which could be chosen mid-operation. |
| Bit 6 is an *enable* that is tracked on/off across many writes, and engaging it costs `writeOffset = 2` bytes of travel | Writing was a **physical mode change with a real engagement delay** (≈2 bytes of rotation, well under a millisecond at 85 rpm). The operator or the mechanism had to throw something; it did not take effect instantaneously. |
| Each data bit is written **twice**, and a `1` is a transition while a `0` is no transition | The medium was **already-encoded data that the drive could only overwrite, not position**. The ROM doubled every bit to be sure it landed. A person writing to a disk was over a two-phase process — engage, then stream — not a seek-and-overwrite. |
| Port `0x13` reports write-protect from the disk | The real drive sensed a **physical write-protect ring or tab** on the disk. The operator set it, and the machine asked before writing. (The emulator models the port but never sets the flag — see §10.) |
| `TrackLength` is re-derived from the first sector found on a track; gaps are 5–7 bytes and are tolerated | Track capacity is a property of **the disk in the drive**, and the gaps are slack the ROM absorbs. The medium is a fixed-circumference object, not a uniform grid — so a person swapping disks changed the geometry, and the software had to cope. |
| The interleaving table `{0,11,6,1,…}` is hard-coded | The ROM numbered sectors around the track **non-sequentially on purpose** — the physical order in which sectors pass the head after one is read. A person watching the disk would see the numbering jump; only the ROM's order is stable. |
| The read path hands over a whole byte and expects the ROM to consume it bit by bit; the write path counts 16 slots per byte | The ROM's own rhythm is **half-bit slots**, 16 control-port reads per byte in both directions. That is a property of the software, but it is what fixes the pace at which a real drive's data passes the head. |
| `Drive` holds two `Disk` objects but **one** set of head/track/write state | The emulator assumes one head shared by two drives. The real machine had two mechanisms, each with its own head — so the code's model of the operator's *choice* is right, and its model of the *consequence* is not. |

The strongest single inference: **the operator never aimed the head.** Everything about position in
this system is either counted from an unknown start, or recovered from the data itself. That is
what forces the emulator to reconstruct track and sector from a byte stream instead of indexing a
table — and it is the same reason the real DOS had to home the head and re-synchronise with `INIT`.

---

## 10. Where the model stops being faithful

Listed as observations, in the order a reader would hit them:

- `writeProtect` is read by port `0x13` but never assigned anywhere — the drive always reports
  write-enabled.
- Head, track and write state are shared across both drives; switching the active drive does not
  switch the head.
- `StepsPerTrack = 4` is the only place the step-to-track ratio is written down, and the initial
  values no longer agree with it: `diskPosition = 10` means track 2, while `diskCurrentTrack`
  starts at 5. The two only converge after the first step moves the head and `ClampHeadPosition()`
  recomputes the track — so a read taken before any stepping reports track 5's bytes.
- The wraparound correction is hard-coded for the eight-state cycle (`delta == ±maxStepIndex`),
  and the direction convention — last-minus-current, so homing decreases position — is explained
  only in §3.
- Nibbles outside the eight-state cycle are silently dropped: `Step` returns without updating
  `lastStepIndex`, so a write the cycle does not model neither moves the head nor disturbs the
  remembered state.
- `diskLocationOntrack = 0` on every track change assumes the head lands at the start of the track's
  data.
- The bit-ready clock is decoupled from rotation (§8), so read speed is set by the ROM, not by the
  medium.
- `writeOffset = 2` and `writeLog.Count == 140` are hard-coded stand-ins for a real delay and for
  "one sector".
- `SaveDiskImage(fileName, reFormat)` ignores its `reFormat` parameter — saving always reformats.
- `Disk.hasChanges` is set on every write and never read.
- `WriteProtectRead` status change is declared but never raised (`DataRead` is raised — once per
  sector slot as a read crosses it — and feeds the watcher's activity glow and heat map, §7).
- `Disk.IMemoryAccessor.GetContents/SetContents` throw `NotImplementedException`, so a disk cannot be
  bulk-copied through the accessor interface — only indexed.
