using CSCore.Streams;
using System;
using System.Resources;
using System.Threading.Tasks;
using VzEmulator.Debug;
using VzEmulator.Peripherals;
using static System.Windows.Forms.AxHost;

namespace VzEmulator
{
    public class Machine
    {
        public String Tag { get; set; }
        public ICpu Cpu { get; } = new Z80dotNetCpuAdapter();

        internal MemUtils Memory { get; private set; }
        internal VideoMemory VideoMemory { get; set; }
        internal Keyboard Keyboard;
        internal AudioIn AudioInp;
        internal InputLatch InpLatch;
        internal IInterruptEnableFlag IntSource;

        private bool cpuIsSetup = false;
        private bool resetting;

        // When false, StartCpuTask does not start the CPU thread. The headless command line
        // disassembler sets this before Setup so it can mount disk images, load programs and
        // wire up its own stop callback before a single instruction executes, which makes a
        // boot run reproducible. The GUI always leaves it true (default).
        internal bool AutoStartCpu { get; set; } = true;
        private InstructionTracer tracer;
        private ExecutionProfiler executionProfile = new ExecutionProfiler();
        private readonly PeripheralRouter router = new PeripheralRouter();
        private IDrive drive = new Drive();
        private IDriveWatcher attachedDriveWatcher;

        //The RS-232 cartridge device, attached only while the feature is enabled.
        //Volatile because the UI thread attaches/detaches it while the CPU thread
        //pumps it from the after-instruction callback.
        private volatile Rs232Device rs232;
        
        private readonly Rom rom = new Rom();
        private IMemoryAccessor memory;

        private readonly Printer printer = new Printer();
        internal IPrinterOutput PrinterOutput => (IPrinterOutput)printer;

        private readonly MemoryMonitor ScreenMemoryMonitor = new MemoryMonitor();
        internal IMemoryMonitor ScreenOutput => (IMemoryMonitor)ScreenMemoryMonitor;


        private AudioOut sound;
        internal IAudioOutput SoundOutput => (IAudioOutput)sound;
        internal IAudioStreamIn SoundInput => (IAudioStreamIn)AudioInp;
        public bool SoundEnabled { set {
                sound.SoundEnabled = value;
            } }
        public bool SoundTestTone { set
            {
                sound.TestTone = value;
            } }

        private readonly MemoryLatch _OutputLatch = new MemoryLatch();
        public MemoryLatch OutputLatch => _OutputLatch;
        public PortLatch AuExtendedGraphicsLatch 
            = new PortLatch(VzConstants.AuExtendedGraphicsLatchPortStart, VzConstants.AuExtendedGraphicsLatchPortEnd, VzConstants.AuExtendedGraphicsLatchDefault)
            { Value = VzConstants.AuExtendedGraphicsLatchDefault };
        public PortLatch DeExtendedGraphicsLatch =
            new PortLatch(VzConstants.DeExtendedGraphicsLatchPortStart, VzConstants.DeExtendedGraphicsLatchPortEnd)
            { LinkedLatchCopyMask = VzConstants.VideoMemoryBankSwitchMask };
  
        public double InstructionCount { get; set; }
        public double ClockCycleCount { get; set; }
        
        public IDrive Drive => drive;
        public ExecutionProfiler ExecutionProfile => executionProfile;
        public bool TraceEnabled { get; set; }
        public bool ClockSynced
        {
            get => ((IClockSynced)sound).ClockSyncEnabled;
            set { ((IClockSynced)sound).ClockSyncEnabled = value; } 
        }

        public decimal ClockSpeed
        {
            get =>
                ((IClockSynced)sound).ClockFrequency = ClockSpeed;
            set
            {
                ((IClockSynced)sound).ClockFrequency = value;
            }
        }

        public Machine()
        {
            SetupDevices();
        }

