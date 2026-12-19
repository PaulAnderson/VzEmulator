using System.Windows.Forms;
using VzEmulator.Peripherals;

namespace VzEmulator.Vnc
{
    //Translates X11 keysyms (what a VNC client sends in KeyEvent messages) into
    //VZ keyboard queue entries. The VZ keyboard scans a fixed matrix, so only
    //keys with a matrix entry are mapped; anything else - Home, PageUp/Down,
    //Escape, Tab, F2-F10, bare modifiers - is ignored rather than guessed at.
    //
    //Printable ASCII goes through the same VzKeyTable the emulator uses when
    //pasting text, so a typed symbol produces exactly the queue entries the
    //paste path would, idle gap included. Keys the matrix does not scan are
    //still offered (the caller filters them with Keyboard.IsKeyValueVZKey),
    //which keeps the fallback honest for characters like '_' that have no entry.
    internal class X11KeysymMapper
    {
        private const uint XkReturn = 0xFF0D;
        private const uint XkBackSpace = 0xFF08;
        private const uint XkLeft = 0xFF51;
        private const uint XkUp = 0xFF52;
        private const uint XkRight = 0xFF53;
        private const uint XkDown = 0xFF54;
        private const uint XkInsert = 0xFF55;
        private const uint XkEnd = 0xFF57;
        private const uint XkDelete = 0xFFFF;
        private const uint XkF1 = 0xFFBE;

        //Returns true when the keysym maps to something worth queueing. keyValue
        //is the character the matrix scans (null for non-character keys), keys
        //is the WinForms key code carrying any Shift flag, and idleGap asks the
        //caller to queue an idle-keyboard-scan entry after the key - needed
        //after shifted symbols to clear the ROM's shift gate.
        public bool TryMap(uint keysym, out int? keyValue, out Keys keys, out bool idleGap)
        {
            keyValue = null;
            keys = Keys.None;
            idleGap = false;

            switch (keysym)
            {
                case XkReturn: keyValue = 13; keys = Keys.Return; return true;
                case XkBackSpace: keyValue = 8; keys = Keys.Back; return true;
                case XkLeft: keys = Keys.Left; return true;
                case XkUp: keys = Keys.Up; return true;
                case XkRight: keys = Keys.Right; return true;
                case XkDown: keys = Keys.Down; return true;
                case XkInsert: keys = Keys.Insert; return true;
                case XkEnd: keys = Keys.End; return true;
                case XkDelete: keys = Keys.Delete; return true;
                case XkF1: keys = Keys.F1; return true;
            }

            //Printable ASCII. Letters, digits and '-' fall through the table to
            //the matrix's char branch; symbols come back with their shift flag
            //and, where the ROM needs it, the idle gap.
            if (keysym >= 0x20 && keysym <= 0x7E)
            {
                var c = (char)keysym;
                char keyChar;
                Keys keyCode;
                bool pause;
                if (VzKeyTable.TryGet(c, out keyChar, out keyCode, out pause))
                {
                    keyValue = keyChar;
                    keys = keyCode;
                    idleGap = pause;
                    return true;
                }
                keyValue = c;
                return true;
            }

            return false;
        }
    }
}