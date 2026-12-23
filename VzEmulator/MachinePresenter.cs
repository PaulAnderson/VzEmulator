using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Windows.Forms;
using VzEmulator.Assembler;
using VzEmulator.Debug;
using VzEmulator.Peripherals;
using VzEmulator.Screen;
using VzEmulator.Vnc;

namespace VzEmulator
{
    public class MachinePresenter
    {
        private RomSlots roms;
        private bool dosRomPresent = true;
        //The BASIC window, at most one at a time, with the breakpoint controller it owns.
        private frmBasic _basicWindow;
        private BasicDebuggerController _basicDebuggerController;
        //Per-socket write gates: false keeps a populated socket read-only like masked ROM,
        //true lets the cpu write its development edits straight into the ROM area.
        private readonly bool[] romRegionWritable = { false, false, false };
        private Timer watchTimer;
        private Timer debugTimer;

        private Machine _machine;
        private IMachineView _view;

        private FileIO fileIo;
        private FileHandler fileHandler;
        private FormsGraphicsPainter graphicsPainter;

        public MachinePresenter(Machine machine, IMachineView view)
        {
            _machine = machine;
            _view = view;

            fileIo = FileIO.GetDefaultImplementation();
            fileHandler = new FileHandler(fileIo, machine.Cpu.Memory, machine.VideoMemory);
            roms = RomSlots.CreateDefaults(fileIo.ReadFile);
        }

        public void TestExecRun()
        {
            _machine.SetAfterInstructionExecutionCallback( () => { 
            _machine.Cpu.Registers.AF = 68;
            _machine.Cpu.Registers.BC = 7454;
            _machine.Cpu.Registers.DE = 0x7A00;
            _machine.Cpu.Registers.HL = 0x7Af0;
            _machine.Cpu.Registers.AltAF = 0;
            _machine.Cpu.Registers.AltBC = 0;
            _machine.Cpu.Registers.AltDE = 7515;
            _machine.Cpu.Registers.AltHL = 0;
            _machine.Cpu.Registers.PC = 0x1D37;
            _machine.Cpu.Registers.SP = 0x1D37;
            _machine.Call(0x1D37);
            });
        }

        public void EnableTrace(bool value)
        {
            _machine.TraceEnabled = value;
        }

        internal void Start()
        {
            if (graphicsPainter == null)
            {
                graphicsPainter = new FormsGraphicsPainter(_view.RenderControl, _machine.VideoMemory.Content, _machine.OutputLatch, 0, 33, _machine.AuExtendedGraphicsLatch);
                graphicsPainter.RefreshedEvent += GraphicsPainter_RefreshedEvent;
            }

            ApplyRomImage();

            if (watchTimer == null)
            {
                watchTimer = new Timer { Interval = 500 };
                watchTimer.Tick += (s, a) => {
                    var stats = new MachineStats()
                    {
                        InstructionsPerSecond = (int)(_machine.InstructionCount / (watchTimer.Interval / 1000.0)),
                        ClockCyclesPerSecond = (int)(_machine.ClockCycleCount / (watchTimer.Interval / 1000.0)),
                        FramesPerSecond = graphicsPainter.CurrentFps
                    };
                    _machine.InstructionCount = 0;
                    _machine.ClockCycleCount = 0;

                    _view.UpdateStats(stats);
                };
                watchTimer.Start();
            }
            if (debugTimer == null)
            {
                debugTimer = new Timer { Interval = 500 };
                debugTimer.Tick += (s, a) => {
                    _view.UpdateMCStart(StartMcProgram);
                    _view.UpdateMcEnd(EndMCProgram);
                };
                debugTimer.Start();
            }
        }

        private void GraphicsPainter_RefreshedEvent(object sender, EventArgs e)
        {
            _view.RenderComplete();
        }

        internal void Pause()
        {
            _machine.Pause();
        }

        public void UnPause()
        {
            _machine.StartCpuTask();
        }

        internal void SaveBasicFile(string fileName)
        {
            var StartAddr = _machine.Memory.GetWordAtAddress(VzConstants.StartBasicProgramPtr);
            var EndAddr = _machine.Memory.GetWordAtAddress(VzConstants.EndBasicProgramPtr);
            fileHandler.SaveFile(VzConstants.FileTypeBasic, fileName, StartAddr, EndAddr);
        }

        internal void JumpToUsrExec()
        {
            _machine.JumpToUsrExec();
        }

        internal void DebugRegisters()
        {
            var frm = new frmDebug(_machine.Cpu, _machine.Memory);
            frm.Show();
        }

        internal void DebugMemory()
        {
            var frm2 = new frmMemoryView(_machine.Cpu.Memory);
            frm2.Show();
        }
        internal void EditDisk(byte driveNo)
        {
            //todo select disk to edit
            var frm2 = new frmMemoryView(driveNo == 1 ? _machine.Drive.Disk0 : _machine.Drive.Disk1,$"Edit disk in drive #{driveNo}");
            frm2.Show();
        }

        internal void SetMemory( int startAddress, byte[] content)
        {
            _machine.Cpu.Memory.SetContents(startAddress, content);
        }

        public void ApplySnapshot(byte[] snapShot)
        {
            _machine.StopCpuAfterNextInstruction();

            var z80 = _machine.Cpu;

            while (z80.State == CpuState.Running)
                System.Threading.Thread.Sleep(0);

            //Read image
            var snapshotSize = _machine.ApplyRegistersAndMachineState(_machine.Cpu, snapShot);
            _machine.Cpu.Memory.SetContents(0, new byte[0x10000]); //clear memory
            _machine.Cpu.Memory.SetContents(0, snapShot, snapshotSize - 1, 0x10000);

            //Refresh video memory
            _machine.VideoMemory.UpdateVideoMemoryFromMainMemory();

            _machine.StartCpuTask();
        }

        public void LoadImage(string fileName)
        {
            _machine.StopCpuAfterNextInstruction();

            var z80 = _machine.Cpu;

            while (z80.State == CpuState.Running)
                System.Threading.Thread.Sleep(0);

            //Read image
            var image = fileIo.ReadFile(fileName);
            var romImage = roms.BuildImage(dosRomPresent);
            _machine.Cpu.Memory.SetContents(0, image); //todo don't read in the first 256 bytes, these are used for storing register since they are ROM in the VZ anyway

            //Set register values
            _machine.LoadRegistersFromMemory(z80);

            //re-load rom
            z80.Memory.SetContents(0, romImage, 0, 256);

            //Refresh video memory
            _machine.VideoMemory.UpdateVideoMemoryFromMainMemory();

            _machine.StartCpuTask();
        }

