# Feature Plan: Joystick Peripheral & Port Contract

**Goal:** An emulated vz joystick readable with plain `IN A,(port)` Z80 code, driven by a real Windows gamepad (XInput), with a keyboard fallback.

*Status: planning only — no implementation yet. Written 2026-12-17.*

## 1. Hardware reference — what the JSIF redesign tells us

Traced from the KiCad source (rweather/vz200-restoration JSIF, authoritative over the PDF, which names 74LS09/74LS367 while the KiCad uses 74LS08/74LS365):

- **7-wire stick connectors** (J1 right, J2 left): pin 7=A, 6=B, 5=C, 4=D, 3=E, 2/1=F/G.
- **Electrical convention: active-low switches** — each switch line has an R pull-up to +5 V (R1–R5) and an RC filter cap (C1–C9); the switch pulls the line to ground. Logic reads 0 = pressed.
- **Two sticks sharing A–E in parallel** (J1 and J2 pins 3–7 are literally jumpered together); only F/G are per-stick, gated through the 74LS08 by address lines A0–A3.
- **The redesign's logic is incomplete**: the 74LS138 decodes A6=1, A5=0, A4=1 (a $50–$5F window) but most of its outputs are unwired; U3's inputs I1–I4 and outputs O1–O4 are dead; the 74LS08's second AND inputs float; the A/B/C lines are pulled up but never reach any gate input.

**Consequence:** the JSIF is inspiration, not spec. The emulator's contract below copies its *names* (A–G, two sticks), its *electrical polarity* (active-low), and its *decode-don't-care low bits*, but is fully wired on paper.

## 2. The emulated port contract

- **Range $20–$27 → Stick 1 (right), $28–$2F → Stick 2 (left).** All 8 addresses in each half return the same byte — A0–A3 are decode-don't-care, exactly like the real JSIF leaves them unconnected. Reads only; writes are ignored.
- **Active-low, like the real hardware:** bit = 0 means pressed. A driver written for real JSIF hardware works unmodified; an active-high option exists via settings for anything else.

| Bit | Stick 1 / Stick 2 line | XInput (controller 0) | Keyboard fallback |
|---|---|---|---|
| 0 | A — Up | Left-stick up / D-pad up | ↑ |
| 1 | B — Down | Left-stick down / D-pad down | ↓ |
| 2 | C — Left | Left-stick left / D-pad left | ← |
| 3 | D — Right | Left-stick right / D-pad right | → |
| 4 | E — Fire | Button A (0), or right trigger | Space |
| 5 | F — secondary | Button B (1) | Z |
| 6 | G — tertiary | Button X (2) | C |
| 7 | **Controller present** | 1 when the pad is connected, else 0 | 1 when keyboard fallback active |

Z80 usage: `IN A,($20)` for stick 1, `IN A,($28)` for stick 2; test with `BIT n,A` / `JP Z`.

## 3. Emulator integration

**New files** (each needs a `<Compile>` entry in `VzEmulator.csproj`; `Peripherals\Joystick.cs` already exists as an empty stub, csproj line 160):

1. **`Peripherals/IJoystickInput.cs`** — the host-input seam:
   ```csharp
   struct JoystickSnapshot { public bool Up, Down, Left, Right, Fire, F, G; }
   interface IJoystickInput {
       bool IsConnected { get; }              // cheap; safe to call every read
       JoystickSnapshot Read(int stickIndex); // 0 = stick 1, 1 = stick 2
   }
   ```
2. **`Peripherals/XInputJoystickInput.cs`** — P/Invoke `XInputGetState` against `xinput1_4.dll` with fallback to `xinput1_3.dll` (no NuGet; both ship with Windows). `DllNotFoundException`/absent device → `IsConnected = false` and the peripheral silently falls back. Sampling is **lazy — on every port read**, which is faithful to the real hardware (switches are read electrically at IN time) and costs nothing: `XInputGetState` is sub-microsecond and games poll at most a few thousand times a second. Analog-to-digital conversion with a deadzone (0.35 magnitude on left stick) and re-arm hysteresis (0.10) so stick-edge jitter can't machine-gun the bus. Right stick and triggers are unused in v1 (noted as future work).
3. **`Peripherals/KeyboardJoystickInput.cs`** — a static button set updated from `frmMain` `KeyDown`/`KeyUp` (form sets `KeyPreview = true`); reads are polled from the machine thread, so the set is guarded by a lock. Note the arrow keys double as VZ cursor keys — harmless and arguably useful (the cursor moves while the "stick" works).

