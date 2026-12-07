using VzEmulator;
using VzEmulator.Debug;

namespace VzDisasm
{
    // Names for the addresses the emulator documents but the disassembler cannot infer:
    // the RST vectors (Z80Disassembler deliberately skips naming them) and the VzConstants
    // pointer locations. Assigned as *generated* names so any rename the user later makes
    // supersedes them.
    public static class DefaultLabels
    {
        public static void AssignGenerated(AddressLabels labels)
        {
            labels.AssignGenerated(0x0000, "RST00");
            labels.AssignGenerated(0x0008, "RST08");
            labels.AssignGenerated(0x0010, "RST10");
            labels.AssignGenerated(0x0018, "RST18");
            labels.AssignGenerated(0x0020, "RST20");
            labels.AssignGenerated(0x0028, "RST28");
            labels.AssignGenerated(0x0030, "RST30");
            labels.AssignGenerated(0x0038, "RST38");

            labels.AssignGenerated(VzConstants.UserExecWordPtr, "USER_EXEC_PTR");
            labels.AssignGenerated(VzConstants.StartBasicProgramPtr, "BASIC_START_PTR");
            labels.AssignGenerated(VzConstants.EndBasicProgramPtr, "BASIC_END_PTR");
            labels.AssignGenerated(VzConstants.DimVariablesPtr, "DIM_VARS_PTR");
            labels.AssignGenerated(VzConstants.EndOfBasicStackPtr, "BASIC_STACK_PTR");
            labels.AssignGenerated(VzConstants.InterruptHookPtr, "INT_HOOK_PTR");
            labels.AssignGenerated(VzConstants.StartOfInputBufferPtr, "INPUT_BUF_PTR");
            labels.AssignGenerated(VzConstants.CopyOfOutputLatchPtr, "OUT_LATCH_COPY");
            labels.AssignGenerated(VzConstants.CursorPositionPtr, "CURSOR_POS_PTR");
            labels.AssignGenerated(VzConstants.OutputDevicePtr, "OUTPUT_DEV_PTR");

            //The disk drives poll this ROM hook (Drive.cs / FluxDrive.cs
            //DosInitRoutineAddress); worth a name even offline.
            labels.AssignGenerated(0x4B08, "DRIVE_INIT_HOOK");
        }
    }
}