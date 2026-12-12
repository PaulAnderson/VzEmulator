# VzEmulator AI Agent Guide

This is a C# Windows Forms application that emulates a VZ-300 computer (a Z80-based microcomputer from the 1980s). This guide will help AI agents understand the codebase structure and key patterns.

## Architecture Overview

The emulator follows a Model-View-Presenter pattern:

- `Machine.cs`: Core emulator model containing all hardware components (CPU, memory, peripherals)
- `MachinePresenter.cs`: Coordinates between UI and machine model, handles user actions
- `frmMain.cs`: Main Windows Forms view implementing `IMachineView`

Key components are organized as:

- `ICpu.cs`: Z80 CPU emulation interface using Konamiman.Z80dotNet
- `/Peripherals/`: Hardware components (keyboard, video, audio, disk drives)
- `/Screen/`: Display rendering (text/graphics modes) 
- `/Debugger/`: Debug tools (memory viewer, drive watcher, instruction tracer)

## Core Patterns

### Hardware Component Integration

Components implement interfaces like `IPeripheral`, `IMemoryAccessor`, `IClockSynced`. The `PeripheralRouter` in `Machine.cs` manages communication between components through port I/O and memory-mapped I/O.

Key peripheral interfaces:
- `IPeripheral`: Base interface defining port/memory ranges and handlers
- `IMemoryAccessor`: Memory read/write operations
- `IClockSynced`: Components that need clock synchronization
- `IMemoryMonitor`: Components that monitor memory changes

The `PeripheralRouter` handles routing of:
- Port reads/writes (I/O space)
- Memory reads/writes (memory-mapped I/O)
- Clock synchronization
- Interrupt signals

### Display System Architecture

The display system consists of multiple layers:
1. `VideoMemory` (0x7000-0x77FF): Memory-mapped display buffer
2. `Renderer`: Base class for video rendering modes:
   - Text mode: 32x16 characters
   - Graphics mode: 128x64 pixels, configurable color modes

#### Graphics Mode Configuration

Graphics modes are controlled by two latch systems:

1. Main Output Latch:
   - Controls basic graphics/text mode switching
   - Set through port 0x6800-0x6FFF

2. Extended Graphics Latch (MC6847 emulation):
   ```csharp
   // Bits control different graphics features
   GM0  = 4   // Graphics Mode bit 0
   GM1  = 8   // Graphics Mode bit 1 (high for VZ compatibility)
   GM2  = 16  // Graphics Mode bit 2
   SG6  = 32  // Semigraphics mode
   ```

3. Bank Switching and Graphics Modes:
   - Supports up to 4 video memory banks (8KB each)
   - Controlled by lower 2 bits of extended latch
   - Required for higher resolution modes
   
   Available modes (selected by GM2,GM1,GM0):
   ```csharp
   Mode 0: CG1 - 64x64   4 colors   (16 bytes/row)
   Mode 1: RG1 - 128x64  2 colors   (16 bytes/row)
   Mode 2: CG2 - 128x64  4 colors   (32 bytes/row)
   Mode 3: RG2 - 128x96  2 colors   (16 bytes/row)
   Mode 4: CG3 - 128x96  4 colors   (32 bytes/row)
   Mode 5: RG3 - 128x192 2 colors   (16 bytes/row)
   Mode 6: CG4 - 128x192 4 colors   (32 bytes/row)
   Mode 7: RG4 - 256x192 2 colors   (32 bytes/row)
   ```

   Memory requirements:
   - CG (Color Graphics) modes: 4 pixels per byte
   - RG (Resolution Graphics) modes: 8 pixels per byte
   - Higher resolutions require bank switching for additional memory

#### Color Palettes
```csharp
// High-resolution mode colors
VZ_BLACK, VZ_BR_GREEN, VZ_BLACK, VZ_BUFF

// Color graphics mode palette
VZ_BR_GREEN, VZ_YELLOW, VZ_BLUE, VZ_RED,
VZ_BUFF, VZ_CYAN, VZ_MAGENTA, VZ_ORANGE
```

### CPU Implementation Architecture

The emulator uses a modular CPU implementation system:

1. Core Interface (`ICpu.cs`):
   - Defines standard Z80 operations
   - Memory and I/O access
   - Register access
   - Interrupt handling
   - Clock synchronization

2. Default Implementation:
   - Uses Konamiman.Z80dotNet library
   - `Z80dotNetCpuAdapter` adapts the library to `ICpu`
   - Handles state management and clock synchronization

3. Adding New CPU Implementations:
   ```csharp
   class NewCpuImplementation : ICpu 
   {
       public IMemoryAccessor Memory { get; set; }
       public IRegisters Registers => /* ... */
       public CpuState State => /* ... */
       // Implement other ICpu members
   }
   ```

### Audio System

Audio implementation in `AudioOut.cs`:
- Uses CSCore audio library
- 22050Hz sample rate, 1 byte per sample
- Supports both speaker and cassette output
- Clock-synchronized for accurate timing
- Configurable through bits in output latch:
  ```csharp
  static readonly (byte, byte) SpeakerBits = (1, 32);
  static readonly (byte, byte) TapeBits = (2, 4);
  ```

### Memory Management

Memory is managed through `IMemoryAccessor` with key regions defined in `VzConstants.cs`:

- 0x0000-0x3FFF: Main ROM
- 0x4000-0x5FFF: Optional DOS ROM
- 0x6000-0xFFFF: RAM

### State Management

Machine state includes:
- ROM/RAM contents
- CPU registers 
- Video memory
- Peripheral states (keyboard, drives)

Use `Machine.ApplyRegistersAndMachineState()` for state snapshots/restoration.

## Key Workflows

### Building & Running

1. Open solution in Visual Studio
2. Build and run in Debug configuration
3. ROM files must be in `/Roms` folder:
   - VZ300.ROM (main ROM)
   - VZDOS.ROM (optional DOS)

### Debugging Tools

The emulator includes several debugging tools:

#### Memory Viewer (`frmMemoryView`)
- Hex editor-style memory inspection
- Real-time memory monitoring
- Search functionality
- Support for both ROM and RAM regions
- Memory cursor and editing capabilities
- Color-coded display for different memory regions

#### CPU Debugger (`frmDebug`)
- Z80 register inspection
- Instruction stepping
- Breakpoint support
- CPU state monitoring

#### Drive Watcher (`frmDriveWatcher`)
- Monitors disk drive operations
- Shows disk read/write activity
- Displays current disk sector information

#### Instruction Tracer
- Logs CPU instructions
- Helps debug program flow
- Can be enabled via `EnableTrace()`

Debug windows can be opened programmatically:
```csharp
internal void DebugRegisters() => new frmDebug(_machine.Cpu, _machine.Memory).Show();
internal void DebugMemory() => new frmMemoryView(_machine.Cpu.Memory).Show();
```

### Loading Programs

Support for various file types:
- .vz files (BASIC programs)
- .dsk disk images 
- .wav cassette images

Use `FileHandler` class for file operations.