using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using VzEmulator.Debug;
using VzEmulator.Peripherals;
using VzEmulator.Screen;

namespace VzEmulator
{
    public class MachinePresenter
    {
        private const string PlaceHolderRomFilename = "Roms/Placeholder.Rom";
        private string romFilename = "Roms/VZ300.ROM";
        private string dosRomFileName = "Roms/VZDOS.ROM";
        private bool dosRomPresent = true;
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

            string fileName;

            if (File.Exists(romFilename))
            {
                fileName = romFilename;
            }
            else
            {
                fileName = PlaceHolderRomFilename;
            }
            if (graphicsPainter == null)
            {
                graphicsPainter = new FormsGraphicsPainter(_view.RenderControl, _machine.VideoMemory.Content, _machine.OutputLatch, 0, 33, _machine.AuExtendedGraphicsLatch);
                graphicsPainter.RefreshedEvent += GraphicsPainter_RefreshedEvent;
            }

            byte[] program = new byte[0x6000];
            var mainRom = fileIo.ReadFile(fileName);
            mainRom.CopyTo(program, 0);
            if (mainRom.Length<=0x4000 && File.Exists(dosRomFileName))
            {
                var dosRom = fileIo.ReadFile(dosRomFileName);
                dosRom.CopyTo(program, 0x4000);
            }
            if (!dosRomPresent)
            {
                //clear bytes from 0x4000 to 0x5fff
                for (int i = 0x4001; i < 0x6000; i++)
                {
                    program[i] = 0x00;
                }
            }
            _machine.Setup(program);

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
            var rom = fileIo.ReadFile(romFilename);
            _machine.Cpu.Memory.SetContents(0, image); //todo don't read in the first 256 bytes, these are used for storing register since they are ROM in the VZ anyway

            //Set register values
            _machine.LoadRegistersFromMemory(z80);

            //re-load rom
            z80.Memory.SetContents(0, rom, 0, 256);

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

                //re-read rom file to replace locations written with register values
                var rom = fileIo.ReadFile(romFilename);
                _machine.Cpu.Memory.SetContents(0, rom);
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

        public void SaveDiskImage(string fileName, bool reFormat=false)
        {
            _machine.Drive.SaveDiskImage(fileName, reFormat);
        }

        //The drive currently mounted, so a watcher can show the machine's disk state as it is
        //now rather than only the events it has raised.
        public IDrive Drive => _machine.Drive;

        public void LoadDiskImage(string fileName)
        {
            var fileContents = File.ReadAllBytes(fileName);
            //The drive itself mounts the file, so the name it reports and the media-changed
            //event it raises come from one path whatever kind of image this is.
            _machine.UseFluxDrives(ScpImage.IsScpFormat(fileContents));
            _machine.Drive.LoadDiskImage(fileName);
        }

        //F10: mount a folder of .vz files as a CP-M-DOS disk. The folder is synthesised
        //into a complete sector image and mounted the same way LoadDiskImage mounts a .dsk,
        //swapping in the sector drive if the machine is on flux drives.
        public FolderDiskMount MountFolderAsDisk(string folderPath)
        {
            var mount = FolderDiskBuilder.Build(folderPath);
            _machine.UseFluxDrives(false);
            _machine.Drive.LoadDiskImage(mount.Image);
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
            var address = (ushort)(_machine.Cpu.Memory[VzConstants.StartBasicProgramPtr] + (_machine.Cpu.Memory[VzConstants.StartBasicProgramPtr + 1] << 8));
            _machine.Cpu.Registers.AF = 0x44;
            _machine.Cpu.Registers.BC = 0x1D1E;
            _machine.Cpu.Registers.DE = (short)(address - 1);//31464 0x7AE8;
            _machine.Cpu.Registers.HL = (short)address;//31465 0x7AE9;
            _machine.Cpu.Registers.IX = 0;
            _machine.Cpu.Registers.SP = unchecked((short)0xFE94);
            _machine.Cpu.Registers.AltAF = 0;
            _machine.Cpu.Registers.AltBC = 0;
            _machine.Cpu.Registers.AltDE = 7515;
            _machine.Cpu.Registers.AltHL = 0;
            _machine.Cpu.Registers.PC = 0x1D37;
            _machine.Cpu.InterruptEnableFlag.IsEnabled = false;
            _machine.Cpu.Registers.IFF1 = true;
            if (_machine.Cpu.State != CpuState.Running)
                _machine.StartCpuTask();
        }
    }
}
