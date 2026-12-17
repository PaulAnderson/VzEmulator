using System;
using System.Collections.Generic;

namespace VzEmulator.Debug
{
    //What a byte at an address turned out to be. Code is an instruction the table knows,
    //Undocumented is something the hardware really does that no manual describes, and Data is a
    //byte the table has no answer for.
    public enum DecodedKind { Code, Undocumented, Data }

    //What a row does beyond naming itself. The flags are read together: the code view marks a
    //branch, the label generator asks about call targets, the tracer wants to know whether
    //control left the row.
    [Flags]
    public enum InstructionFlags
    {
        None = 0,
        Branch = 1,
        Conditional = 2,
        Call = 4,
        Relative = 8,
        Reset = 16
    }

    //One row of the instruction table: what it is called, what follows the mnemonic, how many
    //bytes it takes, and whether a human should be told about it.
    public class OpcodeRow
    {
        public String Mnemonic;
        public String Template;
        public int Length;
        public bool Undocumented;
        public bool Data;
        public InstructionFlags Flags;
    }

    //A decoded instruction, ready to draw. Operands come back from Decode already rendered
    //except for "@@", which Text replaces with a label or an address. That is the whole reason
    //renaming a label changes every row that names it without anything being re-decoded.
    public class DecodedInstruction
    {
        public ushort Address;
        public int Length;
        public DecodedKind Kind;
        public String Mnemonic;
        public String Operands;
        public String Bytes;
        public InstructionFlags Flags;
        public bool HasTarget;
        public ushort Target;

        public bool IsBranch { get { return (Flags & InstructionFlags.Branch) != InstructionFlags.None; } }
        public bool IsConditional { get { return (Flags & InstructionFlags.Conditional) != InstructionFlags.None; } }
        public bool IsCall { get { return (Flags & InstructionFlags.Call) != InstructionFlags.None; } }
        public bool IsReset { get { return (Flags & InstructionFlags.Reset) != InstructionFlags.None; } }
        public bool IsRelative { get { return (Flags & InstructionFlags.Relative) != InstructionFlags.None; } }
        public bool IsUndocumented { get { return Kind == DecodedKind.Undocumented; } }
        public bool IsData { get { return Kind == DecodedKind.Data; } }
    }

    //Bytes into instructions.
    //
    //This lives in Debugger and not in the machine world because nothing the machine does
    //depends on it: the Z80 is Z80dotNet's, and neither Machine.cs nor Peripherals ever asks
    //what an opcode means. Whoever wants to read memory constructs one.
    //
    //Every length here was measured against Z80dotNet rather than copied from a manual, and for
    //a reason worth keeping. The indexed group is not the tidy rule the manuals give: behind a
    //DD or FD prefix some opcodes gain a displacement, some name a half-register instead of H or
    //L, and some the prefix binds to nothing at all. The disassembler follows that, and where the
    //CPU and the hardware disagree about a length the cross-check in Machine.cs names it rather
    //than the listing quietly being wrong.
    public class Z80Disassembler
    {
        //The register fields, as the Z80 encodes them. In an LD r,r' the source half is the low
        //three bits and the destination half is bits five to three, which is constant within each
        //eighth and is why 0x40 to 0x47 are all "LD B, ...".
        private static readonly String[] Register8 = new String[] { "B", "C", "D", "E", "H", "L", "(HL)", "A" };
        private static readonly String[] RegisterPair = new String[] { "BC", "DE", "HL", "SP" };

        //Push and pop name the accumulator pair where the other pair fields name SP.
        private static readonly String[] StackPair = new String[] { "BC", "DE", "HL", "AF" };

        //The E0 and F0 blocks condition on overflow, parity and sign rather than on carry.
        private static readonly String[] CarryCondition = new String[] { "NZ", "Z", "NC", "C" };
        private static readonly String[] SignCondition = new String[] { "PO", "PE", "P", "M" };

        private static readonly String[] ShiftNames = new String[] { "RLC", "RRC", "RL", "RR", "SLA", "SLL", "SRA" };

        //Which register an ED IN/OUT names, indexed by the three bits above the low three. The
        //empty slot is the one that has no register at all: 0x70 and 0x71 land there and mean
        //nothing.
        private static readonly String[] ExtendedRegister = new String[] { "B", "C", "D", "E", "H", "L", null, "A" };

        //The instructions in the last column of each eighth of the ED block, in the order they
        //appear at 0x47, 0x4F, 0x57, 0x5F, 0x67, 0x6F, 0x77 and 0x7F. The last two are empty:
        //0x77 and 0x7F are the two slots with no instruction at all.
        private static readonly String[] ExtendedMisc = new String[]
        {
            "LD I, A", "LD R, A", "LD A, I", "LD A, R", "RRD", "RLD", null, null
        };

