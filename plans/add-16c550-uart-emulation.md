# Plan — an emulated 16C550 UART

## Context

The machine has no serial device today. `Roms\rs232_v15.ic2` sits in the tree, but a byte-scan of
that 2 KB ROM finds no `IN A,(n)`, `OUT (n),A` or `IN/OUT (C),A` at all: the official RS-232 ROM
exchanges bytes through the **memory-mapped port latch**, not through I/O ports. A 16C550 is
therefore genuinely new hardware for this emulator — a virtual I/O-card in the port space — and it
does not replace or conflict with that ROM's protocol. This plan builds the card; making the old
ROM's latch protocol speak through it is a separate piece of work (noted under Out of scope).

The feature asks in `2026-12-16 Features.md` §6 (bridge serial to a TCP socket) and `feature-ideas.md`
F74 (two linked emulators) both want exactly this device underneath them, and both say so: the router
"already supports adding a device at runtime, so the seam exists". This plan is the device.

Everything below is written against C# 7.3 — no records, no nullable annotations, no switch
expressions, no target-typed `new`. Verify with `dotnet build VzEmulator.sln -t Compile`.

## What the seams are

The machine already has every hook a port-based peripheral needs; nothing in the architecture has
to change, only be used:

- **`IPeripheral`** (`Peripherals\IPeripheral.cs:5-15`): `PortRange` tuple, `HandlePortRead` /
  `HandlePortWrite`, `MemoryRange`, `Reset`. `Printer` is the smallest example — port `0x0E` only
  (`Peripherals\Printer.cs:11`).
- **`PeripheralRouter`** (`Peripherals\PeripheralRouter.cs:31-51`): reads visit devices in
  registration order and stop at the first that answers a read; writes visit *every* device whose
  range matches (`:42-51`), so ranges must not overlap or both devices see the write.
- **Bus events reach the router on the CPU thread**: `Z80dotNetCpuAdapter.OnCpuMemoryAccess`
  (`Z80dotNetCpuAdapter.cs:89-108`) raises `PortAccess`, `Machine.OnCpuBusAccess`
  (`Machine.cs:470-485`) forwards to the router, and `args.Value`/`args.IsComplete` carry the
  result back into the Z80 core. The CPU runs on its own `Task` (`Machine.cs:116-120`), so the
  device must be thread-safe against whatever the far end does.
- **Clock-driven devices** implement `IClockSynced` (`IClockSynced.cs`) and get
  `ProcessClockCycles(args.TStates)` per instruction (`Machine.cs:280-282`). The drive uses this to
  time its sector strobe (`Peripherals\Drive.cs:157`); the UART's baud-rate generator is the same
  shape of problem.
- **Settings** are a static key/value store that never throws (`EmulatorSettings.cs:12-126`) —
  new keys cost six lines each.
- **Reset** is already broadcast: `Machine.ResetMachineState` → `router.Reset()` (`Machine.cs:592-597`).

## The port-space decision

Occupied I/O ranges today:

| Range | Device | Where |
|---|---|---|
| `0x0E` | Printer | `Printer.cs:11` |
| `0x10-0x1F` | Drive | `Drive.cs:94` |
| `0x20-0x2F` | Au extended-graphics latch | `VzConstants.cs:36-37` |
| `0xD0-0xDF` | De extended-graphics latch | `VzConstants.cs:40-41` |

The card claims **eight consecutive ports, default base `0x40` (`0x40-0x47`)** — clear of every
range above, and the classic PC-style decode: `A2-A0` select the register, the base address is the
chip select. Register offset is `address & 0x07`. Base address goes into `VzConstants` as
`UartPortBase = 0x40` *and* into settings, because the whole point of a virtual card is that a
driver written for a different base can be retargeted; one constant plus one settings key is the
entire cost.

**Attached always, link defaults to loopback.** The device claims no memory, its ports overlap
nothing, and an unexercised device costs nothing on the bus — so gating it behind an "enabled"
checkbox adds a UI surface without buying anything. The *link* (below) is what the user configures.