        private void SetupDevices()
        {
            IntSource = Cpu.InterruptEnableFlag;
            Keyboard = new Keyboard(IntSource);
            AudioInp = new AudioIn(Cpu);
            InpLatch = new InputLatch(Keyboard, AudioInp, IntSource) { Tag = Tag }; 
            memory = Cpu.Memory;
            VideoMemory = new VideoMemory(memory, AuExtendedGraphicsLatch);
            DeExtendedGraphicsLatch.LinkedLatch = AuExtendedGraphicsLatch; //De Latch stores bits 0,1 value in Au latch
            router.Add(InpLatch).Add(_OutputLatch).Add(rom).Add(VideoMemory).Add(drive).Add(printer).Add(AuExtendedGraphicsLatch).Add(DeExtendedGraphicsLatch).Add(ScreenMemoryMonitor);
            sound = new AudioOut(_OutputLatch,AudioInp);
            Cpu.ClockSync = sound;

            //todo a list of clock synced devices
            ((IClockSynced)sound).ClockSyncEnabled = true;
            ((IClockSynced)sound).ClockFrequency = VzConstants.ClockFrequencyMhz;
            ConfigureDriveClockSync();
            ((IClockSynced)Keyboard).ClockSyncEnabled = false;
            ((IClockSynced)Keyboard).ClockFrequency = VzConstants.ClockFrequencyMhz;

        }

        internal void StartCpuTask()
        {
            if (Cpu != null && AutoStartCpu)
                Task.Run(() => Cpu.Continue());
        }

        public void SaveRegistersToMemory(ICpu z80)
        {
            ushort nextAddress = Memory.SaveRegistersToMemory(z80.Registers, 0);
            z80.Memory[nextAddress] = OutputLatch.Value;
            z80.Memory[nextAddress + 1] = AuExtendedGraphicsLatch.Value;

        }
        public byte[] GetRegistersAndMachineState(ICpu z80)
        {
            ushort address = 0;
            ushort stateLength = 32;
            var state = new byte[stateLength];
            SetWordInArray(state, address, stateLength); //First byte of the state is the length of registers etc before memory starts
            address += 2;
            SetSWordInArray(state, address, z80.Registers.AF);
            address += 2;
            SetSWordInArray(state, address, z80.Registers.BC);
            address += 2;
            SetSWordInArray(state, address, z80.Registers.DE);
            address += 2;
            SetSWordInArray(state, address, z80.Registers.HL);
            address += 2;
            SetSWordInArray(state, address, z80.Registers.IX);
            address += 2;
            SetSWordInArray(state, address, z80.Registers.IY);
            address += 2;
            SetSWordInArray(state, address, z80.Registers.SP);
            address += 2;
            SetWordInArray(state, address, z80.Registers.PC);
            address += 2;
            SetSWordInArray(state, address, z80.Registers.AltAF);
            address += 2;
            SetSWordInArray(state, address, z80.Registers.AltBC);
            address += 2;
            SetSWordInArray(state, address, z80.Registers.AltDE);
            address += 2;
            SetSWordInArray(state, address, z80.Registers.AltHL);
            address += 2;
            state[address] = z80.Registers.IFF1 ? (byte)1 : (byte)0;
            state[address] |= z80.Registers.IFF2 ? (byte)2 : (byte)0;
            address += 1;
            state[address] = OutputLatch.Value;
            address += 1;
            state[address] = AuExtendedGraphicsLatch.Value;
            //TODO interrupt mode, interrupt enabled 
            return state;
        }

