# VzDisasm — Command-Line Disassembler

`VzDisasm` is a console tool that disassembles VZ-300 machine code from the command line,
reusing the same disassembler core as the GUI memory view (`VzEmulator\Debugger\Z80Disassembler`
and `AddressLabels`). The GUI is untouched; there is no second copy of the decode, label or
render logic.

It can work three ways:

| Mode | What happens |
|---|---|
| **Offline** | Load a file (raw bytes or a `.vz` program file) into a memory image and disassemble it. No CPU involved. |
| **Boot** | Boot the real machine headless (ROMs + optional disk image + optional `.vz` program), run it for a set number of T-states, then disassemble all of memory — with execution counts and the ports the machine actually touched. |
| **Annotate** | Optionally (`--ai`) ask an OpenAI-compatible endpoint for a one-line comment per snippet; comments persist in the sidecar. |

The **sidecar file** (`<listing>.labels`) is the source of truth: it embeds the whole 64K memory
image plus every label, port hit, execution count and AI comment. `regen` rebuilds the listing
from the sidecar alone — no source file, no boot needed.

---

## Building

From the solution root, with the VS2019 BuildTools MSBuild (a plain `dotnet build` cannot get
past a pre-existing `.resx` codegen failure in the GUI project):

```powershell
& "C:\Program Files (x86)\Microsoft Visual Studio\2019\BuildTools\MSBuild\Current\Bin\MSBuild.exe" `
    VzEmulator.sln /t:Build /p:Configuration=Debug /v:m /nologo
```

The exe lands in `VzDisasm\bin\Debug\VzDisasm.exe`. The working directory is set to the exe's
directory at startup, so `Roms\`, `Fonts\` and `SavedFiles\` resolve from there.

Quick syntax check without a full build: `dotnet build VzEmulator.sln -t Compile`.

---

## Example usage

All examples assume the shell is in `VzDisasm\bin\Debug`. Note that the tool sets its working
directory to the exe's folder at startup, so **relative paths in arguments are resolved from
`VzDisasm\bin\Debug`** — that's why the ROM paths below need `..\..\..\`. Absolute paths work
too, from anywhere.

### 1. Disassemble the machine's own ROMs — no arguments needed

```powershell
.\VzDisasm.exe disasm --cycles 20000000 --exec --out rom.lst
```

With no source file the machine boots anyway: `Roms\VZ300.ROM` (+ VZDOS), plus `--disk` if you
give one, then disassembles the result. Add `--exec` to see how far the boot got.

### 2. Disassemble a ROM offline, a specific range

```powershell
.\VzDisasm.exe disasm ..\..\..\VzEmulator\Roms\VZDOS.ROM --start 0x0000 --end 0x00FF --out vzdos.lst
```

No CPU runs; the file is loaded at 0x0000 and disassembled. Addresses are hexadecimal and the
`0x` prefix is optional (`0x7AE9` and `7AE9` agree).

### 3. Boot the machine with a disk and record what ran

```powershell
.\VzDisasm.exe disasm --boot --disk ..\..\..\VzEmulator\SavedFiles\test1.dsk `
    --cycles 20000000 --exec --out boot.lst
```

The machine boots `Roms\VZ300.ROM` + VZDOS, mounts the disk, runs 20,000,000 T-states, stops,
and disassembles all of memory. The listing records execution counts:

```
# vzdisasm listing
# memory: 0000-5FFF ROM (VZ300 / VZDOS), 6800-6FFF memory latches, 7000-77FF video RAM
# io: 000E printer, 0010-001F disk drive, 0020-002F AU/keyboard latches, 00D0-00DF DE latches
# mode=boot
# provenance=rom=Roms\VZ300.ROM disk=...\SavedFiles\test1.dsk program=(none) cycles=20000000
# io 0010  DRIVE_PORT  hits=163
RST00:
0000   F3          DI
0001   AF          XOR A   ; exec=1
0002   32 00 68    LD (D6800), A   ; exec=1
0005   C3 74 06    JP L0674   ; exec=1
```

The run is **deterministic**: two runs of the same command produce byte-identical listings and
sidecars.

### 4. Rename labels — renames propagate everywhere

Write a rename file:

```
# renames.txt: address + name; "-" clears a given name; "#" starts a comment
4B08      DISK_INIT
0x78A4    BASIC_START_PTR
```

Apply it with `regen` — the sidecar is updated in place (the names become `given`) and the
listing regenerated:

```powershell
.\VzDisasm.exe regen --labels boot.lst.labels --renames renames.txt
```

Every reference picks up the new name automatically, because operand text is rendered at
listing time from the label table:

```
001A   C3 08 4B    JP DISK_INIT
2C41   3A 3B 78    LD A, (OUT_LATCH_COPY)
```