## The device: `Uart16c550 : IPeripheral, IClockSynced`

New file `VzEmulator\Peripherals\Uart16c550.cs`. It is a faithful register machine, not a bit-
shifter: the Z80 never sees timing finer than one `IN`/`OUT`, so the model that matters is the
register set and its side effects.

### Registers (DLAB from LCR bit 7)

| Offset | Read | Write |
|---|---|---|
| 0 | RBR (byte in) | THR (byte out) — or DLL when DLAB=1 |
| 1 | IER | IER — or DLH when DLAB=1 |
| 2 | IIR | FCR |
| 3 | LCR | LCR |
| 4 | MCR | MCR |
| 5 | LSR | — |
| 6 | MSR | — |
| 7 | SCR | SCR |

Behaviour worth pinning down now, because each one is a small decision a half-accurate UART gets
wrong and a VZ driver will trip over:

- **Divisor**: `baud = clock / (16 × divisor)`, clock = 3.5469 MHz (`VzConstants.ClockFrequencyMhz`,
  `VzConstants.cs:45`). Divisor 0 is legal (infinite "baud") and must not divide by zero.
- **FIFO**: 16-byte RX and TX FIFOs, enabled by FCR bit 0. Trigger levels 1/4/8/14 (FCR bits 1-2)
  decide when the RX interrupt and the `DR` bit fire. Writing FCR bit 1 (or the whole 0x06 idiom)
  flushes both FIFOs — the RX flush is a *read*-side event the driver relies on after an error.