        //Applies state of stored registers and machine state. Returns length of state excluding memory
        public ushort ApplyRegistersAndMachineState(ICpu z80, byte[] state)
        {
            ushort address = 0;
            ushort statelength = GetWordInArray(state, 0);

            //Check minimum supported state length
            if (statelength < 32)
                throw new Exception("Invalid state length");

            address += 2;
            z80.Registers.AF = GetSWordInArray(state,address);
            address += 2;
            z80.Registers.BC = GetSWordInArray(state, address);
            address += 2;
            z80.Registers.DE = GetSWordInArray(state, address);
            address += 2;
            z80.Registers.HL = GetSWordInArray(state, address);
            address += 2;
            z80.Registers.IX = GetSWordInArray(state, address);
            address += 2;
            z80.Registers.IY = GetSWordInArray(state, address);
            address += 2;
            z80.Registers.SP = GetSWordInArray(state, address);
            address += 2;
            z80.Registers.PC = GetWordInArray(state,address);
            address += 2;
            z80.Registers.AltAF = GetSWordInArray(state, address);
            address += 2;
            z80.Registers.AltBC = GetSWordInArray(state, address);
            address += 2;
            z80.Registers.AltDE = GetSWordInArray(state, address);
            address += 2;
            z80.Registers.AltHL = GetSWordInArray(state, address);
            address += 2;
            z80.Registers.IFF1 = (state[address] & 1) == 1;
            z80.Registers.IFF1 = (state[address] & 2) == 2;
            address += 1;
            OutputLatch.Value = state[address];
            address += 1;
            AuExtendedGraphicsLatch.Value = state[address];

            return statelength;
        }

        public void SetSWordInArray(byte[] array, ushort address, short value)
        {
            byte[] bytes = BitConverter.GetBytes(value);
            array[address] = bytes[0];
            array[address + 1] = bytes[1];
        }

        public short GetSWordInArray(byte[] array, ushort address)
        {
            byte[] bytes = new byte[2] { array[address], array[address + 1] };
            return BitConverter.ToInt16(bytes, 0);
        }
       
        public void SetWordInArray(byte[] array, ushort address, ushort value)
        {
            array[address] = (byte)(value & 0xFF);
            array[address + 1] = (byte)((value & 0xFF00) >> 8);
        }
        public ushort GetWordInArray(byte[] array, ushort address)
        {
            var result = (ushort)(array[address + 1] << 8 | array[address]);
            return result;
        }

    public void LoadRegistersFromMemory(ICpu z80)
        {
            ushort nextAddress = Memory.LoadRegistersFromMemory(z80.Registers, 0);
            OutputLatch.Value = z80.Memory[nextAddress];
            AuExtendedGraphicsLatch.Value = z80.Memory[nextAddress + 1];
        }

        public void SetAfterInstructionExecutionCallback(Action action)
        {
            _afterInstructionExecutionCallback = action;
        }
        public void SetAfterRetiInstructionExecutionCallback(Action action)
        {
            _afterRetiInstructionExecutionCallback = action;
        }
        public void SetCyclesCallback(Action action, int cycles)
        {
            _afterCyclesCallback = action;
            _afterCyclesCount = ClockCycleCount+cycles;
        }

        private Action _afterInstructionExecutionCallback;
        private Action _afterRetiInstructionExecutionCallback;
        private Action _afterCyclesCallback;
        private double _afterCyclesCount;
        private bool _stopAfterNext;