        //The interrupt mode selected by each of 0x46, 0x4E, 0x56, 0x5E, 0x66, 0x6E, 0x76 and
        //0x7E. It does not fall out of a formula, so it is written out, as is which of them a
        //manual describes: the rest are duplicates that land on the same mode.
        private static readonly int[] ExtendedIm = new int[] { 0, 1, 1, 2, 1, 1, 1, 2 };
        private static readonly bool[] DocumentedIm = new bool[] { true, false, true, true, false, false, false, false };

        private static readonly OpcodeRow[] Unprefixed = BuildUnprefixed();
        private static readonly OpcodeRow[] ShiftPrefixed = BuildShiftPrefixed();
        private static readonly OpcodeRow[] ExtendedPrefixed = BuildExtendedPrefixed();

        private IMemoryAccessor Memory;
        private AddressLabels Labels;

        public Z80Disassembler(IMemoryAccessor memory)
        {
            Memory = memory;
        }

        //Rows are named through this table when the text is formed, so a name can change between
        //two draws of the same listing.
        public void UseLabels(AddressLabels labels)
        {
            Labels = labels;
        }

        //One instruction at an address. A byte that is not there reads as zero rather than
        //throwing, so a walk can stop where the memory does instead of running off the end.
        public DecodedInstruction Decode(ushort address)
        {
            return DecodeAt((int)address);
        }

        //How long the instruction at an address is. This is the same answer the listing gives,
        //which is the whole of what the instruction tracer used to guess for itself.
        public int LengthAt(ushort address)
        {
            return Decode((ushort)address).Length;
        }

        //A walk from Start to End inclusive. The cap counts rows rather than bytes, and
        //TruncatedAt says where it stopped so the view can name the rest instead of pretending
        //there was none.
        public List<DecodedInstruction> Disassemble(ushort start, ushort end, int maxRows)
        {
            var lines = new List<DecodedInstruction>();
            var address = (int)start;
            StoppedEarly = false;
            TruncatedAt = (ushort)0;

            while (address <= end)
            {
                if (lines.Count >= maxRows || address >= Memory.Size)
                {
                    TruncatedAt = (ushort)address;
                    StoppedEarly = true;
                    return lines;
                }

                var line = DecodeAt(address);
                lines.Add(line);
                address += line.Length;
            }

            return lines;
        }

        //The address a walk stopped at when it stopped early rather than reaching the end.
        public ushort TruncatedAt;
        public bool StoppedEarly;

        //Every instruction anywhere in memory that branches or calls an address. A reference can
        //come from anywhere, so this walks the whole space, and it is by far the slowest thing
        //here. Each answer is kept for that reason: a listing re-renders every ten milliseconds
        //and a click on a label must never start a scan again.
        private readonly Dictionary<ushort, List<DecodedInstruction>> References =
            new Dictionary<ushort, List<DecodedInstruction>>();

        public List<DecodedInstruction> FindReferences(ushort target)
        {
            List<DecodedInstruction> found;
            if (!References.TryGetValue(target, out found))
            {
                found = ScanForReferences(target);
                References[target] = found;
            }
            return found;
        }

        //A linear walk from zero, which is the only way to be sure a reference was not missed.
        //It is also the only way a linear walk can be wrong: it decodes data as code, and once
        //one byte is misread every address after it in that stretch is too. So this is what a
        //flat scan finds, not every possible reference — an address reached by falling through, or
        //by a jump through a register, is not in the list.
        private List<DecodedInstruction> ScanForReferences(ushort target)
        {
            var found = new List<DecodedInstruction>();
            var address = 0;

            while (address < Memory.Size)
            {
                var line = DecodeAt(address);
                if (line.HasTarget && line.Target == target)
                    found.Add(line);
                address += line.Length;
            }

            return found;
        }

        //The one place text is formed, so the code view and the trace always agree.
        public String Text(DecodedInstruction line)
        {
            var operands = line.Operands;

            if (line.HasTarget)
                operands = operands.Replace("@@", TargetText(line));

            if (operands == null || operands == "")
                return line.Mnemonic;
            return line.Mnemonic + " " + operands;
        }

        //How a target reads: the label if there is one, the address if there is not.
        public String TargetText(DecodedInstruction line)
        {
            if (Labels != null)
            {
                var name = Labels.NameAt(line.Target);
                if (name != null && name != "")
                    return name;
            }
            return "0X" + String.Format("{0:X4}", line.Target);
        }