- **LSR** (`0x1` DR, `0x2` OE, `0x4` PE, `0x8` FE, `0x10` BI, `0x20` THRE, `0x40` TEMT): reading
  LSR clears BI; OE/PE/FE stay set until cleared by an LSR read followed by FIFO activity (the
  16C550 datasheet behaviour — pick one documented rule and write it in a comment, because the
  real part's error-clear rules are the kind of thing that silently breaks drivers).
- **IIR**: 0x1 timeout, 0x2 THRE, 0x4 RX-ready, 0x6 error-interrupt; bit 6 set (FIFOs enabled),
  bit 7 forced 1. `DR` fires when RX count ≥ trigger; **receiver-timeout** fires when the FIFO is
  non-empty and idle for 4 character times — this is the interrupt drivers use to end a read, so
  it is not optional.
- **IER**: RBR interrupt, THRE interrupt, and the two error sources, ORed to one interrupt output.
  The THRE interrupt clears when IER bit 1 goes low or when DLL/DLH is written — again, drivers
  depend on the exact clear condition.
- **MCR**: loop (MCR bit 4) routes TX back into RX inside the device — that is how the emulator is
  smoke-tested with no far end at all. AFE, DTR/RTS and OUT2 are stored and reported via MSR
  deltas; OUT2 is *not* made a prerequisite for interrupts (vz cards did not wire it that way).

### Timing

`IClockSynced.ProcessClockCycles` accumulates T-states against `16 × divisor` to get one character
time:

- **TX**: THR write moves the byte into the shift register when TX is empty; a complete character
  releases it to the link. `TEMT` is set only when both FIFO and shift register have drained;
  `THRE` when the TX FIFO is empty. This is what makes "write 100 bytes in a loop, read the far end
  dribble out at 9600 baud" work.
- **RX**: the link's queue is admitted to the RX FIFO at character-rate boundaries, not the moment
  a byte arrives — the FIFO fills at the configured baud rate, so a far end that outruns it produces
  an overflow, `OE` set and a dropped byte. That is the flow-control honesty the features doc asks
  for; it costs one counter.
- **Timeout**: the 4-character-time RX idle counter runs off the same accumulator.

Thread model: port access happens on the CPU thread; the transport thread only ever touches the two
link queues, never the register file. One `lock` around register-file mutations is enough — port
access is orders of magnitude slower than the lock, and the lock must never be held across a link
call. (No precedent for lock-free structures exists in this repo; `Keyboard`'s plain `Queue` with
UI-thread-only access is the norm.)

## The far end: `IUartLink`

New file `VzEmulator\Peripherals\UartLink.cs`:

```csharp
public interface IUartLink
{
    bool IsConnected { get; }
    //Called by the device when the CPU writes a byte to THR (after the shift register takes it).
    void Send(byte value);
    //Enqueue from the transport thread; the device drains at baud rate. Returns false when full.
    bool Receive(byte value);
    event EventHandler Disconnected;
}
```

Implementations, cheapest first:

1. **LoopbackLink** — `Send` appends straight to `Receive`'s queue. Zero-config default; also the
   test double for the harness in Verification.
2. **TcpUartLink** — a listener on a host port (default 23, configurable). One client at a time;
   a second client is refused until the first disconnects. This is `2026-12-16 Features.md` §6
   nearly whole: PuTTY or netcat on the far end.
3. **NamedPipeUartLink** — same shape, for wiring to another local process (a second emulator
   instance is F74's problem, not this device's — the pipe is the seam it would use).
4. **FileUartLink** (optional, later) — append TX to a file, tail it for RX. Useful for batch
   runs, and the headless-batch idea (F11) wants it eventually.

All three real transports are non-blocking with bounded queues; a full queue drops with a counter
the serial view can show, never blocks the CPU thread and never throws.

## Wiring it into the machine

In `Machine.SetupDevices` (`Machine.cs:94-114`):

```csharp
private readonly Uart16c550 uart = new Uart16c550(...);
// ...
router.Add(uart);           // added once, next to printer at Machine.cs:103
```

- Clock sync: add `((IClockSynced)uart).ProcessClockCycles(args.TStates);` beside the drive and
  keyboard at `Machine.cs:280-282`, and set `ClockFrequency` in `SetupDevices` like the keyboard
  (`Machine.cs:111-112`).
- Reset: `router.Reset()` already reaches it; `Uart16c550.Reset` clears FIFOs, registers to
  power-on state (DLAB=0, interrupts off, LSR = THRE|TEMT), keeps the link configured but drops any
  half-received byte.
- **Snapshot state**: `GetRegistersAndMachineState` (`Machine.cs:129-168`) serialises only latches.
  Add the UART's register block + FIFOs when snapshots become a feature need (F12/warm-rain); the
  format is versioned by its first byte, so the field can be appended later without breaking old
  states. Noted, not done, in this plan.

## Configuration and UI

- `EmulatorSettings` keys, following the existing never-throws style (`EmulatorSettings.cs:89-93`):
  `UartLink` (`Loopback`|`Tcp`|`Pipe`), `UartTcpPort`, `UartNamedPipe`, `UartBasePort`,
  `UartBaud` (the *host-side* expectation for display; the guest sets its own divisor freely).
- A small **serial window** modeled on `frmPrinterView` + `MachinePresenter`'s printer hookup: two
  read-only streams (RX into the machine, TX out of it), connection status, dropped-byte count.
  Event-driven from the device (`event EventHandler BytesReceived/Sent`), marshalled to the UI
  thread with `Invoke` — the one place in this plan that touches WinForms from a non-CPU thread,
  and it is the low-volume path the printer already established.

## Interrupts — deliberately last

The interrupt architecture today is a single dormant wire: one global `InterruptSource`
(`InterruptSource.cs:6-14`) with `ValueOnDataBus => 0`, registered once (`Z80dotNetCpuAdapter.cs:44`)
with `InterruptMode = 0` (`:45`), and the only writer is the EI-clear at `Machine.cs:296-303`. No
device asserts it; nothing consumes it.

A UART with an interrupt output needs three pieces of plumbing that do not exist yet:

1. **Multiple interrupt sources** — the current `InterruptSource` is one line with no ownership.
   Either make it an OR of registered lines (small change: a list plus `IntLineIsActive`), or add
   an `InterruptController` peripheral the UART raises through an interface.
2. **A vector** — mode 0 executes the byte the source puts on the bus (`ValueOnDataBus`), which can
   only ever be one opcode. Real drivers set IM 2 and use `I` + a vector table; Z80dotNet supports
   IM 2, but the vector table has to live somewhere (a small ROM stub in the extra socket, or
   documented RAM the user's driver reserves).
3. **An agreed contract with drivers** — vector value, who installs the handler, whether the ROM's
   interrupt hook (`VzConstants.InterruptHookPtr`, `VzConstants.cs:14`) is involved.

Until that is settled, the device works perfectly well polled: LSR + IIR in a loop is how most VZ
serial drivers of the era worked anyway, and the loopback smoke test needs nothing. The register
file computes the interrupt *conditions* (THRE-empty, RX-≥-trigger, timeout, error) from day one so
phase 4 is wiring, not rework.

## Out of scope (written down so it is not rediscovered)

- **rs232_v15.ic2 compatibility.** That ROM is latch-protocol, port-less, and would need its own
  adapter device or a protocol shim. The 16C550 card and that ROM are two different machines.
- **Hardware flow control** (CTS/RTS pin emulation end to end). MSR reports deltas; a transport
  that wants RTS-driven pause is a link-level feature for later.
- **The two-instance link** (F74). The named-pipe link is the seam; clocking two machines together
  is the other half of that problem.

## Phases

1. **Device core + loopback + wiring.** `Uart16c550.cs`, `UartLink.cs` (interface + loopback),
   `Machine.cs` wiring, `VzConstants` base address. Shippable and testable with no UI and no
   sockets: a Z80 program in loopback proves the register machine.
2. **Transports + settings.** TCP and named-pipe links, `EmulatorSettings` keys, link selection in
   `SetupDevices`. This is §6 of the features doc done.
3. **Timing.** Baud-rate character clock through `ProcessClockCycles`, RX backpressure and OE,
   receiver timeout, THRE/TEMT drain semantics. Before this phase bytes move "instantly"; after it
   the far end sees honest serial traffic.
4. **Serial window + snapshots.** `frmSerialView`, presenter hookup, UART state in the snapshot
   blob.
5. **(Optional, needs a decision first.)** Interrupts, per the three pieces listed above.

## Verification

- `dotnet build VzEmulator.sln -t Compile` after every phase — the solution has no test project,
  and the app itself cannot be driven from here.
- **Scratch harness** (the established pattern: a `dotnet new console` project with copies of the
  repo files it exercises, dialect-adjusted): copy `Uart16c550.cs` and a two-line `IPeripheral`
  stub into a console project, then drive register sequences and assert — divisor/baud math, FIFO
  fill and trigger levels, FCR flush, LSR bits and their clears, IIR priorities, timeout counter,
  loopback round-trip, and a full-FIFO overflow setting OE. This catches register-machine bugs
  without the GUI.
- **In-app smoke test**: a machine-code program that configures the UART in loopback, sends
  "VZ200 OK\r" and reads it back comparing byte-for-byte — run by hand in the emulator (or
  headless via the `AutoStartCpu = false` path `VzDisasm` uses, `Machine.cs:26-30`) once phases 1
  and 3 land.
- TCP end-to-end: launch, `nc localhost 23`, watch bytes arrive at the configured baud rate, send
  from netcat and watch the VZ-side polling loop pick them up.

## Files

| File | Change |
|---|---|
| `VzEmulator\Peripherals\Uart16c550.cs` | new — the register machine |
| `VzEmulator\Peripherals\UartLink.cs` | new — `IUartLink` + loopback/TCP/pipe implementations |
| `VzEmulator\Machine.cs` | router add, clock-sync call, frequency setup |
| `VzEmulator\VzConstants.cs` | `UartPortBase` |
| `VzEmulator\EmulatorSettings.cs` | link/port/base/baud keys |
| `VzEmulator\frmSerialView.cs` (+ designer/resx) | phase 4 only |
| `VzEmulator\MachinePresenter.cs`, `frmMain` | phase 4 only — open the window, wire events |
| `VzEmulator\InterruptSource.cs` | phase 5 only |