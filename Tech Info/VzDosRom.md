# VZDOS ROM — disassembly documentation

This document covers the **entire VZDOS ROM**, addresses `0x4000–0x5FFF` (8192 bytes),
as disassembled from `VzEmulator\Roms\VZDOS.ROM`. It is written against the offline listing
produced by the VzDisasm tool (see [Reproducing the listing](#reproducing-the-listing)) and
cross-checked against the kernel ROM (`VZ300.Rom`) and the emulator's device code
(`Drive.cs`, `InputLatch.cs`).

Everything here was verified against ROM bytes. Where a conclusion is inferred rather than
proven, it is marked **(inferred)**; a few genuinely unresolved details are collected in
[Open questions](#open-questions).

---

## 1. ROM layout and file geometry

`VZDOS.ROM` maps at `0x4000`. **File offset = address − 0x4000.**

| Address range | Contents |
|---|---|
| 0x4000–0x4004 | Reserved / entry of the export table |
| 0x4005–0x4044 | Export entry table (21 × `JP nn`, see §5) |
| 0x4047–0x4112 | Initialisation routine (`L4047`) |
| 0x4113–0x423F | Banner and error/prompt strings |
| 0x4241–0x4292 | Error dispatcher (`S4241`) |
| 0x4293–0x432C | RST 10 hook, keyword matcher (`L4293`–`L432F`) |
| 0x432D–0x4370 | Keyword string table |
| 0x4371–0x4390 | Command dispatch table (16 × 2-byte LE) |
| 0x4391–0x52D4 | Command handlers |
| 0x52D5–0x5F31 | STATUS handler + floppy driver routines |
| 0x5F32–0x5F5E | Port-control helpers (`S5F32`, `L5F41`, `L5F52`) |

Full machine memory map (for context):

| Region | Contents |
|---|---|
| 0x0000–0x3FFF | Kernel ROM (`VZ300.Rom`) |
| 0x4000–0x5FFF | VZDOS ROM (this document) |
| 0x6800–0x6FFF | Memory latches (keyboard, AU, DE) |
| 0x7000–0x77FF | Video RAM |
| 0x7800–0x79FF | System work area (variables, hooks) |

### I/O port map

| Ports | Peripheral |
|---|---|
| 0x000E | Printer |
| 0x0010–0x001F | Disk drive |
| 0x0020–0x002F | AU / keyboard latches |
| 0x00D0–0x00DF | DE latches |

---

## 2. Kernel context: how VZDOS is entered

VZDOS is not entered by a call; it interposes itself on the **interpreter** through RST 10.

The kernel interpreter loop (verified in `VZ300.Rom` around `0x1D00–0x1D90`) works like this:

1. `0x1D1E` is the **resume point**: the kernel `CALL S0358` (statement executor), tests the
   result (`OR A; CALL NZ S1DA0`), stores the interpreter stack in `0x78E8`, and restores
   `SP` from it. Any DOS routine that returns cleanly goes back through `0x1D1E`.
2. When the interpreter reaches a statement byte, it looks at `0x1D2C`: it fetches the byte,
   and on `':'` jumps straight into `RST 10` (the `JP` at `0x1D5A`). Other terminators raise
   kernel errors (`JP NZ,L1997`); double-`0` is end of program.
3. `RST 10` (`0x7803`) is a `JP` whose target word lives at `0x7804`. **VZDOS init writes
   `LD (0X7804),0X4293`** (at ROM address 0x40E9), so from then on RST 10 runs DOS's hook
   instead of returning to the kernel.
4. After the hook returns, the kernel continues at `0x1D5B`: `LD DE,0X1D1E; PUSH DE; RET Z;
   SUB 0X80; JP C,L1F21`. So a byte **below 0x80 (ASCII)** takes the kernel's own
   ASCII-statement path at `L1F21`, and a byte **0x80 or above (token)** is dispatched through
   the kernel token table at `0x1822` (2-byte LE entries, index = A − 0x80).

### Program lines and `.vz` files are plain ASCII

Verified byte-for-byte: `SavedFiles\Dos keywords test.vz` contains literal
`DIR` / `SAVE"PAUL"` text, not tokens (its `VzFile` start address sits at bytes 22–23,
little-endian). Booting that `.vz` in the emulator and dumping memory shows the **same plain
ASCII bytes at the program start** (`44 49 52 00` — "DIR" — at 0x7AEC): the kernel leaves DOS
command words as ASCII in RAM. The kernel's own keyword string table (kernel ROM, ~0x1650)
uses the **same encoding as VZDOS's table**: `[first char | 0x80][remaining chars ASCII]`,
`0x80`-terminated.

This is why the RST 10 hook matches **ASCII** keywords against the program bytes: it intercepts
DOS commands that would otherwise fall through the kernel as ordinary ASCII statements.

### The hook's "skip to next statement" helper (kernel `L1D78`)

`L1D78` (kernel ROM) advances HL past line noise and leaves the flags set for the caller:

- `INC HL; LD A,(HL); CP 0X3A; RET NC` — stop at any byte ≥ 0x3A (includes `':'`; the Z flag
  tells the hook to pass `':'` through to the kernel).
- Spaces (0x20) are skipped; control bytes 0x01–0x0A are skipped (looping back to `L1D78`);
  0x00 returns with Z set (end of line → kernel takes over).
- Digits 0x30–0x39 return with Z clear.

So on entry to the hook, HL points at the first significant byte of the next statement.

---

## 3. VZDOS internal layout in detail

### 3.1 Export entry table (0x4005–0x4044)

21 consecutive `JP nn` instructions — VZDOS's public entry points, callable from the kernel
ROM and from VZDOS-internal code that shares the register convention **(inferred from the
targets, which are all routine addresses documented below)**:

| # | Target | Role |
|---|---|---|
| 1 | 0x5F41 | Port control: drive/latch byte out |
| 2 | 0x5F52 | Motor/LED off |
| 3 | 0x4241 | Error dispatcher (`S4241`) |
| 4 | 0x4717 | Record-buffer prepare |
| 5 | 0x4749 | Record-buffer prepare (variant) |
| 6 | 0x4754 | Record-buffer prepare (variant) |
| 7 | 0x4B08 | **Drive init (`DRIVE_INIT_HOOK` — `Drive.cs` intercepts reads here)** |
| 8 | 0x5367 | Command-name reader |
| 9 | 0x53B9 | 2-hex-digit parser |
| 10 | 0x53EA | Head seek |
| 11 | 0x587B | Read-complete handler |
| 12 | 0x58BF | Sector checksum |
| 13 | 0x5913 | Completion poller (status) |
| 14 | 0x5968 | Completion poller (variant) |
| 15 | 0x59A1 | Sector write |
| 16 | 0x5B27 | Seek + status retry wrapper |
| 17 | 0x5EBE | Nested delay |
| 18 | 0x5ECE | Stepper down |
| 19 | 0x5F01 | Stepper up |
| 20 | 0x43B1 | LOAD preparation |
| 21 | 0x446E | SAVE preparation |

### 3.2 Initialisation — `L4047`

Reached by the machine's boot path (VZDOS is entered after the kernel starts). Sequence:

1. `OUT (0X10),0X61` — initial port/latch byte (drive selected, motor off pattern).
2. Sets `IY = (0X78B1) − 0x136` — VZDOS carves a **frame** out of the stack area (see §4);
   checks it does not collide with the 0x8000 page boundary. Failure prints
   `?INSUFFICIENT MEMORY FOR DOS` (0x4144) and `JP L1A19` (kernel error).
3. Publishes workspace pointers: `HL−0x137 → (0X78B1),(0X78D6)`; `−0x32 → (0X78A0)`
   (end of BASIC stack); `−2 → (0X78E8)` (saved interpreter SP); `LD SP,HL`.
4. Initialises the IY frame fields: `+0B = 0x10` (drive select), `+33 = 0x61` (port latch),
   `+38 = 0x11` (step phase), and zeroes a block.
5. `LDIR` 10 bytes from 0x4D5D into `IY+0x43` — the per-record template (directory record
   header).
6. **`LD (0X7804),0X4293`** — installs the RST 10 hook (the key step, §2).
7. `EI`; prints the banner: `LD HL,0X4113; CALL S28A7` — the two bytes at 0x4113–0x4114 are
   ESC codes, then the string at 0x4115: **`DOS BASIC V1.2`**.
8. Checks a 4-byte signature at 0x6000 (`AA 55 E7 18`); on mismatch `JP L1A19` (kernel error),
   otherwise `JP (HL)` into RAM at 0x6004 — the cartridge/user hook VZDOS hands control to.

### 3.3 String tables (verified)

**Errors** (strings; the dispatcher's pointer table is at 0x4122):

| Address | String |
|---|---|
| 0x4144 | ?INSUFFICIENT MEMORY FOR DOS |
| 0x4162 | ?FILE ALREADY EXISTS |
| 0x4177 | ?DIRECTORY FULL |
| 0x4187 | ?DISK WRITE PROTECTED |
| 0x419D | ?FILE NOT OPEN |
| 0x41AC | ?DISK I/O ERROR |
| 0x41BC | ?DISK FULL |
| 0x41C7 | ?FILE ALREADY OPEN |
| 0x41DA | ?UNSUPPORTED DEVICE |
| 0x41EE | ?FILE TYPE MISMATCH |
| 0x4202 | ?FILE NOT FOUND |
| 0x4212 | ?DISK BUFFER FULL |
| 0x4224 | ?ILLEGAL READ |
| 0x4232 | ?ILLEGAL WRITE |

**Prompts** (the byte before each is a control code — CR or ESC — printed with the text):

| Address | String |
|---|---|
| 0x51ED | SOURCE DISK(1/2)? |
| 0x5201 | DESTINATION DISK(1/2)? |
| 0x5285 | INSERT SOURCE DISKETTE |
| 0x529D | (PRESS SPACE WHEN READY) |
| 0x52B8 | INSERT DESTINATION DISKETTE |
| 0x534A | RECORDS FREE |
| 0x5359 | K BYTES FREE |

The printable runs from 0x5452 onward are **bit-bang data patterns, not strings**.

### 3.4 RAM variables used by VZDOS

Named in `VzConstants.cs` (verified names): `OutputLatchAndKbStart` (0x6800),
`StartBasicProgramPtr` (0x78A4), `EndBasicProgramPtr` (0x78F9), `DimVariablesPtr` (0x78FB),
`EndOfBasicStackPtr` (0x78A0), `InterruptHookPtr` (0x78FD), `StartOfInputBufferPtr` (0x79E8),
`CopyOfOutputLatchPtr` (0x783B), `CursorPositionPtr` (0x78A6), `OutputDevicePtr` (0x789C),
`UserExecWordPtr` (0x788E).

Roles inferred from usage (not in VzConstants):

| Address | Inferred role |
|---|---|
| 0x7800–0x7805 | RST hook table (0x7800 RST 08, 0x7803 RST 10 → `JP` with target word at 0x7804, 0x7806 RST 18, 0x7809 RST 20) |
| 0x7820 | pointer to the keyboard input buffer |
| 0x783C | last key code (written by kernel, read by VZDOS wait loops) |
| 0x788E | user exec word |
| 0x7899 | service result |
| 0x78A2 | current operand/word being matched |
| 0x78A7, 0x78A9 | (inferred) load state |
| 0x78AA–0x78AF | busy flag at 0x7AAF (polled before any key wait) |
| 0x78B1, 0x78D6 | workspace pointers (frame allocation) |
| 0x78E6 | kernel state store (0x1D16 area) |
| 0x78E8 | saved interpreter SP (restored at 0x1D28) |
| 0x78EA, 0x78EC | saved operand copies (error path) |
| 0x791B | trace-check pointer |
| 0x7921 | (inferred) |

---

## 4. The IY frame

VZDOS keeps per-command state in a frame hanging off `IY`, allocated from the stack area at
init (§3.2). Verified offsets:

| Offset | Contents |
|---|---|
| +01..+08 | command buffer (8 chars) |
| +09 | command / drive-ID byte (0x42 'B', 0x44 'D', 0x54 'T' observed) |
| +0B | drive select byte (0x10 drive 0, 0x80 drive 1) |
| +0D, +10 | source / destination 2-bit drive modes (from COPY prompts) |
| +0E, +0F | src/dst data pointers |
| +11, +12 | 16-bit work / target track-sector |
| +13 | retry count (0x0A on entry to retry loops) |
| +14 | current physical track |
| +15, +16 | checksum counters (compare against 0x28) |
| +31, +32 | primary buffer pointer |
| +33 | port latch byte for `L5F41`/`L5F52` (0x61 at init) |
| +34, +35 | second buffer pointer |
| +36, +37 | page counters (load path) |
| +38 | step phase (0x11 at init, driven by stepper code) |
| +39 | error / reset flag (non-zero → cleanup via `S5144`) |
| +0x43 | 10-byte directory record template (`LDIR` from 0x4D5D at init) |
| +0x4D | checksum region (`S5B10` stores the byte sum at `IY+0xCD`) |

---

## 5. RST 10 hook — `L4293` — and the keyword matcher

### 5.1 Hook entry (`L4293`)

```
L4293: EXX; LD HL,0X1D5B; POP DE; OR A; SBC HL,DE; PUSH DE; EXX
       JP NZ,L1D78        ; not a statement start → let kernel handle it
       PUSH HL            ; HL = token pointer
       CALL L1D78         ; kernel skip-ahead (§2)
       JR NZ,L42A8        ; DOS command follows
       POP DE; RET        ; nothing there → pass through to kernel
```

The first check compares the popped stack top against `0x1D5B`: the hook only acts when the
interpreter is exactly where RST 10 was called from a statement terminator.

### 5.2 Classification (`L42A8`)

At `L42A8`, A holds the byte the skip-ahead stopped on:

- `OR A; JP P,L42EF` — byte **≤ 0x7F (plain ASCII)**: run the keyword matcher (§5.4). This is
  the normal path — DOS commands in program lines are ASCII text.
- Bytes **≥ 0x80** (kernel tokens): `CP 0X8E; JR NZ,L42A6` — anything but `0x8E` passes straight
  through to the kernel (`POP DE; RET`). A `0x8E` byte falls into `L42B0`:
- `L42B0`: `INC HL`, then classify the *next* byte — `0x00` → `L42C5` (`POP HL; JP L1D78`,
  pass to kernel); `0x20` → loop (skip spaces); `0x22` (`'"'`) → **quoted command**:
  `POP DE; LD BC,0X45DB; DEC HL; EX DE,HL; JR L4326` — jumps to handler 0x45DB with a pointer
  to the quoted string in HL. What precedes a quoted command with an `0x8E` byte is part of the
  same unresolved question as §5.3.

### 5.3 The fallback (`L42C9`)

Reached when the ASCII matcher scans to the table terminator without a hit:

```
L42C9: POP HL            ; the hook-entry HL (pushed at L42A0 — the byte RST 10
       PUSH HL           ;   saw, i.e. the ':' on the colon path)
       INC HL
       LD A,(HL); CP 0X42 ; next byte 'B'?
       JR NZ → next check
       INC HL; LD A,(HL); CP 0X8E ; following byte 0x8E?
       → LD B,6           ; BRUN
       'D' (0x44) + 0x96 → LD B,0X0E   ; COPY
       each: PUSH BC; JR L4315
       otherwise: L42EB — POP HL; JP L1D78 (pass to kernel)
```

So when the ASCII matcher finds nothing, the hook checks the two bytes after the hook-entry
pointer: `B,0x8E` → **BRUN** and `D,0x96` → **COPY**. What `0x8E`/`0x96` represent (residual
token forms of some tokenizer variant) is **unresolved** — no kernel code was found that
loads the keyword string-table address with `LD HL,nn`.

### 5.4 The ASCII matcher (`L42EF`)

```
L42EF: LD DE,0X432D; LD B,0XFF
L42F4: LD C,(HL)          ; first ASCII char of the statement
       EX DE,HL           ; HL = table pointer (DE = program pointer)
L42F6: INC HL; OR (HL); JP P,L42F6   ; scan forward over bytes < 0x80 (record body)
       INC B              ; record index: 0xFF wraps to 0 on the first record
       LD A,(HL); AND 0X7F; JR Z,L42C9   ; hit terminator 0x80 → no match → fallback
       CP C; JR NZ,L42F6  ; first char differs → scan on to the next record
       EX DE,HL; PUSH HL  ; HL = record start, DE = program pointer
L4306: INC DE; LD A,(DE); OR A; JP M,L4315   ; hit next 0x80 → full match → dispatch
       LD C,A; INC HL; LD A,(HL); CP C; JR Z,L4306   ; compare body bytes
       POP HL; JR L42F4   ; body mismatch → next record
```

**Table encoding**: each record is `[first char | 0x80][remaining chars, plain ASCII]`
terminated by `0x80`. The first character is compared **after `AND 0x7F`**, so the masked table
byte matches the plain-ASCII program byte; the body bytes are plain ASCII on both sides.
The scan is seeded at 0x432D but its first `INC HL` starts at **0x432E**, skipping the dummy
record at 0x432D (`C9` = 'I' with no body — never matched). `B` starts at 0xFF and wraps to 0
on the first record found, giving exactly **16 records, B = 0..15**, one per dispatch-table
entry (LOAD = 0 … STATUS = 15).

### 5.5 Dispatch (`L4315` / `L4326`)

```
L4315: LD A,B; POP BC×3; SLA A; LD C,A; LD B,0
       EX DE,HL; LD HL,0X4371; ADD HL,BC; LD C,(HL); INC HL; LD B,(HL)
L4326: LD HL,0X1D1E; PUSH HL; EX DE,HL; INC HL; PUSH BC; RET
```

`L4326` is the common exit: it pushes the interpreter resume point `0x1D1E`, then pushes the
handler address; `RET` pops the handler into PC, so the handler runs with `0x1D1E` beneath it
and returns straight to the kernel when done. HL is left one past the matched token, and
`(0X78A2)` holds the operand word when one was read.

### 5.6 The keyword table and the command set

Keyword table at 0x432E (dummy at 0x432D), dispatch table at 0x4371 — **ROM-verified, 16/16**:

| B | Keyword | Record @ | Handler | Function (summary) |
|---|---|---|---|---|
| 0 | `LOAD` | 0x432E | **0x4391** | Load file from disk (see §8) |
| 1 | `SAVE` | 0x4332 | **0x444E** | Save program/binary to disk (§8) |
| 2 | `OPEN` | 0x4336 | **0x45F5** | Open a random-access file (§7) |
| 3 | `CLOSE` | 0x433A | **0x47DD** | Close an open file (record fetch + `':'` check) |
| 4 | `BSAVE` | 0x433F | **0x4839** | Save a memory block (`':'` scanning) |
| 5 | `BLOAD` | 0x4344 | **0x48C4** | Load a memory block |
| 6 | `BRUN` | 0x4349 | **0x48EF** | `CALL L43B1` (load), then `LD HL,(0X78A4); JP (HL)` — load and run |
| 7 | `DIR` | 0x434D | **0x4906** | Directory listing (§7) |
| 8 | `ERA` | 0x4350 | **0x4994** | Erase a file (catalog record fetch 0x4994–0x4A7F) |
| 9 | `REN` | 0x4353 | **0x4A80** | Rename (writes drive-ID + `':'` into the directory) |
| 10 | `INIT` | 0x4356 | **0x4B08** | Initialise/format a disk — **`DRIVE_INIT_HOOK`**, the address `Drive.cs` watches (§9) |
| 11 | `DRIVE` | 0x435A | **0x4D78** | Drive utilities (0x4D78–0x4D91) |
| 12 | `IN#` | 0x435F | **0x4D92** | Input device select (catalog print 0x4D92–0x4DF6) |
| 13 | `PR#` | 0x4362 | **0x4E64** | Output device select (RST 10-driven scan 0x4E7C–0x4EBA) |
| 14 | `COPY` | 0x4365 | **0x4FFB** | Copy files between disks/prompts (§6.5) |
| 15 | `STATUS` | 0x436A | **0x52D5** | Disk status (free space print 0x5311–0x5348) |

Raw dispatch-table bytes (0x4371–0x4390, little-endian words):

```
91 43 4E 44 F5 45 DD 47 39 48 C4 48 EF 48 06 49
94 49 80 4A 08 4B 78 4D 92 4D 64 4E FB 4F D5 52
```

### 5.7 Error dispatcher (`S4241`)

Entry: error code in A; `(IY+39)` non-zero means "cleanup pending".

1. `PUSH AF; LD A,(IY+39); OR A; CALL NZ,S5144` — `S5144` resets the frame
   (`(0X78FB)`, `(0X78FD)`, `IY+0B = 0x10`, `IY+39 = 0`).
2. `POP AF; OR A; JR Z,L4281` — code 0: clean return.
3. `CP 1; JP L1997` — code 1: hand to the kernel's generic error.
4. `CP 0X11; JR Z,L428A` — code 0x11: `CALL L5F52` (motor off); `LD A,1; EI; JP L1DA0`
   (kernel restart path — hard abort, e.g. keyboard timeout in a wait loop).
5. Codes 2–16: `CALL S20F9`; table at 0x4122, entry = `0x4122 + 2A` (2-byte pointer,
   A×2 into the table); then `CALL L5F52` (motor off), `CALL S28A7` (print string),
   copy `(0X78A2)` → `(0X78EA)`/`(0X78EC)`, `CALL NZ,S0FA7`.
6. `L4281`: `LD BC,0X1A19; LD HL,(0X78E8); JP L1B9A` — restore the interpreter stack and
   report through the kernel.

| Code | Message |
|---|---|
| 2 | ?FILE ALREADY EXISTS |
| 3 | ?DIRECTORY FULL |
| 4 | ?DISK WRITE PROTECTED |
| 5 | ?FILE NOT OPEN |
| 6 | ?DISK I/O ERROR |
| 7 | ?DISK FULL |
| 8 | ?FILE ALREADY OPEN |
| 9, 10 | ?DISK I/O ERROR |
| 11 | ?UNSUPPORTED DEVICE |
| 12 | ?FILE TYPE MISMATCH |
| 13 | ?FILE NOT FOUND |
| 14 | ?DISK BUFFER FULL |
| 15 | ?ILLEGAL READ |
| 16 | ?ILLEGAL WRITE |

---

## 6. Command handlers in detail

### 6.1 `LOAD` (0x4391) and `BRUN` (0x48EF)

Preparation at `L43B1` (export entry #20): `DI; L5F41;` short delay; `CALL L5913` (drive
ready poll); reads status via `IN` (0x02 / 0x0D responses handled). `S43D3` and `L43F3–0x4449`
operate the record buffer; `S4449` writes `00 00` at `(0X78A4)` (clears the program start
pointer). Sector reads use the bit-banged receiver (§9.4) with retries through `L5913`/`L59A1`.

The program-load commit is `L505D–0x5134`: an overlap check (workspace vs program end at
`0x7AE9`), then sixteen `LDIR` pages of 0x80 bytes each, updating `(0X78A4)` as the program
start pointer; `(IY+12/11)` vs `(IY+37/36)` counters close the loop; ends with `CALL S5144`
and `LD BC,0X1A19; JP S1B4D`.

`BRUN` (0x48EF) is `CALL L43B1; LD HL,(0X78A4); JP (HL)` — load, then jump into the program.

### 6.2 `SAVE` (0x444E)

`IN A,(0X13)` first — negative (write-protect) → error. `(IY+09) = 0x54` ('T'). The sector
save loop `L44B3–0x45DA` fills sectors (counters at `(IY+16/15)` up to 0x28), computes the
sector checksum via `L58BF`, pads with 0x80, `LDIR`s from the 0x7E buffer, and retries failed
sectors via `L5913`/`L59A1`. `L489A` aggregates errors (codes 0x11, 0xFFF6 path).

### 6.3 `OPEN` / `CLOSE` / `BSAVE` / `BLOAD` (0x45F5 / 0x47DD / 0x4839 / 0x48C4)

The 0x45DB–0x47xx block is the random-access file machinery: `S4778` is an 8-byte name
matcher, `S47BF` a comparator, `L4717`/`L4749`/`L4754` buffer preparation (0x50-byte `LDIR`
from `(IY+34)`). `CLOSE` (0x47DD) fetches the directory record and validates via `L5367`
(the `':'` check). `BSAVE`/`BLOAD` (0x4839/0x48C4) scan for `':'` separators before driving
the sector engine.

### 6.4 `DIR` / `ERA` / `REN` (0x4906 / 0x4994 / 0x4A80)

`DIR` (0x491B–0x498F): type-0 records end the listing; type 1 skips a 10-byte header; other
types print 10 chars + CR; a STOP-key poll (`0x68EF` bit 4) aborts; delays via `L5EBE`;
15-record directory loop. Record fetching for `ERA` at 0x4994–0x4A7F. `REN` (0x4A80–0x4B07)
writes the new name with drive-ID + `':'` into the directory record.

### 6.5 `COPY` (0x4FFB) and disk-swap prompts

The copy flow prints the drive prompts via `S5168` (§10): `SOURCE DISK(1/2)? ` → `(IY+0D)`,
then `DESTINATION DISK(1/2)? ` → `(IY+10)`, then CR. When both prompts name the **same
drive**, the copy proceeds on that one drive with two swap prompts:

- `S5219` (source == dest check): prints `INSERT SOURCE DISKETTE` (0x5285) and
  `(PRESS SPACE WHEN READY)` (0x529D), waits, stores the key code.
- `S5275` (mirror check): prints `INSERT DESTINATION DISKETTE` (0x52B8) via the same
  space-wait (`L5226`).

Copy tail at `L5000–0x5007`: `LD (0X78A2),DE; RST 10; (IY+39) = 1`. Commit path
`L4FBF–0x4FFA`: writes byte 0x7E (EOF) and recomputes the checksum. `S4FA5`/`S4FBB` are
directory fixups. `S4DF9` fetches records with 0x7E wraparound and the 0x7F sentinel.
`L505D–0x5134` (program-load section, §6.1) is shared with the copy-into-RAM path.

### 6.6 `IN#` / `PR#` / `DRIVE` / `STATUS` (0x4D92 / 0x4E64 / 0x4D78 / 0x52D5)

`S4D84` (drive select from the 2-bit mode) is shared by these and the prompts. `IN#` prints
catalog-adjacent state (0x4D92–0x4DF6); `PR#` runs an RST 10-driven scan (0x4E7C–0x4EBA,
`S4ECA`). `STATUS` (0x52D5) prints free space via `S0FAF` + `.`: the strings
`RECORDS FREE` (0x534A) / `K BYTES FREE` (0x5359) at 0x5311–0x5348.

---

## 7. Directory record structures

The 10-byte record template `LDIR`'d into `IY+0x43` at init comes from 0x4D5D. Related tables
at 0x4D4F–0x4D6F (verified bytes):

```
0x4D4F: 80 80 80 80 80 80 00 ...        ; sector markers
0x4D66: FE 00 0B 06 01 0C 07 02 0D 08 03 0E 09 04 0F 0A 05 FF
                                        ; interleaving / sector-order table (inferred)
```

---

## 8. The floppy driver

### 8.1 Port protocol (as implemented by `Drive.cs` — the emulator's side)

`Drive.cs` is a known-good reference for the protocol (it must not be modified; documented
here as observed):

- **`OUT 0x10`** — control: bit 4 = drive 0 select, bit 7 = drive 1 select, bits 0–3 = stepper
  position cycling the Gray sequence `{1, 9, 8, C, 4, 6, 2, 3}` (4 steps per track, clamped),
  bit 6 = write request (0 = active), bit 5 = write data (samples XOR-combined in pairs).
  A write start skips +2 bytes unless the `inDosInitRoutine` flag is set.
- **`IN 0x11`** — whole-sector read: returns the byte at
  `fileIndex = track*TrackLength + location/8` (clamped to sector).
- **`IN 0x12`** — index/timing line: `lastVal XOR bit 7` every >35 clock cycles; a rising edge
  (value == 0x80) advances `diskLocationOntrack` unless writing.
- **`IN 0x13`** — write-protect: 0x80 when protected, else 0x00.

### 8.2 Drive init — `L4B08` (`DRIVE_INIT_HOOK`)

**This is the address `Drive.cs` watches**: `HandleMemoryRead` at 0x4B08 sets
`inDosInitRoutine = true`, which lets the emulator's sector alignment skip not apply during
format. The routine itself:

1. `DI; L5F41;` delay 0x3E8; `IN (0X13)` (write-protect check).
2. Frame setup; `LDIR` 0x18 bytes from 0x4D4F (sector markers) plus 0x82 zero bytes;
   `(IY+38) = 0x11` (step phase); `L5F01` (step up); delay 0x190.
3. Motor-on loop at `L4B67`; then the **sector read/format loop** `L4B85`/`L4B90`:
   `IN A,(0X12); XOR D; RL C` (GCR-style clock/data recovery), `OUT (0X10),0x20/A`;
   B = 0x9A (byte counter); track target 0x28; retries via `L5ECE`.
4. `L4CF9`: motor off + 0x27 delay. `L4D10`: seek retry via `L53EA`, then a 0xFF scan.
5. Failure paths raise error codes 0x06 (DISK I/O ERROR) or 0x11 (hard abort).

### 8.3 Head seek and steppers

- `L53EA` — seek: compares `(IY+12)` (target track) with `(IY+14)` (current); step **down**
  via `L5ECE` (cap 0x27), step **up** via `L5F01`; `IN (0X11)` to confirm track 0; `IN (0X12)`
  for index timing; DRQ wait at `L5EA4`.
- `L5EBE` — nested delay (BC ms).
- `S5F32` — control nibble out: `OUT (A&0x0F) | (IY+33 & 0xF0)`.
- `L5F41` — drive control: `(IY+38)&0x0F | (IY+33) | (IY+0B) → OUT (0X10)`.
- `L5F52` — motor/LED off: `((IY+33)|0x40)&0x60 → OUT (0X10)`.

### 8.4 Sector receive (bit-banged) — 0x5431–0x587A and 0x5B45–0x5F31

Receive loops spin on `IN (0X11)`/`IN (0X12)` with `JP P` plus `DEC/INC HL` T-state padding;
sync bytes compared are 0x80 / 0x00 / 0xFE / 0xE7 / 0x18 / 0xC3; the sector ID is compared
against `(IY+12)/(IY+11)` at `L574D`/`L57E6`. Retries re-enter at `L5431`/`L5B27`.

### 8.5 Sector write and checksums

- `L59A1` — sector write: checksum via `S5B10` (sum stored `IY+0x4D` → `IY+0xCD`); motor
  select from `(IY+33)` (RES 6); GCR write XOR D to the port; index via `IN (0X12)`;
  B = 0x8C; track 0x28; motor off sets bit 6.
- `S5B10` — checksum over a 0x7F-byte region.
- `L58BF` — sector checksum with RRC/RLC rotate-accumulate; counters `(IY+15/16)` to 0x28.
- `L5B27` — seek + status wrapper: retries with `(IY+13) = 0x0A`, calls `L53EA`, then the
  read at `L5B37`.
- `L5913`/`L5968` — completion pollers (0x0A records × 8, then the 0x01 marker); return
  statuses 0x02 / 0x03 / 0x0D.
- `L587B` — read-complete handler: verifies the checksum and rebuilds the record with
  `(IY+09) + ':'`.

---

## 9. Prompts and keyboard wait

`S5168` (verified listing, 0x5168–0x5191): prints `SOURCE DISK(1/2)? ` (0x51EC: CR + string),
waits via `S5192`, masks the key to 2 bits → `(IY+0D)`; prints `DESTINATION DISK(1/2)? `
(0x5200), waits, → `(IY+10)`; prints CR.

`S5192` — the key-wait core (and `L5239` — its twin used by the swap prompts):

1. `LD A,(0X7AAF); OR A; JR NZ` — spin while the busy flag is set.
2. `DI`; counter `D = 0x10`; `HL = (0X7820)` (input buffer pointer).
3. Wait for `0x6800` bit 7 **low** (`JP M` loop) — keyboard strobe phase.
4. Every 16 waits (`DEC D`), toggle bit 6 (0x40) of `(HL)` — the scan-line strobe toggle.
5. Wait for `0x6800` bit 7 **high** — end of strobe.
6. Key-down detection: bit 2 of `0x68DF` **or** bit 2 of `0x68FD` — neither → `S5144`
   cleanup + error code 0x11 (hard abort).
7. `L51DA`: debounce delay (0x64 via `L5EBE`), then wait for key release by polling
   `0x6800` with bit 7 forced (`OR 0X80; INC A` until non-zero).
8. `EI; RET`, with the drive digit in C ('1'/'2' — selected from `0x68F7` bits 4/1) and the
   key code from `(0X783C)` stored into the buffer on the space-wait path (`L5268–L5274`).

**Emulator fidelity caveat**: on this emulator, `InputLatch.HandleMemoryRead` sets **bit 7 of
any 0x6800-region read to the video-refresh flag** (true when `CurrentRenderLine > 150`), not
to a real key strobe. The ROM's strobe-wait loops (§ step 3/5 above) therefore see a
display-scan-derived signal rather than the hardware key signal. This is a known gap between
ROM behaviour and this emulator's latch, not a decoding question.

---

## 10. Status codes and helpers

- `S032A` — output routine (prints the char in C; used for prompt echo).
- `S28A7` — print string from HL (terminator-driven).
- `L5367`/`S5378` — command-name reader: pads to 8 × 0x20, quote-aware up to 8 chars.
- `L53B9`/`S53C1`/`S53D5` — 2-hex-digit parser (`ADD A,0XC9; CCF` nibble trick).

---

## 11. Open questions

1. **The mystery byte `0x8E`** — it appears in three places: the `L42A8` token check (only
   `0x8E` among tokens is given further treatment), the fallback's second byte (`B,0x8E` →
   BRUN), and nowhere else in matching. What emits a `0x8E` (and its `COPY` companion `0x96`)
   into a program stream is unidentified — no kernel code was found that references the keyword
   string table by address (`LD HL,nn` search over 0x0000–0x1D00 came up empty for the table
   range), so the producer is unknown. The behaviour is documented as observed.
2. **`S20F9`** — kernel helper called by the error dispatcher before message lookup; its
   exact role is not established (context suggests buffer/state fixup).
3. **0x4D66 table** (`FE 00 0B 06 ...`) — byte-for-byte verified, role (sector interleaving
   vs. another index table) inferred only.

---

## 12. Reproducing the listing

All disassembly in this document comes from the offline listing, reproducible from the repo:

```powershell
cd VzDisasm\bin\Debug
# full VZDOS listing (deterministic; .labels sidecar included)
.\VzDisasm.exe disasm ..\..\..\VzEmulator\Roms\VZDOS.ROM --load-at 0x4000 `
    --start 0x4000 --end 0x5FFF --out vzdos-doc.lst

# kernel context around RST 10 (§2)
.\VzDisasm.exe disasm ..\..\..\VzEmulator\Roms\VZ300.Rom --load-at 0 `
    --start 0x1D00 --end 0x1D90 --out kernel-disp.lst
```

The boot-mode listing (`--boot`) additionally records execution counts and port hits, which
corroborate the driver sections (§8) against real bus traffic. See `VzDisasm.md` for the tool
itself.