using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Markup;

namespace VzEmulator.Peripherals
{
    class Rom : IPeripheral
    {
        public Tuple<ushort, ushort> PortRange => null;
        //The three ROM sockets, for the write gate below: 0 = main (0x0000-0x3FFF), 1 = DOS
        //(0x4000-0x5FFF), 2 = extra (0x6000-0x67FF). A populated socket blocks writes, but a
        //region marked writable lets them through - the ROM bytes live in the memory array
        //(reads never come through this device), so a write that lands there is seen by the
        //cpu immediately, which is what makes a region editable for development.
        private readonly bool[] regionWritable = { false, false, false };

        public Tuple<ushort, ushort> MemoryRange => new Tuple<ushort, ushort>(0, VzConstants.RomExtraEnd);

        public void SetRomRegionWritable(int region, bool writable)
        {
            regionWritable[region] = writable;
        }

        public bool DebugEnabled { get => throw new NotImplementedException(); set => throw new NotImplementedException(); }
        byte csave = 0xf4;
        //Value returned from elsewhere
        public byte? HandleMemoryRead(ushort address)
        {
            return null;
            //ROM patches go here

            //return values representing 'PAUL' in hex for 0x010F onwards
            //if (address >= 0x010F)
            //{
            //    switch (address)
            //    {
            //        case 0x010F:
            //            return 0x50;
            //        case 0x0110:
            //            return 0x41;
            //        case 0x0111:
            //            return 0x55;
            //        case 0x0112:
            //            return 0x4C;
            //        case 0x0113:
            //            return 0x20;
            //        case 0x34AB: //CSAVE Program type;. F0 for basic "T", F1 for machine code, "B",F2 for data "D", F3 for "W" (runs as basic)
            //            if (csave == 0xff) csave = 0;
            //            csave += 1;
            //            return csave;

            //        default:
            //            return null;
            //    }
            //}
            //else
            //{
            //    return null;
            //}
        }
         
        //Block the write unless it lands in a socket region that is marked writable, or
        //outside every socket - areas beyond 0x67FF are ordinary RAM.
        public bool HandleMemoryWrite(ushort address, byte value)
        {
            if (address > VzConstants.RomExtraEnd)
                return false;
            var region = address < RomSlots.DosStart ? 0 : address < RomSlots.ExtraStart ? 1 : 2;
            return !regionWritable[region];
        }

        public byte? HandlePortRead(ushort address)
        {
            return null;
        }

        public void HandlePortWrite(ushort address, byte value)
        {
            //do nothing
        }

        public void Reset()
        {
            //do nothing
        }
    }
}
