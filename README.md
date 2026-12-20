# VzEmulator Documentation

## Introduction

VzEmulator is a powerful emulator designed for the Z80 microprocessor architecture. It provides a complete environment to run, debug, and interact with Z80 programs and system images.

## Architecture Overview: Core Components

The VzEmulator architecture is centered around a `Machine` class, which acts as the central orchestrator. It manages the lifecycle of the CPU, memory, and all peripheral devices by delegating tasks to specialized interfaces and classes.

### 1. Machine Class

**File Reference:** `C:\git\VzEmulator\VzEmulator\Machine.cs`

**Purpose:**
The `Machine` class is the heart of the emulator. It encapsulates the entire system state, including the CPU instance, memory management, and all peripheral components. Its primary responsibilities are:
*   **Component Aggregation:** Holding references to the `ICpu`, `IMemoryAccessor`, and `PeripheralRouter`, among others.
*   **Initialization:** Responsible for setting up all required devices (CPU, I/O, memory mappings) upon startup.
*   **Execution Flow:** Managing the CPU's execution loop (via `StartCpuTask`) and handling system events.
*   **State Management:** Providing methods to save and load the CPU's state, including register dumps and memory content, ensuring persistence between runs.

**Interaction:**
The `Machine` interacts with all other core components by delegating work. For instance, when the CPU performs a memory access or a port operation, the `Machine` routes the request through the `PeripheralRouter` or the `IMemoryAccessor` based on the context of the request.

### 2. ICPU Interface

**File Reference:** `C:\git\VzEmulator\VzEmulator\ICPU.cs`

**Purpose:**
The `ICpu` interface defines the fundamental contract for the CPU core. It abstracts the low-level details of the specific CPU implementation (e.g., Z80 emulation) and exposes the essential functionality required by the emulator framework.

**Key Contracts:**
*   **Registers:** Defines the set of CPU registers (AF, BC, DE, HL, IX, IY, SP, etc.) and their accessors, which the `Machine` uses to inspect and modify the CPU state.
*   **State Management:** Defines the `CpuState` enum, indicating whether the CPU is stopped, paused, running, or executing a single instruction.
*   **Execution Control:** Provides methods like `ExecuteCall` (for subroutine calls) and `Continue` (to drive the main emulation loop).
*   **Event Handling:** Defines events (`MemoryAccess`, `PortAccess`, `AfterInstructionExecution`, `BeforeInstructionExecution`) that the `Machine` subscribes to, allowing for decoupled event-driven operation.

**Interaction:**
The `Machine` holds an instance of a concrete CPU implementation that adheres to this interface. The `ICpu` acts as the primary endpoint for all CPU-related operations managed by the emulator.

### 3. IMemoryAccessor Interface

**File Reference:** `C:\git\VzEmulator\VzEmulator\IMemoryAccessor.cs`

**Purpose:**
The `IMemoryAccessor` interface separates the *concept* of memory access from the *implementation* of the physical memory (e.g., ROM, RAM). It ensures that the `Machine` can read from and write to memory consistently, regardless of whether it is accessing a ROM bank or a RAM array.

**Key Contracts:**
*   **Indexing:** Implements `IIndexer` to allow memory to be accessed via array-like indexing (e.g., `this[address]`).
*   **Content Management:** Defines methods for retrieving and setting memory content (`GetContents`, `SetContents`) over a specified range.

**Interaction:**
The `Machine` depends on `IMemoryAccessor` to manage the program code and data. When the CPU needs to fetch an instruction or access a data byte, it queries the `Machine`'s `IMemoryAccessor`, which in turn calls the appropriate underlying memory implementation.

### 4. PeripheralRouter Class

**File Reference:** `C:\git\VzEmulator\VzEmulator\Peripherals\PeripheralRouter.cs`

**Purpose:**
The `PeripheralRouter` acts as a central dispatcher for all I/O operations. Its role is to manage a list of all attached peripherals and intelligently route incoming requests (from the CPU or the `Machine`) to the correct device based on the requested address or port range.

**Key Responsibilities:**
*   **Device Registration:** Allows the `Machine` to register new peripheral devices (`Add(IPeripheral)`).
*   **Request Routing:** Contains logic to check if an address or port falls within the defined range of any attached device.
*   **Delegation:** Delegates the actual read/write operation to the specific peripheral instance once the correct device is identified.

**Interaction:**
The `Machine` registers its peripherals with the `PeripheralRouter`. When a bus transaction occurs (e.g., a read from an I/O port or a memory address), the `Machine` passes the request to the `PeripheralRouter`. The `PeripheralRouter` then determines which specific device is responsible for that address/port and calls its relevant handler method (`HandlePortRead`/`HandleMemoryRead`), thereby decoupling the core emulation loop from the specifics of each hardware device.

## Features

*   **Z80 CPU Emulation:** Accurate simulation of Z80 registers, instruction sets, and execution cycles.
*   **Memory Management:** Full support for loading, managing, and saving memory maps.
*   **I/O Support:** Simulated peripherals including Keyboard, Audio Input/Output, and Printer.
*   **Disk Image Support:** Capability to load, save, and manage disk images (`.vz`, `.img` files), including sector reformatting.
*   **Debugging & Tracing:** Tools to inspect CPU registers, memory contents, and trace instruction execution flow.
*   **Performance Monitoring:** Real-time display of metrics like Instructions Per Second (IPS) and clock speed.

*   **Portable Mode:** Drop an empty `portable.txt` next to `VzEmulator.exe` and the app runs portably - `settings.ini`, `Roms\` and saved disks all live beside the exe, so the whole folder can sit on a USB stick or be copied between machines. (On read-only media, settings that cannot be written are simply not saved.)

## Getting Started

1.  **Build/Run:** [Insert specific instructions for building or running the emulator here.]
2.  **Load Programs:** Use the File Management panel to load machine code programs (`.rom`) or disk images (`.vz`/`.img`).
3.  **Start Emulation:** Click the 'Start' button to begin execution.

## Usage Guide

*   **Running:** Start emulation, pause, and resume execution to observe program behavior.
*   **Debugging:** Use the debug tools to step through instructions and inspect the CPU state at any point.
*   **File Operations:** Utilize the File Management features to save current memory states or modify disk images.

## API Overview

The core of the emulator is built around the `Machine` class, which orchestrates the `ICPU` interface for CPU operations and the `IMemoryAccessor` for memory management.

*   **`Machine`:** Manages the overall emulation state and peripheral routing.
*   **`ICPU`:** Defines the contract for Z80 CPU interaction.
*   **`IMemoryAccessor`:** Defines the interface for memory access operations.

For detailed internal implementation, refer to the source code files.

