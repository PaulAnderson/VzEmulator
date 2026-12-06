using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace VzEmulator.Screen
{
    public class ScreenConstants
    {
        //The machine's own screen. Everything here is the shape the hardware presents, not a guess.
        internal const int MachineColumns = 32;
        internal const int MachineRows = 16;

        //The debugger's byte view, which has always been wider than the machine's screen because it
        //shows an address, eight bytes and a glyph column.
        internal const int MemoryViewColumns = 48;
        internal const int MemoryViewRows = 16;

        //The code view wants more columns still: an address, the bytes, a mnemonic, its operands and
        //a label for a branch target do not fit in 32, and truncating a line would hide the branch.
        internal const int CodeViewColumns = 64;
        internal const int CodeViewRows = 16;

        internal static Color[] ColourModecolours => new Color[]
   {
            VzConstants.Colour.VZ_BR_GREEN,
            VzConstants.Colour.VZ_YELLOW,
            VzConstants.Colour.VZ_BLUE,
            VzConstants.Colour.VZ_RED,
            VzConstants.Colour.VZ_BUFF,
            VzConstants.Colour.VZ_CYAN,
            VzConstants.Colour.VZ_MAGENTA,
            VzConstants.Colour.VZ_ORANGE,
   };
        internal static Color[] ResolutionModecolours => new Color[]
        {
            VzConstants.Colour.VZ_BLACK,
            VzConstants.Colour.VZ_BR_GREEN,
            VzConstants.Colour.VZ_BLACK,
            VzConstants.Colour.VZ_BUFF,
        };

        [Flags]
        public enum ExtendedGraphicsModeFlags : byte
        {
            None = 0,
            BankSwitch1 = 1,
            BankSwitch2 = 2,
            GM0 = 4,
            GM1 = 8,
            GM2 = 16,
            SG6 = 32,
            CSS_BackColour = 64,
            G_A_graphics = 128
        }
        //Extended graphics
        //bits 0-5 set from extendedGraphicsLatch.value
        //bits 0,1 are bank switching. Handled in VideoMemory.cs rather than here
        //bit 2 (4)  => 6847 GM0
        //bit 3 (8)  => 6847 GM1 (Held high in unmodified vz. For compatiblity with unmodified, this could be defaulted high) 
        //bit 4 (16) => 6847 GM2
        //bit 5 (32)=> /INT/EXT (0 for Internal chargen/Semigraphics 4, 1 for External chargen/Semigraphics 6)
        //bit 6,7 set from original output latch values for graphics mode & backcolor
        //
        // GM0,1,2 Mode
        //0,0,0 CG1 - 64x64 4 Colour. 3 scan lines per pixel
        //0,0,1 RG1 - 128x64 2 Colour
        //0,1,0 CG2 - 128x64 4 Colour
        //0,1,1 RG2 - 128x96 2 Colour. 2 scan lines per pixel
        //1,0,0 CG3 - 128x96 4 Colour
        //1,0,1 RG3 - 128x192 2 Colour. 1 scan line per pixe
        //1,1,0 CG6 - 128x192 4 Colour
        //1,1,1 RG6 - 256x192 2 Colour
    }
}
