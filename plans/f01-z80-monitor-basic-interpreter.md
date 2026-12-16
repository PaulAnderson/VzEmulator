# F01 — A new monitor/Basic interpreter written in Z80 machine code, run inside the emulated machine

## Context

F01 from `50features.md` (usefulness 5, difficulty 5): a hand-written Z80 program — a monitor with
commands (`*` examine memory, `E` examine/change, `C` call an address, `L` load a `.vz`, `R` run,
plus a small line editor and an arithmetic parser) and enough of a Basic interpreter to type
`PRINT 2+2`, `FOR`, `GOTO`, `POKE` — assembled outside the C# project, placed so the emulated CPU
executes it, and exercised through the machine's own keyboard, screen and (eventually) disk. The
point of the feature is not the program itself but what it proves: a native monitor is "the
difference between an emulator and a machine you can write for", and it is the strongest
end-to-end test the project has, because every byte it touches goes through the real
`PeripheralRouter`, the real input latch and the real VRAM.

This plan is a documentation deliverable for the feature: what to build, where it lives, what the
machine guarantees it can rely on, and how each phase is verified. Nothing here is implemented yet.

## What is already verified in this repo (the seams the plan leans on)

Read directly in this working tree (branch `scp-flux-disk-support`, HEAD `d599f5a`):

- **ROM sockets exist and are user-pluggable.** `RomSlots.cs` defines three sockets — main at
  `0x0000` (accepts up to `0x6800` bytes, i.e. a combined 24K image), DOS at `0x4000`
  (`DosSize 0x2000`, overflow to `0x2800` allowed), extra at `0x6000` (2 KB) — and
  `BuildImage(bool dosEnabled)` assembles them into the image `Machine.Setup` applies. The ROM
  window (`frmRomSlots`) lets the user plug a custom file into any socket; defaults are
  `Roms/VZ300.ROM` + `Roms/VZDOS.ROM` only when the main ROM is ≤ 16K
  (`RomSlots.CreateDefaults`, `RomSlots.cs:49`). **A new interpreter can therefore be delivered
  with zero C# changes: build a ROM file, plug it into the DOS socket (or replace main), boot.**
- **There is no free "high page" to hide in.** `0x6000–0x67FF` is the 2 KB extra socket, and
  `0x6800+` is the latch window, video RAM and system variables. Below the kernel's own bookkeeping
  (`0x7800–0x7FFF`, `DefaultBasicStart 0x7AE9`), free RAM is only a few KB. So F01's "sits in high
  pages" really means one of: the DOS socket, a replaced main ROM, or a `.vz` machine-code image
  loaded into the program area.
- **The keyboard is a real scanned matrix the Z80 can drive.** `Keyboard.cs:62-79`: reads at
  `0x6800–0x6FFF` invert the low 8 address bits (active-low scan), default line value
  `0b00111111`, 8 groups × 6 keys; pressed keys clear a bit. Host input arrives either as physical
  key state or via `QueueKeys`. The input latch also carries the raster refresh bit (bit 7) — a
  free debounce/cursor timer for the monitor.
- **The text screen is a plain 32×16 grid in VRAM.** `TextModeRenderer.cs:55-76`: character code
  at `0x7000 + y*32 + x`, glyph selected from `Fonts/font.png` as `row = c/32`, `col = c%32` in
  8×12 cells. The host's own decode (`TextModeRenderer.GetText`, lines 157-190) shows the code
  mapping has **two representations** (codes `<0x20` display as `+0x40`, codes `0x60–0x7F` display
  as `−0x40`; code `32` is the inverted-space cursor) — the exact contract must be pinned down in
  Phase 0, not guessed in assembly.
- **Coexistence entry points are already documented twice.** `Tech Info\VzDosRom.md` maps the
  VZDOS ROM (`0x4000–0x5FFF`): export table of 21 `JP` entries at `0x4005`, RST 10 hook into the
  kernel interpreter loop (`0x1D00–0x1D90`, resume point `0x1D1E`). And `PaulDos\PaulDos.asm`
  carries an `EQU` table of verified kernel/DOS entry points — `S032A` (0x032A, print one
  character), `S28A7` (0x28A7, print NUL-terminated string), `S2B1C` (evaluate an 8-bit integer
  expression), `L1997` (`?SYNTAX ERROR`), `S4241` (DOS error handler), the whole floppy driver
  (`L5B27` read sector, `L59A1` write sector, `L5F01` step head, …). A monitor that keeps the
  stock kernel can call all of these instead of reimplementing console and disk I/O.