        private void Z80OnAfterInstructionExecution(object sender, InstructionEventArgs args)
        {
            
            InstructionCount += 1;
            ClockCycleCount += args.TStates;

            //The histogram is one array write per instruction, so it is always collected: it
            //costs nothing next to the clock sync and event handling above, and the view of it
            //is only built when one is asked for. Reset clears it, so a routine can be measured
            //on its own.
            executionProfile.CountExecutedInstruction(args.Address);

            //todo a list of clock cycle watchers
            //Clock sync for devices that care about the current clock cycle but are not used to control the cpu speed
            ((IClockSynced)InpLatch).ProcessClockCycles(args.TStates);
            ((IClockSynced)drive).ProcessClockCycles(args.TStates);
            ((IClockSynced)Keyboard).ProcessClockCycles(args.TStates);
            //The RS-232 receive line advances at the cartridge's own bit period, in
            //T-states, so its pacing is honest under turbo and pause alike.
            var rs232Device = rs232;
            if (rs232Device != null)
                ((IClockSynced)rs232Device).ProcessClockCycles(args.TStates);


            if (resetting)
            {
                ResetMachineState();
                resetting = false;
            }

            if (args==null || args.OpCode==null)
                return; 

            //reset INT on EI (enable interrupts)
            //if (memory[z80.Registers.PC] == 0xFB)
            if (args.OpCode[0] == 0xFB) //EI
            {
#if DEBUG
                //Console.WriteLine($"EI at {args.Address:X4} : 0xFB");
#endif
                //Clear interupt line, read for the next interrupt.
                IntSource.IsEnabled = false;
            }
            /*
#if DEBUG

            if (args.OpCode[0] == 0xF3)
            {
                Console.WriteLine($"DI at {args.Address:X4} : 0xF3");
            }
            if (args.OpCode[0] == 0xED && args.OpCode[1] == 0x46)
            {
                Console.WriteLine($"IM0 at {args.Address:X4} : 0xF3");
            }
            if (args.OpCode[0] == 0xED && args.OpCode[1] == 0x56)
            {
                Console.WriteLine($"IM1 at {args.Address:X4} : 0xF3");
            }
            if (args.OpCode[0] == 0xED && args.OpCode[1] == 0x5E)
            {
                Console.WriteLine($"IM2 at {args.Address:X4} : 0xF3");

            }
#endif
            */
            
            if (_afterInstructionExecutionCallback != null)
            {
                var callback = _afterInstructionExecutionCallback;
                _afterInstructionExecutionCallback = null;
                callback.Invoke();
            }
            if (args.OpCode[0]==0xED && args.OpCode[1]==0x4D)
            {
                if (_afterRetiInstructionExecutionCallback != null)
                {
                    var callback = _afterRetiInstructionExecutionCallback;
                    _afterRetiInstructionExecutionCallback = null;
                    callback.Invoke();
                }
            }
            if (_afterCyclesCallback !=null && ClockCycleCount>_afterCyclesCount)
            {
                var callback = _afterCyclesCallback;
                _afterCyclesCallback = null;
                callback.Invoke();
            }

            if (_stopAfterNext)
            {
                _stopAfterNext = false;
                args.StopWhenComplete = true;
            }

            if (TraceEnabled)
                tracer.TraceNextInstruction(args);
             
        }

