using System.Windows.Forms;

namespace VzEmulator.Peripherals
{
    //The char -> (key char, key code, pause) mapping, shared by the paste-text
    //path (Keyboard.QueueKeys) and the VNC keysym mapper, so both paths produce
    //identical queue entries for the same character.
    //
    //Symbols the ROM's shift-gate swallows (see QueueKeys' original comment)
    //carry pauseAfterKey, which queues an idle-keyboard-scan entry afterwards
    //so the gate is cleared before the next key arrives. Characters not listed
    //here - letters, digits and '-' among them - are handled by the matrix's
    //char branch and need no entry.
    internal static class VzKeyTable
    {
        public static bool TryGet(char c, out char keyChar, out Keys keyCode, out bool pauseAfterKey)
        {
            keyChar = c;
            keyCode = Keys.None;
            pauseAfterKey = false;

            switch (c)
            {
                case '@': keyCode = Keys.Shift; keyChar = '0'; pauseAfterKey = true; return true;
                case '!': keyCode = Keys.Shift; keyChar = '1'; pauseAfterKey = true; return true;
                case '"': keyCode = Keys.Shift; keyChar = '2'; pauseAfterKey = true; return true;
                case '#': keyCode = Keys.Shift; keyChar = '3'; pauseAfterKey = true; return true;
                case '$': keyCode = Keys.Shift; keyChar = '4'; pauseAfterKey = true; return true;
                case '%': keyCode = Keys.Shift; keyChar = '5'; pauseAfterKey = true; return true;
                case '&': keyCode = Keys.Shift; keyChar = '6'; pauseAfterKey = true; return true;
                case '\'': keyCode = Keys.Shift; keyChar = '7'; pauseAfterKey = true; return true;
                case '(': keyCode = Keys.Shift; keyChar = '8'; pauseAfterKey = true; return true;
                case ')': keyCode = Keys.Shift; keyChar = '9'; pauseAfterKey = true; return true;
                case '^': keyCode = Keys.Shift; keyChar = 'n'; pauseAfterKey = true; return true; //Up arrow symbol
                case '|': keyCode = Keys.Shift; keyChar = 'n'; pauseAfterKey = true; return true; //Up arrow symbol
                case '[': keyCode = Keys.Shift; keyChar = 'o'; pauseAfterKey = true; return true;
                case ']': keyCode = Keys.Shift; keyChar = 'p'; pauseAfterKey = true; return true;
                case '/': keyCode = Keys.Shift; keyChar = 'k'; pauseAfterKey = true; return true;
                case '?': keyCode = Keys.Shift; keyChar = 'l'; pauseAfterKey = true; return true;
                case '\\': keyCode = Keys.Shift; keyChar = 'm'; pauseAfterKey = true; return true;
                case '<': keyCode = Keys.Shift | Keys.Oemcomma; pauseAfterKey = true; return true;
                case '>': keyCode = Keys.Shift | Keys.OemPeriod; pauseAfterKey = true; return true;
                case '+': keyCode = Keys.Shift | Keys.Oemplus; pauseAfterKey = true; return true;
                case ',': keyCode = Keys.Oemcomma; pauseAfterKey = true; return true;
                case '=': keyCode = Keys.Oemplus; pauseAfterKey = true; return true;
                case '*': keyCode = Keys.Shift | Keys.Oem7; keyChar = ':'; return true; //todo encode c and keycode
                //Rows added for VNC: the matrix scans these keys but the original
                //paste table did not cover them.
                case '.': keyCode = Keys.OemPeriod; pauseAfterKey = true; return true;
                case ';': keyCode = Keys.Oem1; return true;
                case ':': keyCode = Keys.Oem7; return true;
                default: return false;
            }
        }
    }
}