using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace VzEmulator.Peripherals
{
    public class PeripheralRouter
    {
        private List<IPeripheral> AttachedDevices;

        public PeripheralRouter()
        {
            AttachedDevices = new List<IPeripheral>();
        }
        public PeripheralRouter Add(IPeripheral peripheral)
        {
            AttachedDevices.Add(peripheral);
            return this;
        }

        public PeripheralRouter Remove(IPeripheral peripheral)
        {
            //Two devices claiming the same port range would both be visited on writes,
            //so swapping one out has to remove the other first.
            AttachedDevices.Remove(peripheral);
            return this;
        }

        public byte? HandlePortRead(ushort address)
        {
            foreach (var device in AttachedDevices)
            {
                if (device.PortRange!=null && address >= device.PortRange.Item1 && address <= device.PortRange.Item2 )
                {
                    return device.HandlePortRead(address); 
                }
            }
            return null;
        }
        public void HandlePortWrite(ushort address, byte value)
        {
            foreach (var device in AttachedDevices)
            {
                if (device.PortRange != null && address >= device.PortRange.Item1 && address <= device.PortRange.Item2)
                {
                    device.HandlePortWrite(address,value);
                }
            }
        }
        public byte? HandleMemoryRead(ushort address)
        {
            //Count down from top of list to avoid errors when a device is removed during the read. The ROM placeholder is always last, so it will be checked last, and will not shadow any other device's answer.
            for (var deviceNumber = AttachedDevices.Count - 1; deviceNumber >= 0; deviceNumber--)
            {
                var device = AttachedDevices[deviceNumber];
                if (device.MemoryRange != null && address >= device.MemoryRange.Item1 && address <= device.MemoryRange.Item2)
                {
                    byte? value = device.HandleMemoryRead(address);
                    //A null answer means the device has no opinion about this read - the ROM
                    //placeholder always answers null - so keep looking rather than stopping.
                    //The drive's INIT hook at 0x4B08 sits inside the ROM's claimed range and
                    //must not be shadowed by it, or the flag it sets never happens.
                    if (value.HasValue)
                        return value;
                }
            }
             
            return null;
        }
        public bool HandleMemoryWrite(ushort address, byte value)
        {
            bool result = false;
            foreach (var device in AttachedDevices)
            {
                if (device.MemoryRange != null && address >= device.MemoryRange.Item1 && address <= device.MemoryRange.Item2)
                {
                    result |= device.HandleMemoryWrite(address, value);
                }
            }
            return result;
        }

        internal void Reset()
        {
            AttachedDevices.ForEach(x => x.Reset());
        }
    }
}
