using System;

namespace VzEmulator.Debug
{
    //Names for addresses, so a listing can read "JP LOOP" instead of "JP 0X8A40".
    //
    //Two kinds of name live here and they are kept apart on purpose. A generated name is what
    //the disassembler suggests the first time it sees a jump or a call to an address; a given
    //name is what someone typed. A generated name is only ever a placeholder, so it is replaced
    //the moment a name is given, and it never survives a Clear. Keeping them in two arrays also
    //means "rename" can never be undone by the decoder wandering back over the same target.
    //
    //One name per address, held in an array rather than a map, in the same shape as
    //ExecutionProfiler: the addresses are what everything else in the debugger is keyed by, and
    //the lookup then costs nothing no matter how many labels exist.

    public class AddressLabels
    {
        private string[] Given = new string[0x10000];
        private string[] Generated = new string[0x10000];
        private int Named;

        //True once anything has been named, given or generated. The code view uses this to
        //decide whether the rename controls are worth showing.
        public bool AnyLabels => Named > 0;

        //The name to show at an address, or null when there is none. A given name wins.
        public string NameAt(ushort address)
        {
            var name = Given[address];
            if (name != null && name.Length > 0)
                return name;
            name = Generated[address];
            if (name != null && name.Length > 0)
                return name;
            return null;
        }

        public bool HasLabelAt(ushort address)
        {
            return NameAt(address) != null;
        }

        //True when a person, rather than the disassembler, named this address.
        public bool IsRenamed(ushort address)
        {
            var name = Given[address];
            return name != null && name.Length > 0;
        }

        //What someone typed. An empty string clears the name and puts the generated one back.
        public void SetName(ushort address, string name)
        {
            if (name == null)
                name = "";

            var before = Given[address];
            var had = before != null && before.Length > 0;

            Given[address] = name;

            var has = name.Length > 0;
            if (!has && had)
                Named -= 1;
            if (has && !had)
                Named += 1;
        }

        //The name a branch target is called when nothing else has named it. Called once per
        //target, so a target is never given two names and the same address always reads the
        //same way in every listing.
        public string AssignGenerated(ushort address, string name)
        {
            if (Generated[address] != null)
                return NameAt(address);

            Generated[address] = name;
            if (!IsRenamed(address))
                Named += 1;
            return name;
        }

        public void Clear()
        {
            Given = new string[0x10000];
            Generated = new string[0x10000];
            Named = 0;
        }
    }
}