        //Give a target a name the first time it is seen, so a listing reads "JP L8A40" instead of
        //the same address over and over. A name already there is never replaced. RST is excluded
        //on purpose: eight fixed addresses get no more use from a name than "RST 00" already has,
        //and the request was for the jump and call targets that the profile pointed at.
        //
        //A call target is named with S rather than R, because R already means a register pair in
        //this listing's own mnemonics (LD BC, JR NZ), and a label reading R8A12 next to them reads
        //like a register rather than like a name.
        public void NameTarget(DecodedInstruction line)
        {
            if (!line.HasTarget || Labels == null)
                return;
            Labels.AssignGenerated(line.Target, (line.IsCall ? "S" : "L") + String.Format("{0:X4}", line.Target));
        }

        private DecodedInstruction DecodeAt(int address)
        {
            var first = ByteAt(address);

            if (first == 0xDD || first == 0xFD)
                return DecodeIndexed(address, first);
            if (first == 0xCB)
                return DecodeShift(address, "", false);
            if (first == 0xED)
                return DecodeExtended(address);

            return DecodePlain(address, first, Unprefixed[first]);
        }

        private DecodedInstruction DecodePlain(int address, int opcode, OpcodeRow row)
        {
            if (row.Data)
                return DataRow(address, row.Length);

            return CodeLine(address, row.Length, row, "HL", "(HL)", opcode, 0);
        }

        //DD and FD. The length is what the hardware consumes; the meaning is what the unprefixed
        //opcode does with the index put where HL was. Those are decided separately because the
        //indexed group is where the tidy rule breaks.
        private DecodedInstruction DecodeIndexed(int address, int prefix)
        {
            var second = ByteAt(address + 1);
            var index = prefix == 0xDD ? "IX" : "IY";

            //DD CB and FD CB are indexed shift, rotate and bit instructions, and they are four
            //bytes because the displacement sits between the opcode and the value it works on.
            if (second == 0xCB)
                return DecodeShift(address, index, true);

            //DD ED and FD ED are not an indexed form of anything, and they are not two
            //instructions either.
            if (Unprefixed[second].Data)
                return DataRow(address, IndexedLength(second));

            return CodeLine(address, IndexedLength(second), Unprefixed[second],
                            index, IndirectText(second, index, address), second, 0);
        }

        //CB, and CB behind DD or FD. The second byte carries both halves: the shift or rotate it
        //names, and the bit or register it works on.
        private DecodedInstruction DecodeShift(int prefixAddress, String index, bool indexed)
        {
            var opcodeAddress = indexed ? prefixAddress + 1 : prefixAddress;
            var second = ByteAt(opcodeAddress + 1);
            var start = indexed ? prefixAddress : opcodeAddress;
            var length = indexed ? 4 : 2;

            if (ShiftPrefixed[second].Data)
                return DataRow(start, length);

            //The displacement follows the opcode in the indexed form, not between the opcode and
            //the value it works on: DD CB 06 03 works on (IX+03), because 06 is the opcode and 03
            //is the displacement. The unprefixed form has no displacement at all, it is (HL).
            var displacement = indexed
                ? "(" + index + DisplacementText(ByteAt(opcodeAddress + 2)) + ")"
                : "(HL)";

            return CodeLine(start, length, ShiftPrefixed[second], index, displacement, second, (second >> 3) & 7);
        }

        //ED. Only part of the range means anything; the rest is either the block transfers or
        //nothing this machine ever reaches.
        private DecodedInstruction DecodeExtended(int address)
        {
            var second = ByteAt(address + 1);

            if (ExtendedPrefixed[second].Data)
                return DataRow(address, 2);

            return CodeLine(address, ExtendedPrefixed[second].Length, ExtendedPrefixed[second],
                            "HL", "(HL)", second, 0);
        }

        //The fields a template is filled from. One of these per row, so rendering reads as
        //substitution rather than as a chain of cases.
        private class Fields
        {
            public String Reg8;
            public String Dest8;
            public String Pair;
            public String StackPair;
            public String Cond;
            public String SignCond;
            public String Bit;
            public String Index;
            public String Indirect;
            public int Address;
            public int Length;
            public int RstTarget;
        }