        private void CpuOnBeforeInstructionExecution(object sender, InstructionEventArgs args)
        {
#if DEBUG_TRACE
            if (args.Address == 0x1D37)//RUN keyword
            {
                Console.WriteLine($"{args.Address:X4}  " +
                       $"A:{Cpu.Registers.AF:X4}," +
                       $"BC:{Cpu.Registers.BC:X4}," +
                       $"DE:{Cpu.Registers.DE:X4}," +
                       $"HL:{Cpu.Registers.HL:X4}," +
                       $"IX:{Cpu.Registers.IX:X4}," +
                       $"IY:{Cpu.Registers.IY:X4}," +
                       $"SP:{Cpu.Registers.SP:X4}," +
                       $"PC:{Cpu.Registers.PC:X4}," +
                       $"Int State:{Cpu.InterruptEnableFlag.IsEnabled:X2}," +
                        $"IFF1:{Cpu.Registers.IFF1:X2},");

            }
            if (args.OpCode[0] == 0xC4 ||
                args.OpCode[0] == 0xD4 ||
                args.OpCode[0] == 0xE4 ||
                args.OpCode[0] == 0xF4 ||
                args.OpCode[0] == 0xCC ||
                args.OpCode[0] == 0xDC ||
                args.OpCode[0] == 0xEC ||
                args.OpCode[0] == 0xFC ||
                args.OpCode[0] == 0xCD 
                
                )
            {
                ushort targetAddress = (ushort)((args.OpCode[2] << 8) + args.OpCode[1]);
                if (targetAddress != 0x787d &&
                    targetAddress != 0x3f7b &&
                    targetAddress != 0x2edc &&
                    targetAddress != 0x2efd &&
                    targetAddress != 0x301b &&
                    targetAddress != 0x3430)
                {
                    if (args.OpCode.Length == 3) 
                    Console.WriteLine($"{ClockCycleCount} CALL ({args.OpCode[0]:X2}) at {args.Address:X4} to {args.OpCode[2]:X2}{args.OpCode[1]:X2}");
                    if (args.OpCode.Length == 2)
                        Console.WriteLine($"{ClockCycleCount} CALL ({args.OpCode[0]:X2}) at {args.Address:X4} to {args.OpCode[1]:X2}");
                    if (args.OpCode.Length == 1)
                        Console.WriteLine($"{ClockCycleCount} CALL ({args.OpCode[0]:X2}) at {args.Address:X4} ");
                    if (args.OpCode.Length == 0)
                        Console.WriteLine($"{ClockCycleCount}  ");

                    Console.WriteLine($"{args.Address:X4}  " +
                        $"A:{Cpu.Registers.AF:X4}," +
                        $"BC:{Cpu.Registers.BC:X4}," +
                        $"DE:{Cpu.Registers.DE:X4}," +
                        $"HL:{Cpu.Registers.HL:X4}," +
                        $"IX:{Cpu.Registers.IX:X4}," +
                        $"IY:{Cpu.Registers.IY:X4}," +
                        $"SP:{Cpu.Registers.SP:X4}," +
                        $"PC:{Cpu.Registers.PC:X4},");
                }

                //main loop calls
                /*CALL (CD) at 2EBF to 787D
                CALL (CD) at 2EC2 to 3F7B
                CALL (CD) at 2EC5 to 2EDC
                CALL (CD) at 2EC8 to 2EFD
                CALL (CC) at 2ED1 to 301B
                CALL (CD) at 2ED5 to 3430*/
            } 
            if (args.Address== 0x1D37)
            {
                //write all cpu registers to console
                Console.WriteLine($"{args.Address:X4}  " +
                        $"A:{Cpu.Registers.AF:X4}," +
                        $"BC:{Cpu.Registers.BC:X4}," +
                        $"DE:{Cpu.Registers.DE:X4}," +
                        $"HL:{Cpu.Registers.HL:X4}," +
                        $"IX:{Cpu.Registers.IX:X4}," +
                        $"IY:{Cpu.Registers.IY:X4}," +
                        $"SP:{Cpu.Registers.SP:X4}," +
                        $"PC:{Cpu.Registers.PC:X4},");
            }
#endif
        }

        private void OnCpuBusAccess(object sender, BusEventArgs args)
        {
            if (args.IsMemoryAccess)
            {
                if (args.IsRead)
                {
#if DEBUG_TRACE
                    if (args.Address>=0x7aE9 && args.Address < 0x7aF9)
                    {
                          Console.WriteLine($"Read from basic program memory {args.Address:X4}");
                    }
                    if (args.Address == 0x78a4  )
                    {
                        Console.WriteLine($"Read from basic program memory {args.Address:X4}");
                    }
#endif
                    byte? value = router.HandleMemoryRead(args.Address);
                    if (value.HasValue)
                    {
                        args.Value = value.Value;
                        args.IsComplete = true;
                    }
                }
                else
                {
                    args.IsComplete = router.HandleMemoryWrite(args.Address, args.Value);
                }
            }
            else
            {
                if (args.IsRead)
                {
                    byte? value = router.HandlePortRead(args.Address);
                    if (value.HasValue)
                    {
                        args.Value = value.Value;
                        args.IsComplete = true;
                    }
                }
                else
                {
                    router.HandlePortWrite(args.Address, args.Value);
                }
            }
        }

        internal void WaitForCpuStop()
        {
            while (Cpu.State == CpuState.Running)
                System.Threading.Thread.Sleep(0);
        }

        internal void JumpToUsrExec()
        {
            var addr = Memory.GetWordAtAddress(VzConstants.UserExecWordPtr);
            Cpu.ExecuteCall(addr);
        }