That second line is a data operand, not a jump: `LD A,(nn)`, `LD (nn),A`, `LD rr,(nn)` and the
same behind an index prefix carry an address the disassembler core leaves as hex. The listing
substitutes the label into the operand here — the name rather than the address plus a comment,
which is how the `JP`/`CALL` rows already read, and the hex bytes column to the left always
keeps the raw address. `IN`/`OUT (n)` ports and `LD pair,nn` constants stay hex: they name a
port or a constant, not a location.

Re-run `regen` any time (no renames file) to rebuild the listing from the sidecar alone.

### 5. Run a `.vz` program file

A `.vz` file is a saved *program*, not a memory snapshot, so it always boots:

```powershell
.\VzDisasm.exe disasm "..\..\..\VzEmulator\SavedFiles\dse demo.vz" --cycles 5000000 --exec
```

The ROMs boot, the program loads at its own start address (0x7AE9 for BASIC programs), runs,
and everything is recorded as in example 3. The listing path defaults to `<source>.lst`.

### 6. AI annotation

```powershell
$env:VZDISASM_AI_KEY = "sk-..."
.\VzDisasm.exe disasm --boot --disk test1.dsk --cycles 20000000 --exec --ai --out boot.lst
# later, top up annotations or redo them:
.\VzDisasm.exe annotate --labels boot.lst.labels
.\VzDisasm.exe annotate --labels boot.lst.labels --force
```