        private DecodedInstruction CodeLine(int address, int length, OpcodeRow row, String index,
                                            String indirect, int opcode, int bit)
        {
            var fields = new Fields();
            fields.Address = address;
            fields.Length = length;
            fields.Index = index;
            fields.Indirect = indirect;
            fields.Reg8 = Reg8Text(opcode & 7, index, indirect);
            fields.Dest8 = Reg8Text(opcode >> 3 & 7, index, indirect);
            fields.Pair = RegisterPair[opcode >> 4 & 3];
            fields.StackPair = StackPair[opcode >> 4 & 3];
            fields.Cond = CarryCondition[opcode >> 3 & 3];
            fields.SignCond = SignCondition[opcode >> 3 & 3];
            fields.Bit = String.Format("{0}", bit & 7);
            fields.RstTarget = (opcode >> 3 & 7) * 8;

            var line = new DecodedInstruction();
            line.Address = (ushort)address;
            line.Length = length;
            line.Flags = row.Flags;
            line.Kind = row.Undocumented ? DecodedKind.Undocumented : DecodedKind.Code;
            line.Mnemonic = row.Mnemonic;
            line.Operands = Render(row.Template, fields);
            line.Bytes = BytesText(address, length);

            //A target is whatever the template asks to fill in, which leaves out RET, JP (HL) and
            //JP IX, and RST, which names its own target in the operand instead.
            line.HasTarget = row.Template != null && row.Template.IndexOf("@@") >= 0;
            if (line.HasTarget)
            {
                if ((row.Flags & InstructionFlags.Relative) != InstructionFlags.None)
                    line.Target = (ushort)(address + length + (sbyte)ByteAt(address + length - 1));
                else
                    line.Target = WordAt(address + length - 2);
            }

            return line;
        }

        private DecodedInstruction DataRow(int address, int length)
        {
            var line = new DecodedInstruction();
            line.Address = (ushort)address;
            line.Length = length;
            line.Kind = DecodedKind.Data;
            line.Mnemonic = "DB";
            line.Operands = ByteText(ByteAt(address));
            line.Bytes = BytesText(address, length);
            return line;
        }

        //Fill a template. "@RT" is replaced before "@R" because the first is a prefix of the
        //second, and "@N" and "@W" are the last byte and the last two bytes, which is true of
        //every row in the table and is why no row needs to say where its operand starts.
        private String Render(String template, Fields fields)
        {
            if (template == null)
                return "";

            //The operands start after the mnemonic, because the mnemonic is the first word of the
            //template and Text() puts it back in front. A template with no space is a bare
            //mnemonic, so it has no operands at all.
            var space = template.IndexOf(' ');
            var text = space < 0 ? "" : template.Substring(space + 1);

            text = text.Replace("@RT", String.Format("{0:X2}", fields.RstTarget));
            if (text.IndexOf("@N") >= 0)
                text = text.Replace("@N", Immediate8Text(ByteAt(fields.Address + fields.Length - 1)));
            if (text.IndexOf("@W") >= 0)
                text = text.Replace("@W", Immediate16Text(fields.Address + fields.Length - 2));

            text = text.Replace("@R", fields.Dest8);
            text = text.Replace("@S", fields.Reg8);
            text = text.Replace("@P", fields.Pair);
            text = text.Replace("@Q", fields.StackPair);
            text = text.Replace("@C", fields.Cond);
            text = text.Replace("@K", fields.SignCond);
            text = text.Replace("@B", fields.Bit);
            text = text.Replace("@H", fields.Indirect);
            text = text.Replace("@IX", fields.Index);
            return text;
        }

        //A register name in whatever mode the listing is in. Half-registers only exist behind a
        //prefix, and the (HL) slot becomes the indexed one.
        private String Reg8Text(int index, String indexName, String indirect)
        {
            if (indexName == null || indexName == "HL")
                return Register8[index];
            if (index == 4)
                return indexName + "H";
            if (index == 5)
                return indexName + "L";
            if (index == 6)
                return indirect;
            return Register8[index];
        }

        //The memory operand an indexed row uses. An opcode that binds the index gets a
        //displacement; the whole-index opcodes such as LD IX,nn get the bare register.
        private String IndirectText(int second, String indexName, int address)
        {
            if (UsesDisplacement(second))
                return "(" + indexName + DisplacementText(ByteAt(address + 2)) + ")";
            return "(" + indexName + ")";
        }

        //The magnitude of a negative displacement has to be negated before it is masked, or
        //0xFB would print as -7B rather than -05.
        private String DisplacementText(int displacement)
        {
            if (displacement >= 0x80)
                return "-" + String.Format("{0:X2}", -displacement & 0x7F);
            return "+" + String.Format("{0:X2}", displacement);
        }

        private String ByteText(int value)
        {
            return String.Format("{0:X2}", value & 0xFF);
        }

        private String WordText(int address)
        {
            return String.Format("{0:X4}", WordAt(address));
        }

        //Operands carry the same 0X prefix as the branch targets do, because MemUtils.StringToUShort
        //takes that form and so an operand copied out of a listing can be typed into the box it
        //came from. The raw bytes column and DB do not, because those are the bytes themselves.
        private String Immediate8Text(int value)
        {
            return "0X" + ByteText(value);
        }

        private String Immediate16Text(int address)
        {
            return "0X" + WordText(address);
        }