        public void SaveImage(string fileName)
        {
            _machine.SetAfterInstructionExecutionCallback(() =>
            {
                //Save registers to memory
                _machine.SaveRegistersToMemory(_machine.Cpu);
                _machine.LoadRegistersFromMemory(_machine.Cpu);

                //Write memory to file
                fileIo.WriteFile(fileName, _machine.Cpu.Memory.GetContents(0, 0xFFFF));

                //re-copy the ROM image over the locations the register values were written to
                _machine.Cpu.Memory.SetContents(0, roms.BuildImage(dosRomPresent));
            });
        }

        public void KeyDown(int keyValue, Keys keyData)
        {
            _machine.Keyboard.SetKeyState(new Keyboard.KeyState(keyValue, keyData));

            //trigger interrupt early to handle keys fast
            //_machine.IntSource.IsEnabled = true;
        }
        public void KeyUp(Keys keyData)
        {
            _machine.Keyboard.SetKeyState(new Keyboard.KeyState(null, keyData));
        }

        public void SaveMcFile(string fileName)
        {
            var StartAddr = StartMcProgram;
            var EndAddr = EndMCProgram;
            fileHandler.SaveFile(VzConstants.FileTypeMC, fileName, StartAddr, EndAddr);
        }

        public ushort EndMCProgram { get; set; }
        public ushort StartMcProgram {
            get
            {
                return _machine.Memory.GetWordAtAddress(VzConstants.UserExecWordPtr);
            }
            set
            {
                _machine.Memory.SetWordAtAddress(VzConstants.UserExecWordPtr, value);
            }
        }

        public bool SoundEnabled { set {
                _machine.SoundEnabled = value;
            } }
        public bool CassetteSoundStreamEnabled { set
            {
                _machine.SoundOutput.MixStream2 = value;
            } }
        public bool SoundTestTone { set {
                _machine.SoundTestTone = value;
            } }

        public AddressRange LoadFile(string fileName)
        {
            var addressRange = fileHandler.LoadFile(fileName);
            StartMcProgram = addressRange.Start;
            EndMCProgram = addressRange.End;
            return addressRange;
        }

        //The drive number the interface and the menus use is one-based, as it always has
        //been; the drive itself counts from zero.
        public void SaveDiskImage(string fileName, int driveNo = 1, bool reFormat = false)
        {
            _machine.Drive.SaveDiskImage(fileName, driveNo - 1, reFormat);
            //A save hands the medium its autosave target, even when it arrived without
            //one - the blank disk the machine boots with, for instance. From here the
            //file just written takes every completed sector write, so files added later
            //persist without another save being made. Autosave off means off: the menu
            //toggle's answer is respected here too. A flux medium's EnableAutosave is
            //the documented no-op, so a capture written out as a .dsk stays in memory.
            if (EmulatorSettings.AutosaveDisks)
                _machine.Drive.EnableAutosave(fileName, driveNo - 1);
        }

        //Arm or disarm per-sector autosave on both drives, wherever a mounted medium has a
        //file to write back to - the menu toggle's whole job. A medium with no file of its
        //own (a folder mount, a memory-only load) is simply skipped.
        public void SetAutosave(bool enabled)
        {
            for (var driveIndex = 0; driveIndex < 2; driveIndex++)
            {
                if (enabled)
                {
                    var fileName = _machine.Drive.ImageFileName(driveIndex);
                    if (fileName != null)
                        _machine.Drive.EnableAutosave(fileName, driveIndex);
                }
                else
                {
                    _machine.Drive.DisableAutosave(driveIndex);
                }
            }
        }

        //The RS-232 link currently armed, if any. Owned here, not by the Machine: the
        //Machine knows the device, the presenter knows the wire.
        private Rs232Link rs232Link;

        //Peer connect/disconnect notices, raised on the transport thread - the caller
        //must marshal to its own thread before showing them.
        public event Action<string> Rs232PeerStatus;

        //Arm or disarm the virtual RS-232 bridge. The synchronous outcome comes back
        //as a status line for the caller to show (listening, disabled, port taken);
        //later peer events arrive through Rs232PeerStatus instead.
        public string SetRs232Enabled(bool enabled)
        {
            if (!enabled)
            {
                ShutdownRs232();
                return "Virtual RS-232 disabled.";
            }
            if (rs232Link != null)
                return "Virtual RS-232 is already enabled.";

            var port = EmulatorSettings.Rs232TcpPort;
            var link = string.Equals(EmulatorSettings.Rs232Mode, "Client", StringComparison.OrdinalIgnoreCase)
                ? (Rs232Link)new TcpClientRs232Link(EmulatorSettings.Rs232TcpHost, port)
                : new TcpServerRs232Link(port);

            link.Connected += (s, e) => OnRs232Peer("RS-232: terminal connected.");
            link.Disconnected += (s, e) => OnRs232Peer("RS-232: terminal disconnected.");
            link.Open();

            var server = link as TcpServerRs232Link;
            if (server != null && server.ListenFailed)
            {
                //The port could not be bound, so there is nothing to bridge to: take
                //the link back apart and let the menu be toggled again after the
                //port setting is changed.
                link.Close();
                return $"Could not listen on port {port}. The port may already be in use - change Rs232TcpPort and try again.";
            }

            _machine.AttachRs232(new Rs232Device(_machine.Cpu.Memory, link));
            rs232Link = link;
            return server != null
                ? $"Virtual RS-232 listening on port {port} - connect a terminal (netcat, PuTTY) to it."
                : $"Virtual RS-232 connecting to {EmulatorSettings.Rs232TcpHost}:{port}...";
        }

        //Disarm the bridge and stop its threads. Idempotent, and safe to call from a
        //form close: the link closes its socket first, so its threads unblock quickly
        //and their joins time out at a second each at worst.
        public void ShutdownRs232()
        {
            var link = rs232Link;
            rs232Link = null;
            _machine.DetachRs232();
            if (link != null)
                link.Close();
        }