See [AI configuration](#ai-configuration) below.

---

## Commands and options

```
VzDisasm.exe disasm [source] [options]     disassemble a program, image or booted machine
VzDisasm.exe regen   --labels <sidecar>    regenerate the listing from a saved sidecar
VzDisasm.exe annotate --labels <sidecar>   add AI annotations to a saved sidecar
```

### `disasm` options

| Option | Meaning |
|---|---|
| `--boot` | Boot the machine (ROMs + disk) before disassembling. Automatic for `.vz` sources and when no source is given; required for `.dsk`/`.scp` sources. |
| `--rom <file>` | ROM to load at 0x0000 (default `Roms/VZ300.ROM`; VZDOS is appended at 0x4000 when present). |
| `--disk <file>` | Disk image to mount (`.dsk` or `.scp`). |
| `--cycles <n>` | T-states to run before stopping in boot mode (default 25,000,000). |
| `--start` / `--end` | First/last address to disassemble (end is inclusive; default 0000–FFFF in boot mode, the load extent offline). |
| `--out <file>` | Listing output (default `<source>.lst`, or `boot.lst` with no source). |
| `--labels <file>` | Sidecar output (default `<out>.labels`). |
| `--exec` | Add `; exec=N` execution counts (boot mode only). |
| `--ai` | Annotate snippets through an OpenAI-compatible endpoint. |
| `--ai-batch <n>` | Listing lines per AI request (default 16). |
| `--ai-min-exec <n>` | Only annotate lines executed at least *n* times (default 1). |
| `--load-at <addr>` | Offline mode: address to load raw bytes at (default 0x0000). |

### Source routing

| Source | Behaviour |
|---|---|
| *(none)* | Boots the default ROMs (plus `--disk` if given), runs, disassembles all of memory. |
| `*.vz` | Always boots: ROMs, optional `--disk`, load program at its start address, run, disassemble. |
| `*.dsk`, `*.scp` | Disk images — require `--boot`; mounted, then the machine runs. |
| anything else (`.bin`, `.rom`, …) | Offline: parsed as a VzFile if the header matches (content loaded at its start address), otherwise treated as raw bytes at `--load-at`. |

### `regen` options

| Option | Meaning |
|---|---|
| `--labels <sidecar>` | Sidecar to read (required). |
| `--renames <file>` | Rename commands to apply and save back into the sidecar. |
| `--out <file>` | Listing output (default: sidecar path with `.labels` → `.lst`). |

### `annotate` options

| Option | Meaning |
|---|---|
| `--labels <sidecar>` | Sidecar to read and update (required). |
| `--batch <n>` | Listing lines per AI request (default 16). |
| `--min-exec <n>` | Only annotate lines executed at least *n* times (default 1). |
| `--force` | Re-annotate addresses that already have a comment. |
| `--out <file>` | Listing output. |

### Exit codes

`0` success, `1` usage error, `2` fatal I/O or runtime error. AI failures never change the
exit code — they warn on stderr and the batch stays unannotated (retry later with
`annotate --force`).

---

## The sidecar format

The sidecar (default `<listing>.lst.labels`) is plain UTF-8 text. `#` lines are comments;
everything else is one directive per line:

```
# vzdisasm sidecar v1
# mode=boot
# provenance=rom=Roms\VZ300.ROM disk=...\test1.dsk cycles=20000000
# range=0000-FFFF
# render=exec            <- present only when --exec was used; makes the listing show exec counts
data 10000 <base64 of the full 64K memory image>
label 4B08 DISK_INIT generated
label 1A2F CLEAR_SCREEN given
port 0010 DRIVE_PORT 163
exec 0001 1
ai 1A2F clears the VZ screen via the ROM character driver
```

- `label <addr> <name> <given|generated>` — `given` names are user renames (they win over
  generated ones); `generated` names are stored so a later `regen` reproduces the same labels
  (`RST00`, `L1A40`, `D6800`, …) without re-booting.
- `port <addr> <name> <hits>` — ports the boot touched (recorded from real bus activity, only
  listed in the listing header, never used as code labels).
- `exec <addr> <count>` / `ai <addr> <comment>` — execution profile and AI annotations.

Because the memory image is embedded, `regen` and `annotate` need nothing but this file.
Names must match `[A-Za-z_.][A-Za-z0-9_.]*` (no spaces, so `ai` lines can run to end-of-line).

## Default labels

Assigned automatically as *generated* names (a rename always supersedes them):

- **RST vectors** — `RST00` … `RST38` at 0x0000/08/10/18/20/28/30/38.
- **VzConstants pointers** — `USER_EXEC_PTR` (0x788E), `BASIC_START_PTR` (0x78A4),
  `DIM_VARS_PTR`, `BASIC_STACK_PTR`, `INT_HOOK_PTR`, `INPUT_BUF_PTR`, `OUT_LATCH_COPY`,
  `CURSOR_POS_PTR`, `OUTPUT_DEV_PTR`.
- **`DRIVE_INIT_HOOK`** at 0x4B08 (the DOS init routine address used by `Drive.cs`).
- **Boot only:** `D<hex>` placeholder names on the 1024 most-written addresses (memory
  *writes* only — reads would include every M1 opcode fetch), and peripheral names for the
  ports the machine touched (see the device map).

## Device map (I/O space)

| Ports | Peripheral |
|---|---|
| 0x000E | Printer |
| 0x0010–0x001F | Disk drive (`DRIVE_PORT`) |
| 0x0020–0x002F | Audio / keyboard latches (`AU_KB_LATCH_PORT`) |
| 0x00D0–0x00DF | DE latches (`DE_LATCH_PORT`) |

Memory: 0x0000–0x5FFF ROM (VZ300 / VZDOS), 0x6800–0x6FFF memory latches, 0x7000–0x77FF video
RAM. The same map is printed in the header of every listing.

## AI configuration

`--ai` is off by default and never fatal. Configuration, first from environment variables,
falling back to a `vzdisasm.config` file (plain `key=value` lines) beside the exe:

| Setting | Env var | Config key | Default |
|---|---|---|---|
| Endpoint | `VZDISASM_AI_URL` | `ai.url=` | `https://api.openai.com/v1` |
| API key | `VZDISASM_AI_KEY` | `ai.key=` | *(required — without it `--ai` warns and continues unannotated)* |
| Model | `VZDISASM_AI_MODEL` | `ai.model=` | `gpt-4o-mini` |

Requests are OpenAI-compatible chat completions (`temperature=0`, 30s timeout): consecutive
listing lines are batched (≤16 lines / ~700 chars) into one request asking for one short comment
per line, in order. Comments are stored as `ai` directives in the sidecar and render as
`; ai: <text>`. Boot-mode runs only annotate lines with `exec >= --ai-min-exec`.

## Known quirks

- Boot runs print the emulator's own `Read from basic program memory …` lines to stdout while
  the BASIC pointers are read. It is GUI-app noise, accepted here; pipe through
  `Select-String -NotMatch 'Read from basic'` if it bothers you.
- `--exec` has no effect offline (there is no execution data); it warns and continues.
- A label line (`NAME:`) only appears in front of an address where a decoded instruction starts;
  an address reached by jumping into the middle of an instruction shows its name in the operand
  text instead.

## Source layout

| File | Role |
|---|---|
| `Program.cs` | Entry point, dispatch, `--help`, exit codes. |
| `CliOptions.cs` | Hand-rolled argument parser; `UsageException`. |
| `Commands.cs` | `disasm` / `regen` / `annotate` implementations. |
| `HeadlessMachine.cs` | Headless boot, disk/program mount, deterministic stop. |
| `BusRecorder.cs` | Records port hits and memory writes from the CPU bus events. |
| `DeviceMap.cs` | Port → peripheral name. |
| `DefaultLabels.cs` | Static RST / VzConstants / drive-hook generated names. |
| `Sidecar.cs` | Sidecar load/save/apply — the source of truth. |
| `RenameFile.cs` | Rename command file parser. |
| `ListingRenderer.cs` | Draws listing text (same columns as the GUI memory view). |
| `VzFileReader.cs` | VzFile header detection and parsing. |
| `ByteArrayMemoryAccessor.cs` | `IMemoryAccessor` over a `byte[]`. |
| `AiAnnotator.cs` | OpenAI-compatible chat-completions client. |