        private String BytesText(int address, int length)
        {
            var text = "";
            for (var offset = 0; offset < length; offset++)
            {
                if (offset > 0)
                    text += " ";
                text += ByteText(ByteAt(address + offset));
            }
            return text;
        }

        private int ByteAt(int address)
        {
            if (address < 0 || address >= Memory.Size)
                return 0;
            return Memory[address] & 0xFF;
        }

        private ushort WordAt(int address)
        {
            return (ushort)(ByteAt(address) | (ByteAt(address + 1) << 8));
        }

        //Which of the three things a DD or FD prefix does to an opcode: it puts a displacement in
        //front of the operand, it makes H and L name a half-register, or it names the index.
        private static bool UsesDisplacement(int second)
        {
            return second == 0x36 || UsesHlIndirect(second);
        }

        //Opcodes whose (HL) becomes (IX+d). This set is measured rather than derived: it is every
        //opcode that touches HL as an address, which is not the same as the set a manual implies.
        private static bool UsesHlIndirect(int second)
        {
            return second == 0x34 || second == 0x35 || second == 0x46 || second == 0x4E
                || second == 0x56 || second == 0x5E || second == 0x66 || second == 0x6E || second == 0x7E
                || (second >= 0x70 && second <= 0x77 && second != 0x76)
                || second == 0x86 || second == 0x8E || second == 0x96 || second == 0x9E
                || second == 0xA6 || second == 0xAE || second == 0xB6 || second == 0xBE;
        }

        //Opcodes that gain a byte behind a prefix. It is the half-register cases, the whole-index
        //cases, and the three word-load opcodes whose index the prefix names.
        private static bool BindsIndex(int second)
        {
            if (second == 0x21 || second == 0x22 || second == 0x2A)
                return true;

            return second == 0x09 || second == 0x19 || second == 0x23 || second == 0x29
                || second == 0x2B || second == 0x39
                || second == 0xE1 || second == 0xE3 || second == 0xE5
                || second == 0xE9 || second == 0xF9
                || (second >= 0x24 && second <= 0x26) || (second >= 0x2C && second <= 0x2E)
                || (second >= 0x44 && second <= 0x45) || (second >= 0x4C && second <= 0x4D)
                || (second >= 0x54 && second <= 0x55) || (second >= 0x5C && second <= 0x5D)
                || (second >= 0x60 && second <= 0x65) || second == 0x67 || second == 0x6F
                || (second >= 0x68 && second <= 0x6D) || second == 0x7C || second == 0x7D
                || (second >= 0x84 && second <= 0x85) || (second >= 0x8C && second <= 0x8D)
                || (second >= 0x94 && second <= 0x95) || (second >= 0x9C && second <= 0x9D)
                || (second >= 0xA4 && second <= 0xA5) || (second >= 0xAC && second <= 0xAD)
                || (second >= 0xB4 && second <= 0xB5) || (second >= 0xBC && second <= 0xBD);
        }

        //How many bytes an indexed form takes. A displacement adds two because it and the operand
        //it sits in front of are both there; a bare index adds one because the prefix byte itself
        //has to be paid for.
        private int IndexedLength(int second)
        {
            var plain = PlainLength(second);
            if (UsesDisplacement(second))
                return plain + 2;
            if (BindsIndex(second))
                return plain + 1;
            return plain;
        }

        //How many bytes the inner opcode takes on its own. The four prefix slots read as one byte
        //here because they are being read as the second byte of something, not as a prefix of
        //their own.
        private int PlainLength(int second)
        {
            if (second == 0xCB || second == 0xDD || second == 0xED || second == 0xFD)
                return 1;
            return Unprefixed[second].Length;
        }

        //The mnemonic is the first word of the template, which holds for every template in the
        //tables and saves writing it twice.
        private static OpcodeRow Row(String template, int length)
        {
            return new OpcodeRow { Mnemonic = HeadWord(template), Template = template, Length = length };
        }

        private static OpcodeRow Row(String template, int length, InstructionFlags flags)
        {
            return new OpcodeRow { Mnemonic = HeadWord(template), Template = template, Length = length, Flags = flags };
        }

        private static OpcodeRow Undocumented(String template, int length)
        {
            return new OpcodeRow { Mnemonic = HeadWord(template), Template = template, Length = length, Undocumented = true };
        }

        private static OpcodeRow Data(int length)
        {
            return new OpcodeRow { Mnemonic = "", Template = "", Length = length, Data = true };
        }

        private static String HeadWord(String template)
        {
            var space = template.IndexOf(' ');
            return space < 0 ? template : template.Substring(0, space);
        }

