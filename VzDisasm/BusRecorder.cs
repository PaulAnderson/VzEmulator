using System;
using System.Collections.Generic;
using VzEmulator;

namespace VzDisasm
{
    // Watches the bus during a headless boot. Two things are recorded:
    //  - port hits, so the listing header can name the peripherals that were actually used;
    //  - memory *writes* only, so the most-written addresses get generated Dxxxx names.
    // Memory reads are deliberately ignored: every instruction fetch is a read, so a
    // read counter would label the whole ROM.
    public class BusRecorder
    {
        private readonly int[] portHits = new int[0x10000];
        private readonly int[] memoryWrites = new int[0x10000];
        private readonly List<int> touchedPorts = new List<int>();

        public void Attach(ICpu cpu)
        {
            cpu.PortAccess += OnPortAccess;
            cpu.MemoryAccess += OnMemoryAccess;
        }

        public int PortHitsAt(int address)
        {
            return address >= 0 && address < 0x10000 ? portHits[address] : 0;
        }

        public int MemoryWritesAt(int address)
        {
            return address >= 0 && address < 0x10000 ? memoryWrites[address] : 0;
        }

        public IEnumerable<int> PortsTouched()
        {
            return touchedPorts;
        }

        // The most-written addresses, most first, ties broken by address for a stable order.
        public List<int> MostWrittenAddresses(int limit)
        {
            var order = new List<int>();
            for (var address = 0; address < 0x10000; address++)
            {
                if (memoryWrites[address] > 0)
                    order.Add(address);
            }

            order.Sort(delegate(int a, int b)
            {
                var byCount = memoryWrites[b].CompareTo(memoryWrites[a]);
                return byCount != 0 ? byCount : a.CompareTo(b);
            });

            if (order.Count > limit)
                order.RemoveRange(limit, order.Count - limit);
            return order;
        }

        private void OnPortAccess(object sender, BusEventArgs e)
        {
            var port = e.Address & 0xFFFF;
            if (portHits[port] == 0)
                touchedPorts.Add(port);
            portHits[port]++;
        }

        private void OnMemoryAccess(object sender, BusEventArgs e)
        {
            if (!e.IsRead)
                memoryWrites[e.Address & 0xFFFF]++;
        }
    }
}