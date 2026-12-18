namespace VzEmulator.Debug
{
    //The system-variable addresses the BASIC debugger (F87/F88) depends on. Every one of
    //these was discovered by disassembling and probing the stock VZ300.Rom kernel; the byte
    //evidence is in "Tech Info\BASIC Variables and Line Tracking.md". They are hard-coded
    //for the stock ROM by decision - other ROMs are rejected by the validity guard below.

    public static class BasicSysVars
    {
        //The current BASIC line *number* (a word), written at line start by the interpreter
        //at 0x1D3C-0x1D41. 0xFFFF means command level - no BASIC line is executing. Despite
        //VzConstants naming things otherwise, this is not a pointer; the breakpoint hook
        //edge-triggers on the number changing.
        public const ushort CurrentBasicLineNumber = 0x78A2;

        //The value the line number holds at command level (READY prompt).
        public const ushort CommandLevel = 0xFFFF;

        //Variable-area start, i.e. the end of the BASIC tokenised payload. (VzConstants calls
        //this EndBasicProgramPtr; for the debugger it is the start of the variable area.)
        public const ushort VariableAreaStart = 0x78F9;

        //Scan watermark - the end of the *used* variable area. Equals the creation watermark
        //after every creation. (VzConstants calls this DimVariablesPtr.)
        public const ushort ScanWatermark = 0x78FB;

        //Creation watermark - the end of the allocated variable area. The area scan walks
        //up to this. (VzConstants calls this InterruptHookPtr; the name is misleading.)
        public const ushort CreationWatermark = 0x78FD;

        //Value-buffer tail: the four bytes stored to a real variable are the last four of the
        //8-byte buffer at 0x791D.
        public const ushort ValueBufferStart = 0x791D;

        //Entry type bytes (the first byte of each variable-area entry). The entry layout is
        //[type][00][name char], value at entry+3, stride = type + 3.
        public const byte TypeReal = 4;
        public const byte TypeString = 3;
        public const byte TypeInteger = 2;

        //Highest address a watermark may reach and still be believed. Variable-area pointers
        //sit in the few KB below the top of 64K RAM; anything at or past this is not one.
        public const ushort MaxAreaPointer = 0xFF00;

        //Whether this ROM's variable-area bookkeeping looks like the stock ROM's: the three
        //watermarks in ascending order and all inside RAM. A fresh boot with no BASIC loaded
        //has them all at 0, which passes; a different ROM's layout will almost certainly
        //fail. Best-effort by nature - a foreign ROM that happens to satisfy the ordering
        //would be misjudged as supported, and the debugger would show nonsense.
        public static bool RomLooksSupported(IIndexer memory)
        {
            var areaStart = MemUtils.WordAt(memory, VariableAreaStart);
            var scanWatermark = MemUtils.WordAt(memory, ScanWatermark);
            var creationWatermark = MemUtils.WordAt(memory, CreationWatermark);
            return areaStart <= scanWatermark
                && scanWatermark <= creationWatermark
                && creationWatermark <= MaxAreaPointer;
        }
    }
}