        internal void Pause()
        {
            Cpu.Pause();
        }


        public void Setup(byte[] program)
        {
            if (!cpuIsSetup)
            {
                Memory = new MemUtils(memory);
                tracer = new InstructionTracer(Cpu);

                memory.SetContents(0, program);

                //set events
                Cpu.AfterInstructionExecution += Z80OnAfterInstructionExecution;
                Cpu.BeforeInstructionExecution += CpuOnBeforeInstructionExecution;

                Cpu.MemoryAccess += OnCpuBusAccess;
                Cpu.PortAccess += OnCpuBusAccess;

                ResetMachineState();
                StartCpuTask();

                cpuIsSetup = true;

            }
            else
            {
                memory.SetContents(0, program);

                if (Cpu.IsHalted)
                    ResetMachineState();
                else
                    resetting = true;
            }
        }

        public void StopCpuAfterNextInstruction()
        {
            _stopAfterNext = true;
        }

        internal void AttachDriveWatcher(IDriveWatcher watcher)
        {
            attachedDriveWatcher = watcher;
            drive.AttachDriveWatcher(watcher);
        }

        private void ConfigureDriveClockSync()
        {
            ((IClockSynced)drive).ClockSyncEnabled = false;
            ((IClockSynced)drive).ClockFrequency = VzConstants.ClockFrequencyMhz;
        }

        //The drive type follows the kind of medium, so both types cannot be registered at once.
        private bool fluxDrivesSelected = false;
        public bool FluxDrivesSelected => fluxDrivesSelected;

        public void UseFluxDrives(bool flux)
        {
            if (flux == fluxDrivesSelected)
                return;
            router.Remove(drive);
            drive = flux ? (IDrive)new FluxDrive() : new Drive();
            fluxDrivesSelected = flux;
            router.Add(drive);
            ConfigureDriveClockSync();
            if (attachedDriveWatcher != null)
                drive.AttachDriveWatcher(attachedDriveWatcher);
        }

        //The RS-232 device joins the router only while its menu toggle is on, so the
        //machine boots and runs exactly as before when the feature is off. The link
        //and its transport threads belong to the presenter; the Machine owns only the
        //device and the router membership.
        internal void AttachRs232(Rs232Device device)
        {
            DetachRs232();
            rs232 = device;
            router.Add(device);
            ((IClockSynced)device).ClockFrequency = VzConstants.ClockFrequencyMhz;
        }

        internal void DetachRs232()
        {
            if (rs232 == null) return;
            router.Remove(rs232);
            rs232 = null;
        }

        //The ROM sockets are masked ROM on the real machine, so a populated socket blocks
        //writes - unless its region has been marked writable for development. Region 0 is
        //the main socket (0x0000-0x3FFF), 1 the DOS socket (0x4000-0x5FFF) and 2 the extra
        //socket (0x6000-0x67FF); an empty socket's region should be marked writable.
        public void SetRomRegionWritable(int region, bool writable)
        {
            rom.SetRomRegionWritable(region, writable);
        }

        //Everything a running machine carries over from one program to the next. There were three
        //places that restarted the machine and they did not all reset the same things: the deferred
        //path reset the cpu and the peripherals but not the profiler, and the two Setup paths
        //reset the cpu alone. A profile from the program that was just replaced would then be
        //shown as if it belonged to the one that was loaded.
        //
        //The rate counters are deliberately not cleared here. The stats timer divides them by the
        //interval and zeroes them every 500 ms, and SetCyclesCallback uses ClockCycleCount as the
        //base for a pending callback - resetting them mid-flight would both lose a rate reading and
        //leave that callback waiting for a cycle count that has already gone backwards.
        private void ResetMachineState()
        {
            Cpu.Reset();
            router.Reset();
            executionProfile.Reset();
        }

        internal void Call(ushort v)
        {
            Cpu.ExecuteCall(v);
        }
    }
}