        //The unprefixed ISA, one row per opcode. The regular blocks are filled by a loop and the
        //irregular ones are written out, because it is the irregular ones that get misremembered.
        private static OpcodeRow[] BuildUnprefixed()
        {
            var table = new OpcodeRow[0x100];

            table[0x00] = Row("NOP", 1);
            table[0x01] = Row("LD @P, @W", 3);
            table[0x02] = Row("LD (@P), A", 1);
            table[0x03] = Row("INC @P", 1);
            table[0x04] = Row("INC B", 1);
            table[0x05] = Row("DEC B", 1);
            table[0x06] = Row("LD B, @N", 2);
            table[0x07] = Row("RLCA", 1);
            table[0x08] = Row("EX AF, AF'", 1);
            table[0x09] = Row("ADD @IX, @P", 1);
            table[0x0A] = Row("LD A, (@P)", 1);
            table[0x0B] = Row("DEC @P", 1);
            table[0x0C] = Row("INC C", 1);
            table[0x0D] = Row("DEC C", 1);
            table[0x0E] = Row("LD C, @N", 2);
            table[0x0F] = Row("RRCA", 1);

            table[0x10] = Row("DJNZ @@", 2, InstructionFlags.Branch | InstructionFlags.Relative);
            table[0x11] = Row("LD DE, @W", 3);
            table[0x12] = Row("LD (@P), A", 1);
            table[0x13] = Row("INC @P", 1);
            table[0x14] = Row("INC D", 1);
            table[0x15] = Row("DEC D", 1);
            table[0x16] = Row("LD D, @N", 2);
            table[0x17] = Row("RLA", 1);

            table[0x18] = Row("JR @@", 2, InstructionFlags.Branch | InstructionFlags.Relative);
            table[0x19] = Row("ADD @IX, @P", 1);
            table[0x1A] = Row("LD A, (@P)", 1);
            table[0x1B] = Row("DEC @P", 1);
            table[0x1C] = Row("INC E", 1);
            table[0x1D] = Row("DEC E", 1);
            table[0x1E] = Row("LD E, @N", 2);
            table[0x1F] = Row("RRA", 1);

            table[0x20] = Row("JR @C, @@", 2, InstructionFlags.Branch | InstructionFlags.Conditional | InstructionFlags.Relative);
            table[0x21] = Row("LD @IX, @W", 3);
            table[0x22] = Row("LD (@W), @IX", 3);
            table[0x23] = Row("INC @IX", 1);
            table[0x24] = Row("INC @R", 1);
            table[0x25] = Row("DEC @R", 1);
            table[0x26] = Row("LD @R, @N", 2);
            table[0x27] = Row("DAA", 1);

            table[0x28] = Row("JR @C, @@", 2, InstructionFlags.Branch | InstructionFlags.Conditional | InstructionFlags.Relative);
            table[0x29] = Row("ADD @IX, @P", 1);
            table[0x2A] = Row("LD @IX, (@W)", 3);
            table[0x2B] = Row("DEC @IX", 1);
            table[0x2C] = Row("INC @R", 1);
            table[0x2D] = Row("DEC @R", 1);
            table[0x2E] = Row("LD @R, @N", 2);
            table[0x2F] = Row("CPL", 1);

            table[0x30] = Row("JR @C, @@", 2, InstructionFlags.Branch | InstructionFlags.Conditional | InstructionFlags.Relative);
            table[0x31] = Row("LD SP, @W", 3);
            table[0x32] = Row("LD (@W), A", 3);
            table[0x33] = Row("INC SP", 1);
            table[0x34] = Row("INC @H", 1);
            table[0x35] = Row("DEC @H", 1);
            table[0x36] = Row("LD @H, @N", 2);
            table[0x37] = Row("SCF", 1);

            table[0x38] = Row("JR @C, @@", 2, InstructionFlags.Branch | InstructionFlags.Conditional | InstructionFlags.Relative);
            table[0x39] = Row("ADD @IX, @P", 1);
            table[0x3A] = Row("LD A, (@W)", 3);
            table[0x3B] = Row("DEC SP", 1);
            table[0x3C] = Row("INC A", 1);
            table[0x3D] = Row("DEC A", 1);
            table[0x3E] = Row("LD A, @N", 2);
            table[0x3F] = Row("CCF", 1);

            //0x40 to 0x7F is the load block. The destination is bits five to three and so is
            //constant across each eighth; 0x76 is the exception that is not a load at all.
            var loads = new String[]
            {
                "LD @R, @S", "LD C, @S", "LD D, @S", "LD E, @S",
                "LD H, @S", "LD L, @S", "LD @H, @S", "LD A, @S"
            };

            //The ALU block, which unlike the load block names A in some forms and not in others.
            var alu = new String[]
            {
                "ADD A, @S", "ADC A, @S", "SUB @S", "SBC A, @S",
                "AND @S", "XOR @S", "OR @S", "CP @S"
            };

            for (var eighth = 0; eighth < 8; eighth++)
            {
                var block = 0x40 + eighth * 8;

                for (var register = 0; register < 8; register++)
                {
                    var opcode = block + register;

                    if (opcode == 0x76)
                    {
                        table[opcode] = Row("HALT", 1);
                        continue;
                    }

                    table[opcode] = Row(loads[eighth], 1);
                }

                for (var register = 0; register < 8; register++)
                    table[0x80 + eighth * 8 + register] = Row(alu[eighth], 1);
            }

            //The remaining quarter. Everything here has its own operand or its own target, so it
            //is written out rather than looped.
            //The conditional branches are the only rows in this quarter that follow a formula. The
            //three shapes sit at 0xC0, 0xC2 and 0xC4 and repeat every eight, and the condition is
            //the same three bits all the way across: carry state from C0 to DF, sign and parity
            //from E0 to FF.
            for (var condition = 0; condition < 4; condition++)
            {
                var branch = condition * 8;
                var flags = InstructionFlags.Branch | InstructionFlags.Conditional;

                table[0xC0 + branch] = Row("RET @C", 1, flags);
                table[0xC2 + branch] = Row("JP @C, @@", 3, flags);
                table[0xC4 + branch] = Row("CALL @C, @@", 3, flags | InstructionFlags.Call);

                table[0xE0 + branch] = Row("RET @K", 1, flags);
                table[0xE2 + branch] = Row("JP @K, @@", 3, flags);
                table[0xE4 + branch] = Row("CALL @K, @@", 3, flags | InstructionFlags.Call);
            }

            //Everything else here has its own operand or its own target.
            table[0xC1] = Row("POP @Q", 1);
            table[0xC3] = Row("JP @@", 3, InstructionFlags.Branch);
            table[0xC5] = Row("PUSH @Q", 1);
            table[0xC6] = Row("ADD A, @N", 2);
            table[0xC7] = Row("RST @RT", 1, InstructionFlags.Branch | InstructionFlags.Reset);
            table[0xC9] = Row("RET", 1, InstructionFlags.Branch);
            //The prefix opcodes. DecodeAt intercepts all four before the table is consulted for a
            //decoding, but DecodeIndexed still looks the second byte up in here, and what it must
            //find is data rather than a one-byte instruction.
            table[0xCB] = Data(2);
            table[0xCD] = Row("CALL @@", 3, InstructionFlags.Branch | InstructionFlags.Call);
            table[0xCE] = Row("ADC A, @N", 2);
            table[0xCF] = Row("RST @RT", 1, InstructionFlags.Branch | InstructionFlags.Reset);

            table[0xD1] = Row("POP @Q", 1);
            //D3 is not a branch despite sitting between JP PO and CALL PO; it is OUT (n),A, the
            //port pair of IN A,(n) at DB.
            table[0xD3] = Row("OUT (@N), A", 2);
            table[0xD5] = Row("PUSH @Q", 1);
            table[0xD6] = Row("SUB @N", 2);
            table[0xD7] = Row("RST @RT", 1, InstructionFlags.Branch | InstructionFlags.Reset);
            table[0xD9] = Row("EXX", 1);
            table[0xDB] = Row("IN A, (@N)", 2);
            table[0xDD] = Data(2);
            table[0xDE] = Row("SBC A, @N", 2);
            table[0xDF] = Row("RST @RT", 1, InstructionFlags.Branch | InstructionFlags.Reset);

            table[0xE1] = Row("POP @IX", 1);
            table[0xE3] = Row("EX (SP), @IX", 1);
            table[0xE5] = Row("PUSH @IX", 1);
            table[0xE6] = Row("AND @N", 2);
            table[0xE7] = Row("RST @RT", 1, InstructionFlags.Branch | InstructionFlags.Reset);
            //@IX is the index register, which reads HL here and IX or IY behind a prefix. JP (HL)
            //is @H, the indirect slot, not @IX: "JP HL" is not an instruction.
            table[0xE9] = Row("JP @H", 1, InstructionFlags.Branch);
            table[0xEB] = Row("EX DE, HL", 1);
            table[0xED] = Data(2);
            table[0xEE] = Row("XOR @N", 2);
            table[0xEF] = Row("RST @RT", 1, InstructionFlags.Branch | InstructionFlags.Reset);

            table[0xF1] = Row("POP @Q", 1);
            table[0xF3] = Row("DI", 1);
            table[0xF5] = Row("PUSH @Q", 1);
            table[0xF6] = Row("OR @N", 2);
            table[0xF7] = Row("RST @RT", 1, InstructionFlags.Branch | InstructionFlags.Reset);
            table[0xF9] = Row("LD SP, @IX", 1);
            table[0xFB] = Row("EI", 1);
            table[0xFD] = Data(2);
            table[0xFE] = Row("CP @N", 2);
            table[0xFF] = Row("RST @RT", 1, InstructionFlags.Branch | InstructionFlags.Reset);

            return table;
        }