        //Whether a link is currently armed. The menu checkbox mirrors this, so a bind
        //that could not be taken can put the checkbox back where it belongs.
        public bool Rs232Armed
        {
            get { return rs232Link != null; }
        }

        private void OnRs232Peer(string message)
        {
            var handler = Rs232PeerStatus;
            if (handler != null) handler(message);
        }

        //The VNC server currently running, if any. Owned here, not by the form: the
        //presenter starts and stops it from menu handlers and form close alike, and
        //re-raises its client events for the UI to marshal.
        private VncController vnc;

        //VNC client connect/disconnect notices, raised on the server's network
        //threads - the caller must marshal to its own thread before showing them.
        public event Action<string> VncClientConnected;
        public event Action VncClientDisconnected;

        //Start or stop the VNC server. Returns false when the port could not be
        //bound (the menu checkbox should then be put back); a failure never throws.
        public bool SetVncEnabled(bool enabled)
        {
            if (!enabled)
            {
                ShutdownVnc();
                return true;
            }
            if (vnc != null && vnc.IsRunning)
                return true;

            try
            {
                vnc = new VncController(_machine);
                vnc.ClientConnected += description =>
                {
                    var handler = VncClientConnected;
                    if (handler != null) handler(description);
                };
                vnc.ClientDisconnected += () =>
                {
                    var handler = VncClientDisconnected;
                    if (handler != null) handler();
                };
                vnc.Start(EmulatorSettings.VncBind, EmulatorSettings.VncPort);
                return true;
            }
            catch (SocketException)
            {
                vnc = null; //start failed; nothing to shut down
                return false;
            }
        }

        //Stop the server and join its threads. Idempotent, and safe to call from a
        //form close: the listener closes first, so client threads unblock quickly.
        public void ShutdownVnc()
        {
            var controller = vnc;
            vnc = null;
            if (controller != null)
                controller.Stop();
        }

        //Whether the server is currently running. The menu checkbox mirrors this, so
        //a bind that could not be taken can put the checkbox back where it belongs.
        public bool VncRunning
        {
            get { return vnc != null && vnc.IsRunning; }
        }

        //Whether a drive's medium differs from the file it was mounted from, and the name
        //of that file if it has one - the exit prompt's questions.
        public bool HasUnsavedChanges(int driveNo)
        {
            return _machine.Drive.HasUnsavedChanges(driveNo - 1);
        }
        public string ImageFileName(int driveNo)
        {
            return _machine.Drive.ImageFileName(driveNo - 1);
        }

        //The drive currently mounted, so a watcher can show the machine's disk state as it is
        //now rather than only the events it has raised.
        public IDrive Drive => _machine.Drive;

        //What the mount-choice dialog decided for an image that is not a standard .dsk.
        private enum MountChoice { Convert, MemoryOnly, Cancel }

