using System;
using System.Collections.Generic;

namespace VzEmulator.Debug
{
    //What the "Execution profile" menu item shows: which addresses the machine ran most. The
    //counts are kept per address, not per opcode, because the addresses are what a memory view
    //and a machine-code listing can be pointed at, and the addresses of a routine sit next to
    //each other - which is why the runs below are what a slow routine looks like.

    public struct AddressCount
    {
        public ushort Address;
        public int Count;                 // times an instruction at this address ran
    }

    public struct HotRun
    {
        public ushort Start;
        public ushort End;                // inclusive, so a single address is one byte wide
        public int Addresses;             // how many addresses in the run ran at all
        public long Count;                // times any of them ran
    }

    public class ExecutionProfiler
    {
        //One counter per address, so counting an instruction is an array write: nothing is
        //allocated, nothing is boxed, and the cost per instruction does not depend on what is
        //running. Machine.Z80OnAfterInstructionExecution calls this for every instruction,
        //whether or not a profile has been asked for, because it is cheaper than the clock
        //sync and event handling that already runs there. Reset clears it, so one routine can
        //be measured on its own.

        private int[] Counts = new int[0x10000];
        private int HighestCountSeen;
        private int AddressesUsed;

        public long InstructionsCounted { get; set; }
        public int AddressesCounted => AddressesUsed;
        public int HighestCount => HighestCountSeen;

        public void CountExecutedInstruction(ushort address)
        {
            var count = ++Counts[address];
            InstructionsCounted += 1;
            if (count == 1)
                AddressesUsed += 1;
            if (count > HighestCountSeen)
                HighestCountSeen = count;
        }

        public void Reset()
        {
            //A fresh array rather than clearing 64K entries one at a time. Nothing else holds
            //the old one: the views read the counts when they are asked for, not after each
            //instruction.
            Counts = new int[0x10000];
            HighestCountSeen = 0;
            AddressesUsed = 0;
            InstructionsCounted = 0;
        }

        public bool NothingCounted => InstructionsCounted == 0;

        //The addresses that ran most, most first. Ties are broken by address so the same run
        //always reads the same way.
        public List<AddressCount> Hotspots(int limit)
        {
            var found = CollectHotspots();
            found.Sort((a, b) => a.Count != b.Count ? b.Count.CompareTo(a.Count) : a.Address.CompareTo(b.Address));
            if (found.Count > limit)
                found.RemoveRange(limit, found.Count - limit);
            return found;
        }

        //Runs of addresses next to each other that ran, by how much they ran altogether. A
        //machine-code loop is one of these, so this is the view that names the routine; the
        //addresses inside it are not listed separately because the run already counts them.
        public List<HotRun> BusiestRuns(int limit)
        {
            var runs = CollectRuns();
            runs.Sort((a, b) => a.Count != b.Count ? b.Count.CompareTo(a.Count) : a.Start.CompareTo(b.Start));
            if (runs.Count > limit)
                runs.RemoveRange(limit, runs.Count - limit);
            return runs;
        }

        private List<AddressCount> CollectHotspots()
        {
            var found = new List<AddressCount>();
            for (var address = 0; address < Counts.Length; address++)
            {
                if (Counts[address] > 0)
                    found.Add(new AddressCount { Address = (ushort)address, Count = Counts[address] });
            }
            return found;
        }

        private List<HotRun> CollectRuns()
        {
            var runs = new List<HotRun>();
            var start = -1;
            var addresses = 0;
            long total = 0;

            for (var address = 0; address <= Counts.Length; address++)
            {
                var ran = address < Counts.Length && Counts[address] > 0;
                if (ran)
                {
                    if (start < 0)
                        start = address;
                    total += Counts[address];
                    addresses += 1;
                }
                else if (start >= 0)
                {
                    runs.Add(new HotRun
                    {
                        Start = (ushort)start,
                        End = (ushort)(address - 1),
                        Addresses = addresses,
                        Count = total
                    });
                    start = -1;
                    addresses = 0;
                    total = 0;
                }
            }
            return runs;
        }

        //How many addresses next to this one also ran, which is what tells a row in the
        //address list whether it is part of a run.
        public int RunLengthThrough(ushort address)
        {
            if (Counts[address] == 0)
                return 0;
            var length = 1;
            for (var before = address - 1; before >= 0 && Counts[before] > 0; before--)
                length += 1;
            for (var after = address + 1; after < Counts.Length && Counts[after] > 0; after++)
                length += 1;
            return length;
        }

        public int CountAt(ushort address)
        {
            return Counts[address];
        }
    }
}