- **A Z80 toolchain already exists in-repo, outside the C# build.** `PaulDos\` is the precedent:
  `sjasmplus.exe`, `build.ps1` (copy base ROM → assemble → copy result into `Roms\`),
  `ORG`/`INCBIN`/`DEVICE NOSLOT64K` idioms, exact-width in-place patching. `VzDisasm\` is the
  verification half: `disasm`, `regen` and `annotate` subcommands (`VzDisasm\Program.cs`) can
  disassemble the assembled output and check it against the source.
- **The `.vz` machine-code path exists.** `VzFile.cs`/`FileHandler.cs` load type `0xF1` images and
  set `UserExecWordPtr` (`0x788E`); `MachinePresenter` has the MC start/end textboxes and
  `Machine.Call(ushort)`; `MachineRunner.cs:302` shows the commented `Call(0x1D37)` pattern. A
  monitor can be entered as a `.vz` too — but note the RAM budget problem above, which is why the
  ROM path is the primary one.
- **The host cannot be run in the agent environment**, so behaviour verification has to ride on a
  headless harness (the pattern recorded in project memory: `dotnet new console` scratch copies of
  repo files) plus manual runs by the user in the emulator. C# edits, if any phase makes them, are
  checked with `dotnet build VzEmulator.sln -t Compile`.

## The one architectural decision: where the program lives

| Option | What it is | Pros | Cons |
|---|---|---|---|
| **A. Standalone main ROM** | A new `VZMonitor.ROM` (≤16K, or combined ≤24K) ORG'd at `0x0000`, plugged into the main socket, replacing the kernel | The purest "machine you can write for": boots straight into the monitor, no dependencies | Loses stock BASIC/DOS unless compatibility work is done; everything (console, keyboard, disk) must be written from scratch |
| **B. Coexistence monitor in the DOS socket (recommended first)** | A 16 KB ROM at `0x4000` plugged into the DOS socket (or loaded with the DOS ROM disabled), kernel intact; entered by `CALL 0x4000`, the ROM window, or the Exec-MC hook | Stock machine untouched; `S032A`/`S28A7`/`S2B1C` and the floppy driver are reusable from day one; the ROM window already supports plugging it in with no C# change | Two-command boot (kernel banner, then enter monitor); monitor shares RAM with kernel work area |
| C. `.vz` machine-code image | Assemble to a `.vz` (type `0xF1`), load and run via the existing path | No ROM plumbing at all | Only a few KB of program-area RAM free once the kernel is resident; not a "boot into it" experience |

**Recommendation: build one source tree that can emit both B and A.** Phase 1–5 target B (fastest
feedback, stock machine preserved, kernel routines reusable); Phase 6 re-targets the same code at
`0x0000` as a standalone ROM once the interpreter is proven. The source should keep all
machine-constant references in one `equates` include so retargeting is a change of `ORG` and a
switch between "call kernel" and "own routine" for the I/O primitives.

## Host-side work: deliberately near zero

Phase 1–5 need **no C# edits** — the ROM window, the keyboard device and the VRAM already do
everything. Optional polish, each a small host change, deferred until wanted:

1. A "Monitor ROM" preset or menu item that plugs `Roms/VZMonitor.rom` into the DOS socket and
   boots (convenience only; the ROM window already allows the manual path).
2. A load-and-enter convenience for option C: load a monitor `.vz`, set `UserExecWordPtr`, and
   offer "Enter monitor" — reusing the existing MC-start plumbing rather than adding machine
   knowledge to the presenter (per `ProgramDesign.md` §C, presenter-side machine knowledge is a
   known smell to avoid extending).
3. Phase 7 (optional): F40 in `50features.md` — "the small sibling of F01 — a command layer
   without an interpreter" (host-side load-and-run commands) — overlaps the monitor's own `C`/`L`/`R`
   command table, so the two should be designed together if both are wanted.

If any of these touch C#, the check is `dotnet build VzEmulator.sln -t Compile` (full build is
broken at `.resx` codegen independently of edits — pre-existing).

## Phase 0 — the machine contract document (deliverable: `Tech Info\Monitor Contract.md`)

Before any assembly is written, pin down the facts a Z80 programmer cannot guess. Each item below
has a source of truth in the repo to extract from:

- **Address space**: kernel/DOS/latch/VRAM/system-variable ranges (already tabulated in
  `ProgramDesign.md` §A.1 and `VzDosRom.md` §1 — collect into one table with the addresses the
  monitor may read/write vs. must not touch).
- **Character codes**: the definitive code→glyph table. Extract from `Fonts/font.png` layout plus
  `TextModeRenderer` (render side) and the kernel's own CHROUT in `VZ300.ROM` (via `VzDisasm`),
  and reconcile with the `GetText` inverse rules. Resolve the two-representation ambiguity
  explicitly: which code the monitor should emit for each printable ASCII character.
- **Keyboard**: the scan protocol (write group select to `0x6800`, read back bits 0–5, active
  low), the key-value encoding the host maps physical keys to (`Keyboard.cs` `KeyState.Key`,
  `frmMain` KeyDown translation), debounce strategy using the bit-7 refresh flag, and the
  `QueueKeys` behaviour for host-injected text.
- **Output latch**: which `0x6800` writes matter to a text-mode monitor (`MemoryLatch`/
  `OutputLatchBits`: graphics mode `0x08`, background colour `0x10`, …) and the rule for leaving
  the machine in a sane text state on exit.
- **Kernel/DOS callable surface** (for option B): the `PaulDos.asm` EQU table plus `VzDosRom.md`
  §2–§5 — argument conventions for `S032A`, `S28A7`, `S2B1C`, the error handlers, the floppy
  driver, and the RST 10 export table if DOS-command interposition is ever wanted.
- **The `.vz` handshake for `L`**: header layout (`VzFile.cs`), which system variables a loader
  must set (`StartBasicProgramPtr 0x78A4`, `EndBasicProgramPtr 0x78F9`, `DimVariablesPtr 0x78FB`,
  `UserExecWordPtr 0x788E`), and the decision below about how the monitor gets the bytes.

**Open question for `L` (load a `.vz`)**: a machine-resident program cannot read host files. Two
workable conventions: (a) the host loads the `.vz` into RAM at the standard pointers and jumps to
the monitor with the pointer set (monitor `L` then just "adopts" it — simplest, and consistent with
how `FileHandler` already works); (b) the monitor reads it from disk/tape through the real drives
(the PaulDos EQU table makes a CP-DOS-style reader feasible, and this is the honest "machine you
can write for" answer). Recommend (a) for Phase 5, (b) as a later stretch.

## The Z80 program itself

### Layout and budget

New top-level folder `VZMonitor\`, mirroring the `PaulDos\` precedent:

```
VZMonitor\
  sjasmplus.exe        (or reference ..\PaulDos\sjasmplus.exe)
  build.ps1            (assemble -> copy .rom/.vz into VzEmulator\Roms\)
  monitor.asm          (entry, banner, command loop)
  console.asm          (CHROUT/CHRIN/scroll/cursor)
  keyscan.asm          (matrix scan, debounce, key->ASCII)
  editor.asm           (line editor: insert/delete/retoken)
  parser.asm           (arithmetic expression evaluator — shared by monitor and BASIC)
  basic.asm            (tokenizer, statement executor, interpreter loop)
  vzfile.asm           (.vz header handling for L/R)
  equates.asm          (every machine constant, in one place)
```

Budget for option B: 16 KB at `0x4000–0x5FFF`, minus whatever kernel workspace the coexistence
mode must leave alone. Rough split: console+keyscan ~1.5K, monitor+editor ~3K, parser ~2K,
BASIC interpreter ~5K, work area (program text, tokenized image, variable table, stack) the rest.
If tight, the tokenizer and the `L`/`R` paths are the first things to shed to a later phase.

### Modules, in build order

1. **Console driver** — `CHROUT(A)`: write code to `0x7000 + cursor`, advance, wrap at 32 columns,
   scroll one row up on row 16 (move VRAM up 32 bytes, blank last row). `CHRIN`: scan the matrix,
   debounce with the refresh bit, return the key's ASCII per the Phase 0 table; handle ENTER/arrow
   keys the monitor needs. This is the module everything else is tested through.
2. **Monitor command loop** — prompt, dispatch on first character:
   `*HHHH` dump memory from HHHH (16 bytes/row, hex + ASCII), `E` examine/change (address in,
   byte in, repeat), `C HHHH` call an address (push a clean return, `CALL`/`RST`, restore),
   `L` adopt a `.vz` per the handshake, `R` run (BASIC `RUN` or the MC at `UserExecWordPtr`).
   Unknown command → banner error line.
3. **Line editor** — a text buffer with cursor-left/right, insert, delete, newline; enough to
   type and fix BASIC lines. Keep it independent of BASIC so the F40 command layer can reuse it.
4. **Arithmetic parser** — precedence-climbing evaluator over the editor's line text: integers
   (and optionally hex `$`/`0x` forms), `+ - * / ( )`, comparison operators for `IF`. Shared by
   the monitor (`?` quick-eval command, if wanted) and the BASIC expression evaluator.
5. **BASIC interpreter (the F01 minimum bar)** — tokenizer producing the `.vz`-style tokenized
   form; program store with line numbers and link chain; executor with `PRINT` (numbers, strings,
   `;`/`,` tabulation), `LET`, `IF…THEN…ELSE`, `FOR…TO…STEP…NEXT`, `GOTO`, `GOSUB/RETURN`,
   `POKE`, `REM`. Direct mode: type a line → stored; type an unnumbered statement → execute.
   Stretch (phase 5+): `INPUT`, `DATA/READ/RESTORE`, `LIST`, `NEW`, `SAVE`/`LOAD` via the `.vz`
   handshake.

### Verification loop during development

No interactive emulator run is available to the agent, and the project has no in-repo assembler
beyond the `sjasmplus` binary, so the loop is:

- `sjasmplus` clean assemble (errors and warnings treated as failures).
- `VzDisasm disasm` over the output ROM: entry points land where the label file says, no accidental
  self-rewriting code, patch widths exact (the PaulDos discipline).
- **Headless harness** (the established pattern): a `dotnet new console` scratch project that
  references Z80dotNet, loads `VZMonitor.rom` into a memory image at `0x4000` plus a minimal
  kernel stub (or the real `VZ300.ROM` bytes), drives the CPU step-by-step with an injected key
  queue, and asserts on VRAM/system-variable contents. Golden tests from day one:
  `PRINT 2+2` → expected codes at the cursor; a `FOR I=1 TO 5` loop; `POKE 0x7000,65` → VRAM byte.
  The harness doubles as the regression rig F12 wants later.
- Manual runs by the user in the emulator (ROM window → plug → boot → type), with `frmDebug`,
  `InstructionTracer` and `VzDisasm annotate` as the in-machine debugging surfaces.

## Phases and rough sizes

| Phase | Deliverable | Size | Verified by |
|---|---|---|---|
| 0 | `Tech Info\Monitor Contract.md` (address map, char codes, key encoding, latch rules, callable kernel surface, `.vz` handshake decision) | ~1 day | Cross-checked against `Keyboard.cs`, `TextModeRenderer.cs`, `VzDosRom.md`, `VzDisasm` output of `VZ300.ROM` |
| 1 | `VZMonitor\` skeleton: assembles, plugs into the DOS socket, banner + `CHRIN`/`CHROUT` echo loop | ~2–3 days | Harness: key queue in, VRAM echo out |
| 2 | Monitor commands `*`, `E`, `C` + line editor | ~3–5 days | Harness + manual dump/edit round-trips |
| 3 | Arithmetic parser + `L`/`R` with the `.vz` adopt handshake | ~3–5 days | Harness: load a stock `.vz`, run it |
| 4 | BASIC subset: PRINT/LET/IF/FOR/GOTO/GOSUB/POKE/REM, direct mode | ~1–2 weeks | Harness goldens (`PRINT 2+2`, loops, GOTO); manual typing session |
| 5 | Harness hardened into the regression rig; stretch BASIC (INPUT/LIST/NEW/DATA) | ~3–5 days | Golden suite green |
| 6 | Re-target as standalone main ROM (option A); decide stock-ROM coexistence story | ~2–3 days | Boot-from-monitor-ROM in the emulator |
| 7 (optional) | VZDOS interposition study (RST 10/export table), disk `L`/`SAVE` through the real drives, F40 host-command overlap | open | `VzDosRom.md` + `Drive.cs` cross-check |

## Risks and open questions

- **Character-code ambiguity** is the highest-risk unknown: two representations for the same glyph
  means a console driver built on a wrong table prints garbage that *looks* like a renderer bug.
  Phase 0 exists to kill this before a line of assembly depends on it.
- **Keyboard heuristics**: `Keyboard.cs` ages queued keys by cycle timestamp with fallbacks; a
  Z80 scan loop that polls too fast or too slow relative to the host's key-release model can
  double-read or drop keys. The harness must model the same aging, or manual testing will mask it.
- **16 KB is tight** for monitor + editor + parser + BASIC with a work area. Shed order is defined
  above; if even option B's coexistence RAM budget fails, fall back to option A earlier than
  planned.
- **Debugging without an interactive session for the agent**: every phase's "verified by" column
  leans on the harness precisely because the emulator can't be launched here; the user's manual
  runs are the second leg, not the only one.
- **Decisions needed from the user** (none block Phase 0):
  1. Confirm option B first, option A later (vs. going straight to a standalone ROM).
  2. `L` convention (a) host-adopt vs. (b) real disk read.
  3. Source location `VZMonitor\` at repo top level (vs. inside `PaulDos\`-style per-project dirs).
  4. Whether the monitor should eventually *be* the machine's DOS replacement (Phase 7 scope).

## Verification of this plan document itself

1. Every file, line and symbol cited above was read in this working tree (`RomSlots.cs`,
   `Keyboard.cs`, `TextModeRenderer.cs`, `VzDosRom.md`, `PaulDos.asm`, `PaulDos\build.ps1`,
   `VzDisasm\Program.cs`, `ProgramDesign.md`, `50features.md` F01/F40); anything inferred is
   marked as such (the RAM-budget estimates and the key-aging note).
2. The plan proposes no C# edits in Phases 1–5, so no build check is required for the plan
   itself; when Phase 1 host polish lands, `dotnet build VzEmulator.sln -t Compile` is the gate.
3. Nothing is implemented and nothing is committed beyond this document.