using VzEmulator;

namespace VzDisasm
{
    // Names for the documented IO ports. These stay out of AddressLabels: port numbers
    // overlap memory addresses, and the disassembler's own Lxxxx names would fight the
    // peripheral names there. Instead the boot recorder notes which ports were hit and
    // the listing header carries them as '# io' comments.
    public static class DeviceMap
    {
        public static string NameForPort(int port)
        {
            if (port == 0x0E)
                return "PRINTER_PORT";
            if (port >= 0x10 && port <= 0x1F)
                return "DRIVE_PORT";
            if (port >= VzConstants.AuExtendedGraphicsLatchPortStart
                && port <= VzConstants.AuExtendedGraphicsLatchPortEnd)
                return "AU_KB_LATCH_PORT";
            if (port >= VzConstants.DeExtendedGraphicsLatchPortStart
                && port <= VzConstants.DeExtendedGraphicsLatchPortEnd)
                return "DE_LATCH_PORT";
            return "P" + port.ToString("X2");
        }
    }
}