# Paul's Vz-300 Emulator
An emulator for the 8-bit VZ200/300 Computer 

## Features
### Emulation Core
* Emulate computer keyboard, screen, sound, disk drive, cassette interface
* Speed up or slow down emulation
* Text mode, graphics mode, extended graphics
### Tape & Cassette
* Save and load .vz files (Basic and Machine code)
### Disk Images & File Management
* Save and load .dsk disk image files
* Save and load .scp raw disk files
* Convert between disk formats
* View disk physical layout — which files are where on disk, view disk sectors
* View files on disk image, extract and add files
* Disk editor with checksum recalculation
### BASIC Tools
* Detokenise Basic programs to editable text
* Edit Basic program in memory
* Debug Basic programs — set breakouts, examine/edit variables
### Machine Code & Low-Level Debugging
* Assembler and disassembler
* Debug registers, Basic pointers
* Memory view / edit / search
* Execution profile (most executed addresses)
### State Save & Load
* Save and load memory images (complete snapshot of emulation state)
### Host Integration (Clipboard)
* Copy text from screen
* Paste text in as key presses
* Copy screen as image
### Connectivity & Remote Access
* RS-232 emulation over telnet
* VNC access to VZ300 screen/keyboard
### Library & Browsing
* Folder view: browse a folder of .vz files with instant preview
* Mount a folder of .vz files as a readonly disk

## Screenshots

### Main screen
![](https://raw.githubusercontent.com/PaulAnderson/VzEmulator/master/Screenshots/MainScreen.png)

### Memory Editor
![](https://raw.githubusercontent.com/PaulAnderson/VzEmulator/master/Screenshots/MemoryEditor.png)

### Debug CPU state
![](https://raw.githubusercontent.com/PaulAnderson/VzEmulator/master/Screenshots/CpuState.png)

### Disk Editor
![](https://raw.githubusercontent.com/PaulAnderson/VzEmulator/master/Screenshots/DiskEditor.png)

### Basic Program Editor
 ![](https://raw.githubusercontent.com/PaulAnderson/VzEmulator/master/Screenshots/Basic%20Editor.png)

### Basic Debugger
#### Program & Breakpoints
 ![](https://raw.githubusercontent.com/PaulAnderson/VzEmulator/master/Screenshots/Basic%20Debugger%20Program%20View.png)
#### Variables
 ![](https://raw.githubusercontent.com/PaulAnderson/VzEmulator/master/Screenshots/Basic%20Debugger%20Variables.png)

### Disk Visualiser
#### Logical view - idealised sector representation, showing tracks divided exactly into 16 sectors, and thier data density.
![](https://raw.githubusercontent.com/PaulAnderson/VzEmulator/master/Screenshots/disk%20visualiser%20logical%20view.png)
#### Logical view - as above, and shows sectors allocated to files
![](https://raw.githubusercontent.com/PaulAnderson/VzEmulator/master/Screenshots/disk%20visualiser%20logical%20view%20programs.png)
#### Original Positions - for disks imported from raw flux files (.scp) shows sectors in their original locations, referenced to the index hole.
Note the spiral layout as the original VZ300 Drive used to format this disk did not reference sector 0 to the the index hole.
![](https://raw.githubusercontent.com/PaulAnderson/VzEmulator/master/Screenshots/Disk%20visualiser%20original%20sector%20positions.png)
### Original track length with sector 0 aligned and sector view
As above, but each track is rotated so that sector 0 starts at 12 o'clock. Note ~2 sectors worth of each track is left unrecorded, and track lengths varied. This is for historic interest as does not affect operation. Once a disk is loaded as a .scp and exported a .dsk, the physical layout is lost. Also in this view - hovering the mouse pointer over a sector brings up a preview of that sector's contents.
![](https://raw.githubusercontent.com/PaulAnderson/VzEmulator/master/Screenshots/Disk%20visualiser%20program%20sector%20view.png)

### Disk Browser
This screen allows you to open a disk image or select the current mounted disk and view/extract/add .vz files, as well as view and copy basic programs as text
![](https://raw.githubusercontent.com/PaulAnderson/VzEmulator/master/Screenshots/Disk%20Browser.png)