        //CB, and CB behind DD or FD. The first seven eighths are shifts and rotates, the eighth is
        //the one the manuals left empty, and the last three are the bit instructions.
        private static OpcodeRow[] BuildShiftPrefixed()
        {
            var table = new OpcodeRow[0x100];

            for (var second = 0x00; second <= 0x37; second++)
            {
                var template = ShiftNames[second >> 3] + " @S";

                //SLL is the shift nobody wrote down, which is a shift left with the carry kept.
                if (second >= 0x28 && second <= 0x2F)
                    table[second] = Undocumented(template, 2);
                else
                    table[second] = Row(template, 2);
            }

            //0x38 to 0x3F is undefined rather than merely undocumented.
            for (var second = 0x38; second <= 0x3F; second++)
                table[second] = Data(2);

            for (var second = 0x40; second <= 0xFF; second++)
            {
                if (second >= 0xC0)
                    table[second] = Row("SET @B, @S", 2);
                else if (second >= 0x80)
                    table[second] = Row("RES @B, @S", 2);
                else
                    table[second] = Row("BIT @B, @S", 2);
            }

            return table;
        }

        //ED. The eight eighths from 0x40 to 0x7F repeat four times with the register pair stepping
        //through BC, DE, HL and SP, so they are a loop over a fixed column layout; the block
        //transfers are a loop too; everything else is data.
        private static OpcodeRow[] BuildExtendedPrefixed()
        {
            var table = new OpcodeRow[0x100];

            //Fill every slot first. DecodeExtended reads the row it finds here without checking
            //for null, and most of this block is an opcode this machine has no instruction for.
            for (var second = 0; second < 0x100; second++)
                table[second] = Data(2);

            //0x40 to 0x7F is a grid: the low three bits say which of eight shapes the opcode is,
            //and the pair steps through BC, DE, HL and SP as the next two bits change.
            for (var second = 0x40; second <= 0x7F; second++)
            {
                var shape = second & 0x07;
                var pair = RegisterPair[second >> 4 & 3];
                var register = ExtendedRegister[second >> 3 & 7];
                var upperHalf = (second & 0x08) != 0;

                //IN and OUT, told apart by the shape rather than by the half bit: 0x40 is IN
                //and 0x41 is OUT, and the same pair repeats every eight. The two slots that
                //name no register are the ones that mean nothing.
                if (shape == 0 || shape == 1)
                {
                    if (register == null)
                        table[second] = Data(2);
                    else
                        table[second] = shape == 1
                            ? Row("OUT (C), " + register, 2)
                            : Row("IN " + register + ", (C)", 2);
                }
                else if (shape == 2)
                    table[second] = Row((upperHalf ? "ADC HL, " : "SBC HL, ") + pair, 2);
                else if (shape == 3)
                    table[second] = upperHalf ? Row("LD (@W), " + pair, 4) : Row("LD " + pair + ", (@W)", 4);

                //0x44 is the only NEG and 0x4D the only RETI. Nothing else in those shapes is an
                //instruction, and calling the rest of them by either name would be a guess.
                else if (shape == 4)
                    table[second] = second == 0x44 ? Row("NEG", 2) : Data(2);
                else if (shape == 5)
                    table[second] = second == 0x4D ? Row("RETI", 2) : Row("RETN", 2);

                //The interrupt modes, written out above because the mode is not a formula.
                else if (shape == 6)
                {
                    var slot = (second - 0x46) / 8;
                    table[second] = DocumentedIm[slot]
                        ? Row("IM " + ExtendedIm[slot], 2)
                        : Undocumented("IM " + ExtendedIm[slot], 2);
                }
                else
                    table[second] = ExtendedMisc[(second - 0x47) / 8] == null
                        ? Data(2)
                        : Row(ExtendedMisc[(second - 0x47) / 8], 2);
            }

            //The block transfers. Each eighth of this range is one variant of one family, and
            //only the first four positions of each eighth are used.
            var block = new String[]
            {
                "LDI", "CPI", "INI", "OUTI",
                "LDD", "CPD", "IND", "OTD",
                "LDIR", "CPIR", "INIR", "OTIR",
                "LDDR", "CPDR", "INDR", "OTDR"
            };

            for (var eighth = 0; eighth < 4; eighth++)
                for (var position = 0; position < 4; position++)
                    table[0xA0 + eighth * 8 + position] = Row(block[eighth * 4 + position], 2);

            return table;
        }
    }
}