**Filled-in `Peripherals/Joystick.cs`:** implements `IPeripheral` following `PortLatch`'s shape — `PortRange = ($20, $2F)`, `MemoryRange = null`, `HandlePortRead` builds the byte from an `IJoystickInput` (active-low inversion applied here, so sources never think about polarity; bit 7 set when connected), `HandlePortWrite` is a no-op, `Reset` is a no-op. It holds the active `IJoystickInput`, chosen once at construction from settings.

**`Machine.cs` — the one ordering constraint.** `PeripheralRouter.HandlePortRead` (PeripheralRouter.cs:31-41) stops at the first device whose range matches, *even when that device answers null* — unlike `HandleMemoryRead`, which skips nulls. The AuExtendedGraphicsLatch owns $20–$2F and always answers null on reads. So either:
- **(recommended, 3-line change)** make the port-read loop skip null answers, mirroring the memory-read loop and its comment — then registration order stops mattering; or
- **zero-change alternative:** `router.Add(joystick)` immediately *before* `Add(AuExtendedGraphicsLatch)` in `SetupDevices`.

Either way, writes still fan out to all matching devices, so the Au latch keeps latching normally; nothing else reads $20–$2F today (keyboard is memory-mapped via `InputLatch`, drives own $10–$1F, printer $0E).

**`VzConstants.cs`:** `JoystickPortStart = 0x20`, `JoystickPortEnd = 0x2F`, mirroring the Au latch constants.

## 4. Settings & UI

`EmulatorSettings` gains four keys (existing never-throws key=value pattern):

| Key | Default | Meaning |
|---|---|---|
| `JoystickEnabled` | true | Peripheral attached at all |
| `JoystickSource` | "XInput" | "XInput" or "Keyboard" |
| `JoystickControllerIndex` | 0 | XInput controller slot 0–3 |
| `JoystickActiveLow` | true | Hardware-faithful polarity; false inverts every bit |

UI scope kept minimal for v1: a "Joystick…" menu item on frmMain opening a small dialog (source dropdown, controller index, active-low checkbox), following the existing `frmRomSlots` pattern. The deadzone is a constant, not a setting.

## 5. Test program

`Programs/JoystickTest.bas` — BASIC loop reading `$20`, plotting a block per pressed bit (invert so pressed = lit), with stick 2 read shown in the corner. Lets the feature be exercised without any C# harness beyond the unit tests below.

## 6. Implementation steps

1. EnterWorktree; add `IJoystickInput.cs`, `JoystickSnapshot`; fill `Joystick.cs`; csproj entries.
2. `XInputJoystickInput.cs` + `KeyboardJoystickInput.cs`; frmMain KeyPreview wiring.
3. `Machine.cs` registration + router null-skip (with comment explaining why).
4. `VzConstants.cs`, `EmulatorSettings.cs` keys, frmMain menu item + dialog.
5. `dotnet build VzEmulator.sln -t Compile` after each step (C# 7.3 — no records, no target-typed new, no switch expressions).
6. Scratch console harness (per the established pattern: `dotnet new console` copies of `Joystick.cs`/`IJoystickInput.cs` with a `FakeJoystickInput`, dialect-adjusted): assert bit packing per snapshot, active-low vs. inverted, bit 7 present-flag, and boundary addresses ($1F/$20/$2F/$30) through the real router with a fake Au latch ahead of it, proving the ordering fix.
7. `JoystickTest.bas` sanity check by running the built emulator manually (the app can't be run in the agent environment).

## 7. Open decisions (flagged, defaults chosen)

- **$20–$2F vs the real JSIF's $50–$5F decode:** the redesign's actual hardware window is $50–$5F (A6=1, A5=0, A4=1) but its wiring is incomplete; $20–$2F keeps us inside the vz convention with a verified-clean coexistence story. If JSIF-hardware compatibility ever matters, the range becomes a constant change plus the router fix already planned.
- **Both sticks fully independent** in the emulator, rather than JSIF's parallel-wired A–E — paralleling adds nothing observable to software and loses per-stick fire.
- **No DirectInput support** in v1 (legacy gameport pads); XInput covers everything modern. Future work if wanted.