        //Mount an image, on a chosen drive, and say in one line what happened - whether
        //writes persist by themselves now or only through an explicit save. The status
        //line is the caller's to display.
        public string LoadDiskImage(string fileName, int driveNo = 1)
        {
            var fileContents = File.ReadAllBytes(fileName);

            //Check the image before it mounts: geometry, headers, checksums, and whatever
            //the scan cannot place. When something is wrong the user sees the list and
            //chooses - mount it anyway, recover the sectors that still verify into a
            //clean rebuild, or stop - before the mount proceeds into the import and
            //conversion dialogs.
            if (EmulatorSettings.ValidateDisksOnMount)
            {
                var report = DiskImageValidator.Validate(fileContents, fileName);
                if (report.WorstSeverity >= DiskFindingSeverity.Warning)
                {
                    var answer = ConfirmMount(report, fileName);
                    if (answer == DiskMountChoice.Cancel)
                        return null;
                    if (answer == DiskMountChoice.Recover)
                    {
                        var repaired = DiskImageValidator.Repair(fileContents, fileName);
                        if (repaired != null)
                        {
                            //The rebuilt copy stands in for the file, in memory only:
                            //the file it came from no longer describes what is mounted.
                            _machine.UseFluxDrives(false);
                            _machine.Drive.LoadDiskImage(repaired, fileName, driveNo - 1);
                            var recovered = report.RecoverableSectors.Count;
                            return recovered > 0
                                ? $"Recovery mode rebuilt {recovered} verified sectors into a clean disk image and mounted it in drive {driveNo} in memory only - save it as a standard .dsk to persist changes."
                                : $"Repaired {Path.GetFileName(fileName)} and mounted the rebuilt copy in drive {driveNo} in memory only - save it as a standard .dsk to persist changes.";
                        }
                        MessageBox.Show("Recovery mode could not find a single sector that verifies cleanly. It will be mounted as it stands.",
                            "Recovery failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }

            //A flux capture is mounted from the file itself, so the name it reports and the
            //media-changed event it raises come from one path. A disk image that needed
            //inspecting or repairing is mounted from the bytes the import produced, named
            //after the file it came from.
            if (ScpImage.IsScpFormat(fileContents))
                return LoadFluxCapture(fileName, fileContents, driveNo);

            //A standard image mounts against its own file: the standard size, or
            //the stock size wearing an all-zero trailing gap. Disk decides, and
            //saves keep whatever shape the file started in.
            var originalIsStandard = Peripherals.Disk.IsStandardImage(fileContents);
            fileContents = InspectSectorImage(fileName, fileContents);
            if (fileContents == null)
                return null; //the user called the import off

            if (originalIsStandard)
            {
                //A standard .dsk: the file on disk is a valid target for the machine's
                //own writes, so autosave can be armed straight away.
                _machine.UseFluxDrives(false);
                _machine.Drive.LoadDiskImage(fileContents, fileName, driveNo - 1);
                if (EmulatorSettings.AutosaveDisks)
                {
                    _machine.Drive.EnableAutosave(fileName, driveNo - 1);
                    return $"Opened {Path.GetFileName(fileName)} in drive {driveNo}. Autosave is on - completed sector writes go straight back to the file.";
                }
                return $"Opened {Path.GetFileName(fileName)} in drive {driveNo}. In memory only - save it to persist changes.";
            }

            //Anything else - a flat image, an odd geometry, a repaired one - has no file
            //the machine can save back to as it stands. The user chooses.
            var choice = OfferConvertOrMemory(fileName);
            if (choice == MountChoice.Cancel)
                return null;

            _machine.UseFluxDrives(false);
            if (choice == MountChoice.MemoryOnly)
            {
                _machine.Drive.LoadDiskImage(fileContents, fileName, driveNo - 1);
                return $"Opened {Path.GetFileName(fileName)} in drive {driveNo} in memory only - save it as a standard .dsk to persist changes.";
            }

            var dskFileName = AskForConvertedDiskName(fileName);
            if (dskFileName == null)
                return null;
            WriteFileAtomically(dskFileName, fileContents);
            _machine.Drive.LoadDiskImage(fileContents, dskFileName, driveNo - 1);
            _machine.Drive.EnableAutosave(dskFileName, driveNo - 1);
            return $"Converted {Path.GetFileName(fileName)} to {Path.GetFileName(dskFileName)} and mounted it in drive {driveNo}. Autosave is on.";
        }

        //A capture that is not being converted is mounted as it stands, on the flux drive,
        //where nothing persists but a whole-medium save: the capture is a read-only
        //witness of the original disk, and the medium counts as unsaved from the moment
        //it goes in.
        private string LoadFluxCapture(string fileName, byte[] fileContents, int driveNo)
        {
            var choice = OfferConvertOrMemory(fileName);
            if (choice == MountChoice.Cancel)
                return null;
            if (choice == MountChoice.MemoryOnly)
            {
                _machine.UseFluxDrives(true);
                _machine.Drive.LoadDiskImage(fileName, driveNo - 1);
                return $"Opened {Path.GetFileName(fileName)} in drive {driveNo} as a flux capture in memory. Save Disk Image writes it back as a .dsk; nothing persists until then.";
            }

            var dskFileName = AskForConvertedDiskName(fileName);
            if (dskFileName == null)
                return null;
            try
            {
                ConvertFluxCaptureToDisk(fileContents, dskFileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Conversion failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return null;
            }
            var converted = File.ReadAllBytes(dskFileName);
            _machine.UseFluxDrives(false);
            _machine.Drive.LoadDiskImage(converted, dskFileName, driveNo - 1);
            _machine.Drive.EnableAutosave(dskFileName, driveNo - 1);
            return $"Converted {Path.GetFileName(fileName)} to {Path.GetFileName(dskFileName)} and mounted it in drive {driveNo}. Autosave is on.";
        }

        //What a non-standard image means for persistence: it has no file a running machine
        //can be saved back to as it stands. Yes converts it to a standard .dsk now, which
        //mounts the converted file with autosave armed; No mounts it as it stands, in
        //memory only; Cancel abandons the mount.
        private MountChoice OfferConvertOrMemory(string fileName)
        {
            var answer = MessageBox.Show(
                string.Format("{0} is not a standard disk image, so a running machine cannot save its changes back to it sector by sector. A standard image is 99,184 bytes, or 99,200 bytes whose last 16 bytes are all zero.\n\nYes converts it to a standard .dsk now and mounts that, with autosave on.\nNo mounts it as it stands, in memory only - changes are kept only if you save them to a standard .dsk yourself.",
                    Path.GetFileName(fileName)),
                "Non-standard disk image", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (answer == DialogResult.Yes) return MountChoice.Convert;
            if (answer == DialogResult.No) return MountChoice.MemoryOnly;
            return MountChoice.Cancel;
        }

        //Where the converted image goes. Offered the image's own name, made into a .dsk.
        private string AskForConvertedDiskName(string fileName)
        {
            var saveDlg = new SaveFileDialog()
            {
                AddExtension = true,
                DefaultExt = "dsk",
                Filter = "Disk images (*.dsk)|*.dsk",
                FileName = Path.GetFileNameWithoutExtension(fileName) + ".dsk"
            };
            return saveDlg.ShowDialog() == DialogResult.OK ? saveDlg.FileName : null;
        }

        //Decode a capture to sectors and write it as a disk image, refusing to drop
        //anything - the same analysis the conversion menu item runs, so the two cannot
        //disagree. A two-sided capture asks which surface to keep.
        private void ConvertFluxCaptureToDisk(byte[] scpContents, string dskFileName)
        {
            var image = new ScpImage(scpContents);
            var side = 0;
            if (image.SidesPresent > 1)
            {
                side = MessageBox.Show(
                    text: "This capture holds both sides of the disk. Keep side 0? Choose No to keep side 1 instead.",
                    caption: "Two-sided capture",
                    buttons: MessageBoxButtons.YesNo,
                    icon: MessageBoxIcon.Question) == DialogResult.Yes ? 0 : 1;
            }
            var medium = new FluxDisk(image, side);
            var report = DiskConverter.Analyse(medium);
            if (!report.Writable)
                throw new Exception(report.Summary);
            DiskConverter.WriteDiskImage(medium, dskFileName);
        }

        //A whole-file write that cannot leave the target half-written: the bytes go to a
        //temp file, which replaces the target in one move when it is complete.
        private static void WriteFileAtomically(string path, byte[] contents)
        {
            var tempPath = path + ".tmp";
            using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write))
            {
                stream.Write(contents, 0, contents.Length);
            }
            if (File.Exists(path))
                File.Replace(tempPath, path, null);
            else
                File.Move(tempPath, path);
        }

        //What a disk image import checks and offers before mounting: the CR damage a
        //text-mode transfer leaves, with a repair the user can accept, and the flat
        //sector-data image, whose assumed sector order the user confirms on a dialog.
        //Returns the bytes to mount, or null when the user cancelled.
        private byte[] InspectSectorImage(string fileName, byte[] fileContents)
        {
            var insertedCrs = DiskImageImport.DetectCrlfInsertions(fileContents);
            if (insertedCrs.HasValue)
            {
                var answer = MessageBox.Show(
                    string.Format("{0} contains {1} stray CR (0x0D) bytes, each sitting immediately before an LF (0x0A) byte. The image appears to have been copied in text mode, which corrupts every sector header that contains a 0x0A byte.\n\nAuto-repair the image by removing the inserted CRs and rebuilding it as a standard disk image?",
                        Path.GetFileName(fileName), insertedCrs.Value),
                    "Disk image damage found", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (answer == DialogResult.Yes)
                {
                    var repaired = DiskImageImport.RepairCrlfImage(fileContents);
                    if (repaired == null)
                        MessageBox.Show("The image could not be repaired - its sectors did not parse cleanly after the inserted CRs were removed. It will be mounted as it stands.",
                            "Repair failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    else
                        fileContents = repaired;
                }
            }

            if (DiskImageImport.IsFlatSectorImage(fileContents))
            {
                using (var dialog = new frmFlatDiskImport(fileContents, Path.GetFileName(fileName)))
                {
                    if (dialog.ShowDialog() != DialogResult.OK)
                        return null;
                    fileContents = dialog.BuildSlotImage();
                }
            }
            return fileContents;
        }

        //F10: mount a folder of .vz files as a CP-M-DOS disk. The folder is synthesised
        //into a complete sector image and mounted the same way LoadDiskImage mounts a .dsk,
        //swapping in the sector drive if the machine is on flux drives. The image has no
        //file of its own, so nothing autosaves: writes count as unsaved until an explicit
        //save gives them a file.
        public FolderDiskMount MountFolderAsDisk(string folderPath, int driveNo = 1)
        {
            var mount = FolderDiskBuilder.Build(folderPath);
            _machine.UseFluxDrives(false);
            _machine.Drive.LoadDiskImage(mount.Image, driveNo - 1);
            return mount;
        }

        //Convert a flux capture to a disk image, or a disk image to a flux capture, without
        //running the machine. The summary is returned so the caller can say what happened.
        //The layout is shown whatever the result, and the bytes that did not decode are shown
        //marked when a capture cannot be written completely.
        internal string ConvertDiskImage(string inputFileName, string outputFileName, bool writePartial = false, int side = -1)
        {
            if (!ScpImage.IsScpFile(inputFileName))
            {
                //The bytes of a disk image describe transitions, so this direction always works.
                DiskConverter.WriteFluxImage(inputFileName, outputFileName);
                return $"Wrote {Path.GetFileName(outputFileName)} as a SuperCard Pro flux capture.";
            }

            var image = new ScpImage(File.ReadAllBytes(inputFileName));
            var medium = new FluxDisk(image, side);
            var report = DiskConverter.Analyse(medium);
            var layoutView = new frmDiskLayout(report, $"Disk layout of {Path.GetFileName(inputFileName)}");
            layoutView.Show();
            if (report.Writable)
            {
                DiskConverter.WriteDiskImage(medium, outputFileName);
                return report.Summary;
            }

            var byteView = new frmMemoryView(medium, $"Flux image {Path.GetFileName(inputFileName)}, data that did not decode is marked");
            byteView.MarkAddresses(report.MarkAddresses);
            byteView.Show();
            if (!writePartial)
                return report.Summary;
            var sectorsWritten = DiskConverter.WriteDiskImage(medium, outputFileName);
            return DiskConverter.PartialSummary(report, sectorsWritten);
        }

        //How many surfaces a file holds, so the caller can ask which one to keep.
        internal int DiskSidesPresent(string fileName)
        {
            if (!ScpImage.IsScpFile(fileName))
                return 1;
            return new ScpImage(File.ReadAllBytes(fileName)).SidesPresent;
        }

        //Read every program a disk image holds back out as .vz files with standard headers,
        //the way disktools/vzdsk2vz.py does. A .scp is decoded to sectors first, so the weak
        //sectors the flux recovery rebuilds are recoverable the same way a .dsk is.
        internal string ExtractVzPrograms(string inputFileName, string outputFolder, int side = 0)
        {
            byte[] image;
            if (ScpImage.IsScpFile(inputFileName))
            {
                image = new FluxDisk(new ScpImage(File.ReadAllBytes(inputFileName)), side).DecodedContents;
            }
            else
            {
                image = File.ReadAllBytes(inputFileName);
            }
            var files = VzExtractor.Extract(image);
            if (files.Count == 0)
                return $"No programs found in {Path.GetFileName(inputFileName)}.";
            Directory.CreateDirectory(outputFolder);
            foreach (var file in files)
            {
                File.WriteAllBytes(Path.Combine(outputFolder, file.FileName), file.Contents);
            }
            var basicCount = files.Count(f => f.VzType == 0xF0);
            return $"Extracted {files.Count} files to {Path.GetFileName(outputFolder)}: "
                + $"{basicCount} BASIC, {files.Count - basicCount} binary.";
        }

        //The layout of the disk in a drive, whether it is a disk image or a flux capture.
        internal void ShowDiskLayout(byte driveNo)
        {
            var medium = driveNo == 1 ? _machine.Drive.Disk0 : _machine.Drive.Disk1;
            var layoutView = new frmDiskLayout(DiskConverter.Layout(medium), $"Disk layout, drive #{driveNo}");
            layoutView.Show();
        }

        //What the mount gate's findings dialog decided: mount as it stands, mount a
        //rebuilt copy, or abandon the mount. Modal - the mount waits on the answer.
        private DiskMountChoice ConfirmMount(DiskValidationReport report, string fileName)
        {
            using (var dialog = new frmDiskValidation(report, Path.GetFileName(fileName)))
            {
                dialog.ShowDialog();
                return dialog.Choice;
            }
        }

        //Validate a disk image file without mounting it: the same checks and the same
        //list, with no mount choice - the dialog just closes. The summary is returned
        //for the status line.
        public string ValidateDiskImage(string fileName)
        {
            var report = DiskImageValidator.Validate(File.ReadAllBytes(fileName), fileName);
            var dialog = new frmDiskValidation(report, Path.GetFileName(fileName), false);
            dialog.Show();
            return report.Summary;
        }

        //The disk browser: browse and edit the directory tree of a disk image file or a
        //drive-mounted medium. File mode opens a .dsk or .scp and edits its bytes; drive
        //mode edits the medium a drive has mounted, committing changes immediately.
        internal void OpenDiskBrowser(string fileName, int side = 0)
        {
            byte[] image;
            if (ScpImage.IsScpFile(fileName))
            {
                image = new FluxDisk(new ScpImage(File.ReadAllBytes(fileName)), side).DecodedContents;
            }
            else
            {
                image = File.ReadAllBytes(fileName);
            }
            var editor = new DiskDirectoryEditor(image, fileName);
            var browser = new VzEmulator.Debugger.frmDiskBrowser(editor, this);
            browser.Show();
        }

        //Browse the disk mounted in a drive. The medium must be a Disk (not a FluxDisk);
        //if it is, the editor works in drive mode and commits changes immediately.
        internal void ShowDiskBrowser(int driveNo)
        {
            var medium = driveNo == 1 ? _machine.Drive.Disk0 : _machine.Drive.Disk1;
            if (!(medium is Disk))
            {
                MessageBox.Show("The selected drive does not have a disk image mounted.",
                    "Disk Browser", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var editor = new DiskDirectoryEditor((Disk)medium);
            var browser = new VzEmulator.Debugger.frmDiskBrowser(editor, this);
            browser.Show();
        }

        //The execution histogram: which addresses the machine ran most. The counts are kept
        //while the machine runs, so this only reads them and asking for a profile does not
        //change what the machine runs. Reset clears them, so one routine can be measured alone.
        internal void ShowExecutionProfile(int limit = 40)
        {
            var profileView = new frmExecutionProfile(_machine.ExecutionProfile, _machine.Memory, limit);
            profileView.Show();
        }

        internal void ResetExecutionProfile()
        {
            _machine.ExecutionProfile.Reset();
        }

        //Memory as code: a listing of the instructions in the range the MC start and end fields
        //name. The range is the user's rather than invented, so a fresh boot with nothing loaded
        //shows an empty one instead of a guess at a program.
        internal void ShowMachineCode()
        {
            //The CPU is handed over so the listing can follow the machine, though it starts off:
            //following is a thing you ask for from the box in the window rather than a default.
            var codeView = new frmMemoryView(_machine.Cpu.Memory, StartMcProgram, EndMCProgram,
                "Machine code", _machine.Cpu);
            codeView.Show();
        }

        //The same listing, for the run the profile says was executed most. The hot addresses are
        //marked rather than used as the range, because a run is a set of addresses and not a
        //contiguous listing: marking keeps the whole listing legible while showing where in it the
        //time went.
        internal void ShowHottestMachineCode()
        {
            var profile = _machine.ExecutionProfile;
            var runs = profile.NothingCounted ? new List<HotRun>() : profile.BusiestRuns(1);
            if (runs.Count == 0)
            {
                MessageBox.Show("Nothing has been profiled yet. Run the machine, then ask again.");
                return;
            }

            var run = runs[0];
            //The listing runs to the end of memory, not to the end of the run. The run is what gets
            //marked, not what one is allowed to see: stopping at its last address meant the hot code
            //could be read but nothing after it could be scrolled to, and a routine is read in the
            //company of whatever it calls.
            var size = _machine.Cpu.Memory.Size;
            var last = (ushort)(size <= 1 ? 0 : size - 1);

            var codeView = new frmMemoryView(_machine.Cpu.Memory, run.Start, last,
                "Hottest machine code", _machine.Cpu);
            codeView.MarkAddresses(RunAddresses(run));
            codeView.Show();
        }

        //Every address in an inclusive run, so the listing can mark the instructions the profile
        //counted. A run is never longer than memory, so the upper bound is the last address rather
        //than the word one past it.
        private static List<int> RunAddresses(HotRun run)
        {
            var addresses = new List<int>();
            for (var address = (int)run.Start; address <= run.End; address++)
                addresses.Add(address);
            return addresses;
        }

        internal void ToggleUseFixedScaling()
        {
            if (graphicsPainter != null)
            {
                graphicsPainter.UseFixedScale = !graphicsPainter.UseFixedScale;
                graphicsPainter.FixedScale = 2;
            }
        }

        internal void ToggleDisplaySmothing()
        {
            if (graphicsPainter != null)
                graphicsPainter.UseSmoothing = !graphicsPainter.UseSmoothing;
        }

        internal void ToggleGraphicsMode()
        {
            _machine.OutputLatch.Value ^= (byte)VzConstants.OutputLatchBits.GraphicsMode; //toggle graphics mode
        }

        internal void ToggleColour()
        {
            if (graphicsPainter != null)
                graphicsPainter.GrayScale = !graphicsPainter.GrayScale;
        }

        internal void DevelopmentShowFont()
        {
            var imageForm = new Form();
            imageForm.Text = "Font Tile Viewer";
            imageForm.BackgroundImage = graphicsPainter.TextModeRenderer._FontBitmap.Bitmap;
            imageForm.BackgroundImageLayout = ImageLayout.None;
            imageForm.Show();
        }
        internal void AttachDriveWatcher(IDriveWatcher watcher )
        {
            _machine.AttachDriveWatcher(watcher);
        }
        internal IPrinterOutput GetPrinterOutput()
        {
            return _machine.PrinterOutput;
        }
        internal IMemoryMonitor GetscreenOutputMonitor()
        {
            return _machine.ScreenOutput;
        }

        internal IAudioOutput GetSoundOutput()
        {
            return _machine.SoundOutput;
        }

        internal void StartRecordingCassette(string fileName)
        {
            _machine.SoundOutput.StartRecordStream2(fileName);
        }
        internal void StartPlayingCassette(string fileName)
        {
            //open file for reading using a stream
            _machine.SoundInput.InputStream= new FileStream(fileName, FileMode.Open,FileAccess.Read);
        }

        internal void SetDosRomPresent(bool isPresent)
        {
            dosRomPresent = isPresent;
        }

        public bool DosRomPresent
        {
            get { return dosRomPresent; }
            set { SetDosRomPresent(value); }
        }

        //The ROM sockets the ROMs window edits; its picture of what is plugged in comes
        //straight from here, so there is no second copy of the state to keep in step.
        public RomSlots Roms { get { return roms; } }

        //Build the ROM image from the sockets and give it to the machine. Setup on a running
        //machine asks for a reset, so applying new sockets restarts the machine just like
        //pressing Reset.
        private void ApplyRomImage()
        {
            PushRomRegionWritability();
            _machine.Setup(roms.BuildImage(dosRomPresent));
        }

        internal void ApplyRomSlots()
        {
            ApplyRomImage();
        }

        //A populated socket blocks writes unless its region has been marked writable; an
        //empty extra socket is ordinary RAM, as it always was.
        private void PushRomRegionWritability()
        {
            _machine.SetRomRegionWritable(0, romRegionWritable[0]);
            _machine.SetRomRegionWritable(1, romRegionWritable[1]);
            _machine.SetRomRegionWritable(2, romRegionWritable[2] || !roms.ExtraLoaded);
        }

        public void SetRomRegionWritable(int region, bool writable)
        {
            romRegionWritable[region] = writable;
            PushRomRegionWritability();
        }

        public bool RomRegionWritable(int region)
        {
            return romRegionWritable[region];
        }

        //The edited ROM as it exists in memory right now - the sockets only hold what was
        //applied, and anything the machine wrote to a writable region lives here. Regions
        //not selected for export are zeroed. The result is 0x6800 bytes, so it fits the
        //main socket and can be plugged straight back in.
        public void ExportEditedRom(string fileName, bool includeMain, bool includeDos, bool includeExtra)
        {
            // size the contents according to the selected slots
            int startAddress = 0;
            int endAddress = RomSlots.ExtraStart + RomSlots.ExtraSize;
            int exportSize = endAddress - startAddress;

            if (includeMain)
            {
                if (includeExtra) 
                    endAddress = RomSlots.ExtraStart + RomSlots.ExtraSize;
                else if (includeDos)
                        endAddress = RomSlots.DosStart + RomSlots.DosSize;
                else
                    endAddress = RomSlots.MainStart + RomSlots.DosStart-1;
            } else
            {
                if (includeDos)
                {
                    startAddress = RomSlots.DosStart;
                    if (includeExtra)
                        endAddress = RomSlots.ExtraStart + RomSlots.ExtraSize;
                    else
                        endAddress = RomSlots.DosStart + RomSlots.DosSize;
                }
                else
                {
                    startAddress = RomSlots.ExtraStart;
                    if (includeExtra)
                        endAddress = RomSlots.ExtraStart + RomSlots.ExtraSize;
                    else
                        throw new ArgumentException("At least one ROM must be included in the export.");
                }
            }

            var contents = _machine.Cpu.Memory.GetContents(startAddress, endAddress - startAddress);
            fileIo.WriteFile(fileName, contents);
        }

        internal void SetClockSync(bool clockSynced)
        {
            _machine.ClockSynced=clockSynced;
        }

        internal void SetClockSpeed(decimal speedMhz)
        {
            _machine.ClockSpeed = speedMhz;
        }

        internal Bitmap GetScreenImage()
        {
            var imagePainter = new ImageGraphicsPainter(_machine.VideoMemory.Content, _machine.OutputLatch, 0, _machine.AuExtendedGraphicsLatch);
            return imagePainter.GetImage();
        }
        //The screen as text, read back by the renderer that drew it rather than by a second reading
        //of the same memory. There used to be two versions of the display-code-to-ASCII mapping here
        //and in the renderer, and they already disagreed about codes below 0x20; the renderer's is
        //the one that mirrors what is actually drawn, so it is the one that stays.
        //
        //The shape is decided here rather than in the renderer: one line per screen row so that a
        //form keeps its gaps, no trailing spaces on a line that runs to the edge, and no empty lines
        //at the top or bottom.
        internal string GetScreenText()
        {
            if (graphicsPainter == null)
                return "";

            var rows = graphicsPainter.TextModeRenderer.GetText().Split('\n');

            //Blank rows are worth keeping - they are the gaps in a form - but the ones at either end
            //are the screen's own margins, not anything the program drew.
            var first = 0;
            var last = rows.Length - 1;
            while (first <= last && rows[first].Trim().Length == 0) first++;
            while (last >= first && rows[last].Trim().Length == 0) last--;

            var text = "";
            for (var row = first; row <= last; row++)
            {
                if (row > first)
                    text += "\r\n";
                text += rows[row].TrimEnd();
            }

            return text;
        }

        internal void PasteTextAsKeys(string text)
        {
            _machine.Keyboard.QueueKeys(text);
        }
        public void RunBasic( )
        {
            //The register setup below races the running instruction stream: an in-flight
            //instruction writes its own registers and next PC back over these, so RUN can
            //enter the interpreter with half-updated DE/HL and read a broken program
            //chain - the syntax error that made the Run button look flaky. Quiet the CPU
            //first, as every other machine-state change here does.
            var z80 = QuietCpu();

            var address = (ushort)(z80.Memory[VzConstants.StartBasicProgramPtr] + (z80.Memory[VzConstants.StartBasicProgramPtr + 1] << 8));
            z80.Registers.AF = 0x44;
            z80.Registers.BC = 0x1D1E;
            z80.Registers.DE = (short)(address - 1);//31464 0x7AE8;
            z80.Registers.HL = (short)address;//31465 0x7AE9;
            z80.Registers.IX = 0;
            z80.Registers.SP = unchecked((short)0xFE94);
            z80.Registers.AltAF = 0;
            z80.Registers.AltBC = 0;
            z80.Registers.AltDE = 7515;
            z80.Registers.AltHL = 0;
            z80.Registers.PC = 0x1D37;
            z80.InterruptEnableFlag.IsEnabled = false;
            z80.Registers.IFF1 = true;

            _machine.StartCpuTask();
        }

        //Stop the CPU and wait until it has, so the caller can touch memory or registers
        //without an in-flight instruction overwriting the change. Starting the machine
        //back up belongs to the caller: some paths want it left stopped.
        private ICpu QuietCpu()
        {
            _machine.StopCpuAfterNextInstruction();
            var z80 = _machine.Cpu;
            while (z80.State == CpuState.Running)
                System.Threading.Thread.Sleep(0);
            return z80;
        }

        internal void ShowAssembler()
        {
            var frm = new frmAssembler(this);
            frm.Show();
        }

        //The one BASIC window: edit and view the program, set breakpoints, watch variables.
        //At most one at a time - a second menu pick brings the existing one to the front
        //instead of hooking a second controller to the CPU. The controller's resume hook is
        //StartCpuTask because the adapter's own Continue blocks its caller; it is disposed
        //when the window closes.
        internal void ShowBasic()
        {
            if (_basicWindow != null && !_basicWindow.IsDisposed)
            {
                _basicWindow.BringToFront();
                return;
            }

            _basicDebuggerController = new BasicDebuggerController(_machine.Cpu, _machine.Cpu.Memory, _machine.StartCpuTask);
            _basicWindow = new frmBasic(this, _basicDebuggerController, _machine.Cpu.Memory);
            _basicWindow.FormClosed += delegate
            {
                _basicDebuggerController.Dispose();
                _basicDebuggerController = null;
                _basicWindow = null;
            };
            _basicWindow.Show();
        }

        //The address a BASIC program would load at: where one is already sitting, or the
        //address the ROM's own loader starts programs at when none is.
        internal ushort BasicProgramStart
        {
            get
            {
                var start = _machine.Memory.GetWordAtAddress(VzConstants.StartBasicProgramPtr);
                var end = _machine.Memory.GetWordAtAddress(VzConstants.EndBasicProgramPtr);
                return start != 0 && end > start ? start : VzConstants.DefaultBasicStart;
            }
        }

        //A tokenised BASIC payload into memory, with the pointers the machine's own
        //file load would have set - the BASIC editor's Tokenise & Load. The CPU is
        //quieted for the write for the same reason RunBasic quiets it: a program the
        //machine is mid-way through running must not have its chain rewritten under it.
        internal void LoadBasicProgram(byte[] payload, ushort startAddress)
        {
            QuietCpu();
            fileHandler.LoadPayload(VzConstants.FileTypeBasic, startAddress, payload);
            _machine.StartCpuTask();
        }

        //A .vz file's header fields and payload, for the editor's Open .vz.
        internal void ReadVzFile(string fileName, out byte fileType, out ushort startAddress, out byte[] payload)
        {
            fileHandler.ReadVzFile(fileName, out fileType, out startAddress, out payload);
        }

        //A payload out to disk as a .vz file, for the editor's Save As .vz.
        internal void SaveBasicProgramToVz(string fileName, byte[] payload, ushort startAddress)
        {
            fileHandler.SaveBasicPayload(fileName, startAddress, payload);
        }

        //The address word a new program would replace - the debugger listing rebuilds when
        //it changes. The raw word, not BasicProgramStart: 0 here means "no program loaded".
        internal ushort BasicProgramStartWord
        {
            get { return _machine.Memory.GetWordAtAddress(VzConstants.StartBasicProgramPtr); }
        }

        //The BASIC program in memory as parsed lines - the debugger listing's source - or
        //null when no program is loaded or the running ROM cannot be read as a keyword
        //table. The keywords come from the ROM the machine is running, so an unusual ROM's
        //extras render in their own words.
        internal List<BasicLine> ReadBasicProgramLines()
        {
            var start = _machine.Memory.GetWordAtAddress(VzConstants.StartBasicProgramPtr);
            var end = _machine.Memory.GetWordAtAddress(VzConstants.EndBasicProgramPtr);
            if (start == 0 || end <= start)
                return null;

            var detokenizer = VzBasicDetokenizer.BuildFromRomImage(roms.BuildImage(dosRomPresent));
            if (detokenizer == null)
                return null;

            var bytes = _machine.Cpu.Memory.GetContents(start, end - start + 1);
            bool lastLineUnterminated;
            return detokenizer.ParseLines(bytes, bytes.Length, false, out lastLineUnterminated);
        }

        //The BASIC program in memory as readable text - one line per machine line, the
        //number and the body a space apart - or null when no program is loaded.
        internal string ReadBasicProgramText()
        {
            var lines = ReadBasicProgramLines();
            if (lines == null)
                return null;

            var text = new StringBuilder();
            foreach (var line in lines)
            {
                if (text.Length > 0)
                    text.Append(Environment.NewLine);
                text.Append(line.LineNumber).Append(' ').Append(line.Body);
            }
            return text.ToString();
        }

        //Whether the BASIC program in memory changed, without paying for ReadBasicProgramText
        //(a keyword table and a detokenisation) every time the debugger polls. Start and End
        //catch the program moving; the hash catches it changing in place, which is the case
        //the old start-word-only check missed - Tokenise & Load always writes at the same
        //address, so retokenising the same program left that word alone.
        internal BasicProgramSnapshot ReadBasicProgramSnapshot()
        {
            var start = _machine.Memory.GetWordAtAddress(VzConstants.StartBasicProgramPtr);
            var end = _machine.Memory.GetWordAtAddress(VzConstants.EndBasicProgramPtr);
            if (start == 0 || end <= start)
                return BasicProgramSnapshot.Empty;

            //The same inclusive length ReadBasicProgramLines uses, so the two agree on when
            //there is a program.
            var bytes = _machine.Cpu.Memory.GetContents(start, end - start + 1);
            return new BasicProgramSnapshot
            {
                Start = start,
                End = end,
                Hash = BasicProgramFingerprint.Of(bytes)
            };
        }

        //Assembles through the engine the settings pick. sjasmplus is primary; when it
        //is unavailable we quietly use the built-in assembler but say so in the result's
        //warnings, because the user asked for something else.
        internal AssemblerResult Assemble(string source, ushort origin)
        {
            var engineName = EmulatorSettings.AssemblerEngine;
            IAssembler engine = new FallbackAssembler();
            var usedFallback = false;

            if (string.IsNullOrEmpty(engineName) ||
                string.Equals(engineName, SjasmplusAssembler.EngineName, StringComparison.OrdinalIgnoreCase))
            {
                var sjasmplus = new SjasmplusAssembler();
                if (sjasmplus.IsAvailable)
                {
                    engine = sjasmplus;
                }
                else
                {
                    usedFallback = true;
                }
            }

            var result = engine.Assemble(source, origin);

            if (usedFallback)
            {
                result.Warnings.Add(new AssemblerError(AssemblerError.SeverityKind.Warning, 0,
                    "sjasmplus not found; used built-in assembler."));
            }
            return result;
        }

        //Loads assembled code into RAM and starts the cpu at it, using the same
        //quiet-load pattern as ApplySnapshot/LoadImage. Entry is a direct PC set, not
        //Machine.Call: that pushes a return address, which raw code entry must not have.
        //Caveat: runtime writes into 0x0000-0x67FF are cancelled by the ROM bus unless
        //the region is made writable first via the Rom Slots UI.
        internal void LoadAndRun(ushort origin, byte[] code)
        {
            _machine.StopCpuAfterNextInstruction();

            var z80 = _machine.Cpu;

            while (z80.State == CpuState.Running)
                System.Threading.Thread.Sleep(0);

            z80.Memory.SetContents(origin, code);

            //Mirror RunBasic's register setup, then enter at the origin.
            z80.Registers.SP = unchecked((short)0xFE94);
            z80.Registers.PC = origin;
            z80.Registers.IFF1 = true;
            z80.InterruptEnableFlag.IsEnabled = false;

            if (z80.State != CpuState.Running)
                _machine.StartCpuTask();
        }
    }
}
