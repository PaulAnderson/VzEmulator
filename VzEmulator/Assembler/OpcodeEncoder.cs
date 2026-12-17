using System;
using System.Collections.Generic;

namespace VzEmulator.Assembler
{
    //The second half of the built-in assembler: turns a mnemonic plus its
    //already-split operands into Z80 machine code. Table-free by design - each
    //form is an explicit switch arm - because correctness of individual opcodes
    //matters more here than compactness.
    //
    //The supported subset is what a hand-typed demo program needs: the LD family,
    //the 8-bit and HL ALU ops, conditional and unconditional jumps/calls, the CB
    //rotate/shift/bit family, the ED block moves, port I/O, and RST. Anything
    //else is refused with a clear message; sjasmplus remains the real engine.
    public static class OpcodeEncoder
    {
        //Resolves a symbol name to its address. The caller decides what a miss
        //means: pass 1 returns 0 for forward references, pass 2 throws.
        //See FallbackAssembler.LookupSymbol.
        public delegate ushort SymbolLookup(string name);

        //Register codes in the 3-bit Z80 encoding, shared by most 8-bit forms.
        //Z80 register-triplet fields: B=0..L=5, (HL)=6, A=7. A is *not* 6.
        private const byte RegB = 0, RegC = 1, RegD = 2, RegE = 3,
                          RegH = 4, RegL = 5, RegHLInd = 6, RegA = 7;

        public static byte[] Encode(string mnemonic, string[] operands, ushort loc,
            SymbolLookup lookup, int lineNumber, string rawLine)
        {
            var code = new List<byte>();
            switch (mnemonic)
            {
                //--- no-operand one-liners ------------------------------------------------
                case "NOP": Require(operands, 0, mnemonic); code.Add(0x00); break;
                case "HALT": Require(operands, 0, mnemonic); code.Add(0x76); break;
                case "EI": Require(operands, 0, mnemonic); code.Add(0xFB); break;
                case "DI": Require(operands, 0, mnemonic); code.Add(0xF3); break;
                case "SCF": Require(operands, 0, mnemonic); code.Add(0x37); break;
                case "CCF": Require(operands, 0, mnemonic); code.Add(0x3F); break;
                case "CPL": Require(operands, 0, mnemonic); code.Add(0x2F); break;
                case "DAA": Require(operands, 0, mnemonic); code.Add(0x27); break;
                case "NEG": Require(operands, 0, mnemonic); code.Add(0xED); code.Add(0x44); break;
                case "RETI": Require(operands, 0, mnemonic); code.Add(0xED); code.Add(0x4D); break;
                case "RETN": Require(operands, 0, mnemonic); code.Add(0xED); code.Add(0x45); break;
                case "EXX": Require(operands, 0, mnemonic); code.Add(0xD9); break;

                //--- EX AF,AF' and EX (SP),HL ---------------------------------------------
                case "EX":
                {
                    Require(operands, 1, mnemonic);
                    if (operands.Length == 2 && operands[0].ToUpperInvariant() == "AF" &&
                        operands[1].Replace("'", "").ToUpperInvariant() == "AF")
                    {
                        code.Add(0x08);
                    }
                    else if (operands.Length == 2 && IsHlIndirect(operands[0]) &&
                             operands[1].ToUpperInvariant() == "HL")
                    {
                        code.Add(0xE3);
                    }
                    else
                    {
                        throw Unsupported(mnemonic, lineNumber, rawLine);
                    }
                    break;
                }

                //--- stack -----------------------------------------------------------------
                case "PUSH":
                {
                    Require(operands, 1, mnemonic);
                    EmitPairOp(code, operands[0], pop: false, lineNumber, rawLine);
                    break;
                }
                case "POP":
                {
                    Require(operands, 1, mnemonic);
                    EmitPairOp(code, operands[0], pop: true, lineNumber, rawLine);
                    break;
                }
                case "RET":
                {
                    if (operands.Length == 0) { code.Add(0xC9); break; }
                    Require(operands, 1, mnemonic);
                    switch (operands[0].ToUpperInvariant())
                    {
                        case "NZ": code.Add(0xC0); break;
                        case "Z": code.Add(0xC8); break;
                        case "NC": code.Add(0xD0); break;
                        case "C": code.Add(0xD8); break;
                        case "PO": code.Add(0xE0); break;
                        case "PE": code.Add(0xE8); break;
                        case "P": code.Add(0xF0); break;
                        case "M": code.Add(0xF8); break;
                        default:
                            throw Fail(lineNumber, rawLine,
                                "Unknown RET condition '" + operands[0] + "'.");
                    }
                    break;
                }

                //--- 16-bit loads -----------------------------------------------------------
                case "LD":
                    EmitLd(code, operands, loc, lookup, lineNumber, rawLine);
                    break;

                //--- inc/dec ----------------------------------------------------------------
                case "INC":
                case "DEC":
                {
                    Require(operands, 1, mnemonic);
                    if (IsHlIndirect(operands[0]))
                    {
                        code.Add(mnemonic == "INC" ? (byte)0x34 : (byte)0x35);
                    }
                    else
                    {
                        code.Add((byte)((mnemonic == "INC" ? 0x04 : 0x05) +
                                        RegCode(operands[0], lineNumber, rawLine) * 8));
                    }
                    break;
                }

                //--- 8-bit and 16-bit ALU ----------------------------------------------------
                case "ADD":
                case "ADC":
                case "SUB":
                case "SBC":
                case "AND":
                case "XOR":
                case "OR":
                case "CP":
                    EmitAlu(code, mnemonic, operands, loc, lookup, lineNumber, rawLine);
                    break;

                //--- relative jumps -----------------------------------------------------------
                case "JR":
                {
                    Require(operands, 1, mnemonic);
                    string cond = null;
                    if (operands.Length == 2)
                    {
                        if (!IsCond(operands[0]))
                            throw Fail(lineNumber, rawLine, "Unknown JR condition '" + operands[0] + "'.");
                        cond = operands[0];
                    }
                    EmitRelative(code, mnemonic, cond, operands[operands.Length - 1],
                        loc, lookup, lineNumber, rawLine);
                    break;
                }
                case "DJNZ":
                {
                    Require(operands, 1, mnemonic);
                    EmitRelative(code, mnemonic, null, operands[0], loc, lookup, lineNumber, rawLine);
                    break;
                }

                //--- absolute jumps and calls --------------------------------------------------
                case "JP":
                {
                    Require(operands, 1, mnemonic);
                    string cond = null;
                    if (operands.Length == 2 && IsCond(operands[0]))
                    {
                        cond = operands[0];
                        EmitAbsolute(code, mnemonic, cond, operands[1], loc, lookup, lineNumber, rawLine);
                    }
                    else if (operands.Length == 1 && (IsHlIndirect(operands[0]) ||
                             string.Equals(operands[0], "HL", StringComparison.OrdinalIgnoreCase)))
                    {
                        //JP (HL) - the unparenthesised spelling is accepted too.
                        code.Add(0xE9);
                    }
                    else
                    {
                        EmitAbsolute(code, mnemonic, null, operands[operands.Length - 1],
                            loc, lookup, lineNumber, rawLine);
                    }
                    break;
                }
                case "CALL":
                {
                    Require(operands, 1, mnemonic);
                    string cond = operands.Length == 2 ? operands[0] : null;
                    if (cond != null && !IsCond(cond))
                        throw Fail(lineNumber, rawLine, "Unknown CALL condition '" + cond + "'.");
                    EmitAbsolute(code, mnemonic, cond, operands[operands.Length - 1],
                        loc, lookup, lineNumber, rawLine);
                    break;
                }

                //--- RST ------------------------------------------------------------------------
                case "RST":
                {
                    Require(operands, 1, mnemonic);
                    int n = Evaluate(operands[0], loc, lookup, lineNumber, rawLine);
                    if (n < 0 || n > 56 || n % 8 != 0)
                        throw Fail(lineNumber, rawLine, "RST takes one of 0, 8, 16, 24, 32, 40, 48, 56.");
                    //All eight RST n forms share the single opcode C7.
                    code.Add(0xC7);
                    break;
                }

                //--- CB rotates/shifts -----------------------------------------------------------
                case "RLC":
                case "RRC":
                case "RL":
                case "RR":
                case "SLA":
                case "SRA":
                case "SLL":
                case "SRL":
                {
                    Require(operands, 1, mnemonic);
                    byte baseOp = (byte)(mnemonic == "RLC" ? 0x00 : mnemonic == "RRC" ? 0x08 :
                                  mnemonic == "RL" ? 0x10 : mnemonic == "RR" ? 0x18 :
                                  mnemonic == "SLA" ? 0x20 : mnemonic == "SRA" ? 0x28 :
                                  mnemonic == "SLL" ? 0x30 : 0x38);
                    EmitCbPair(code, baseOp, operands[0], lineNumber, rawLine);
                    break;
                }
                case "BIT":
                case "RES":
                case "SET":
                {
                    Require(operands, 2, mnemonic);
                    int bit = Evaluate(operands[0], loc, lookup, lineNumber, rawLine);
                    if (bit < 0 || bit > 7)
                        throw Fail(lineNumber, rawLine, mnemonic + " takes a bit number 0-7.");
                    byte baseOp = (byte)(mnemonic == "BIT" ? 0x40 : mnemonic == "RES" ? 0x80 : 0xC0);
                    EmitCbPair(code, (byte)(baseOp + bit * 8), operands[1], lineNumber, rawLine);
                    break;
                }

                //--- ED block moves ----------------------------------------------------------------
                case "LDI": case "LDD": case "LDIR": case "LDDR":
                case "CPI": case "CPD": case "CPIR": case "CPDR":
                {
                    Require(operands, 0, mnemonic);
                    byte op = (byte)(mnemonic == "LDI" ? 0xA0 : mnemonic == "LDD" ? 0xA8 :
                              mnemonic == "LDIR" ? 0xB0 : mnemonic == "LDDR" ? 0xB8 :
                              mnemonic == "CPI" ? 0xA1 : mnemonic == "CPD" ? 0xA9 :
                              mnemonic == "CPIR" ? 0xB1 : 0xB9);
                    code.Add(0xED); code.Add(op);
                    break;
                }

                //--- port I/O ------------------------------------------------------------------------
                case "IN":
                {
                    //Only "IN A,(port)" is in the subset.
                    Require(operands, 2, mnemonic);
                    if (operands.Length != 2 || operands[0].ToUpperInvariant() != "A" ||
                        !IsPortExpression(operands[1]))
                        throw Unsupported(mnemonic, lineNumber, rawLine);
                    code.Add(0xDB);
                    code.Add((byte)(EvaluatePort(operands[1]) & 0xFF));
                    break;
                }
                case "OUT":
                {
                    //Only "OUT (port),A" is in the subset.
                    Require(operands, 2, mnemonic);
                    if (operands.Length != 2 || operands[1].ToUpperInvariant() != "A" ||
                        !IsPortExpression(operands[0]))
                        throw Unsupported(mnemonic, lineNumber, rawLine);
                    code.Add(0xD3);
                    code.Add((byte)(EvaluatePort(operands[0]) & 0xFF));
                    break;
                }

                default:
                    throw Unsupported(mnemonic, lineNumber, rawLine);
            }
            return code.ToArray();
        }

        //--- LD ---------------------------------------------------------------------------

        private static void EmitLd(List<byte> code, string[] operands, ushort loc,
            SymbolLookup lookup, int lineNumber, string rawLine)
        {
            Require(operands, 2, "LD");

            //LD SP,HL / LD SP,nn
            if (operands[0].ToUpperInvariant() == "SP")
            {
                if (operands[1].ToUpperInvariant() == "HL") { code.Add(0xF9); return; }
                ushort nn = Evaluate(operands[1], loc, lookup, lineNumber, rawLine);
                code.Add(0x31);
                code.Add((byte)(nn & 0xFF));
                code.Add((byte)(nn >> 8));
                return;
            }

            //LD rr,nn - the pair is the destination, so it comes first.
            if (IsRegPair(operands[0]))
            {
                ushort nn = Evaluate(operands[1], loc, lookup, lineNumber, rawLine);
                code.Add(PairLoadOp(operands[0], lineNumber, rawLine));
                code.Add((byte)(nn & 0xFF));
                code.Add((byte)(nn >> 8));
                return;
            }

            if (operands.Length == 2)
            {
                //LD (BC),A / LD A,(BC) and the DE forms.
                bool firstIsPair = IsIndirectPair(operands[0]);
                bool secondIsPair = IsIndirectPair(operands[1]);
                if (firstIsPair || secondIsPair)
                {
                    var other = firstIsPair ? operands[1] : operands[0];
                    if (other.ToUpperInvariant() != "A")
                        throw Fail(lineNumber, rawLine,
                            "Only LD A,(BC) / LD (BC),A and the DE forms are supported.");
                    var pair = firstIsPair ? operands[0] : operands[1];
                    bool store = firstIsPair;
                    if (string.Equals(pair, "(BC)", StringComparison.OrdinalIgnoreCase))
                        code.Add(store ? (byte)0x02 : (byte)0x0A);
                    else
                        code.Add(store ? (byte)0x12 : (byte)0x1A);
                    return;
                }

                //LD (HL),r / LD r,(HL) - direction from operand order.
                bool firstIsHl = IsHlIndirect(operands[0]);
                bool secondIsHl = IsHlIndirect(operands[1]);
                if (firstIsHl && secondIsHl)
                    throw Fail(lineNumber, rawLine, "LD needs one register and one value.");
                //Both need a register beside (HL); LD (HL),n must fall through
                //to the immediate branch below.
                if (firstIsHl && IsRegister(operands[1]))
                {
                    code.Add((byte)(0x70 + RegCode(operands[1], lineNumber, rawLine)));
                    return;
                }
                if (secondIsHl && IsRegister(operands[0]))
                {
                    //LD r,(HL) is 01 TTT 110 - 0x46 plus the destination code*8.
                    code.Add((byte)(0x46 + RegCode(operands[0], lineNumber, rawLine) * 8));
                    return;
                }
            }

            //LD r,r'
            if (IsRegister(operands[0]) && IsRegister(operands[1]))
            {
                code.Add((byte)(0x40 + RegCode(operands[0], lineNumber, rawLine) * 8 +
                                  RegCode(operands[1], lineNumber, rawLine)));
                return;
            }

            //LD r,n. Slot 6 belongs to LD (HL),n at 0x36; RegCode already maps
            //A to 7, which lands A on 0x3E.
            if (IsRegister(operands[0]))
            {
                ushort n = Evaluate(operands[1], loc, lookup, lineNumber, rawLine);
                code.Add((byte)(0x06 + RegCode(operands[0], lineNumber, rawLine) * 8));
                code.Add((byte)(n & 0xFF));
                return;
            }

            //LD (HL),n
            if (IsHlIndirect(operands[0]))
            {
                ushort n = Evaluate(operands[1], loc, lookup, lineNumber, rawLine);
                code.Add(0x36);
                code.Add((byte)(n & 0xFF));
                return;
            }

            throw Unsupported("LD", lineNumber, rawLine);
        }

        //--- ALU ---------------------------------------------------------------------------

        private static void EmitAlu(List<byte> code, string mnemonic, string[] operands,
            ushort loc, SymbolLookup lookup, int lineNumber, string rawLine)
        {
            Require(operands, 1, mnemonic);

            byte regBase = (byte)(mnemonic == "ADD" ? 0x80 : mnemonic == "ADC" ? 0x88 :
                           mnemonic == "SUB" ? 0x90 : mnemonic == "SBC" ? 0x98 :
                           mnemonic == "AND" ? 0xA0 : mnemonic == "XOR" ? 0xA8 :
                           mnemonic == "OR" ? 0xB0 : 0xB8);
            byte immBase = (byte)(mnemonic == "ADD" ? 0xC6 : mnemonic == "ADC" ? 0xCE :
                           mnemonic == "SUB" ? 0xD6 : mnemonic == "SBC" ? 0xDE :
                           mnemonic == "AND" ? 0xE6 : mnemonic == "XOR" ? 0xEE :
                           mnemonic == "OR" ? 0xF6 : 0xFE);

            //ADD HL,rr / ADC HL,rr
            if (operands.Length == 2 && IsRegPair(operands[1]))
            {
                if (!string.Equals(operands[0], "HL", StringComparison.OrdinalIgnoreCase))
                    throw Unsupported(mnemonic, lineNumber, rawLine);
                if (mnemonic == "ADD")
                {
                    //ADD HL,BC=09, DE=19, HL=29, SP=39.
                    byte pairOp = string.Equals(operands[1], "BC", StringComparison.OrdinalIgnoreCase) ? (byte)0x09 :
                                  string.Equals(operands[1], "DE", StringComparison.OrdinalIgnoreCase) ? (byte)0x19 :
                                  string.Equals(operands[1], "HL", StringComparison.OrdinalIgnoreCase) ? (byte)0x29 :
                                  (byte)0x39;
                    code.Add(pairOp);
                    return;
                }
                //ADC HL,rr: ED 4A/5A/6A/7A.
                byte adcOp = string.Equals(operands[1], "BC", StringComparison.OrdinalIgnoreCase) ? (byte)0x4A :
                             string.Equals(operands[1], "DE", StringComparison.OrdinalIgnoreCase) ? (byte)0x5A :
                             string.Equals(operands[1], "HL", StringComparison.OrdinalIgnoreCase) ? (byte)0x6A :
                             (byte)0x7A;
                code.Add(0xED);
                code.Add(adcOp);
                return;
            }

            if (operands.Length == 2 && IsRegister(operands[1]))
            {
                code.Add((byte)(regBase + RegCode(operands[1], lineNumber, rawLine)));
                return;
            }
            if (operands.Length == 2 && IsHlIndirect(operands[1]))
            {
                code.Add((byte)(regBase + RegHLInd));
                return;
            }
            if (operands.Length == 2)
            {
                ushort n = Evaluate(operands[1], loc, lookup, lineNumber, rawLine);
                code.Add(immBase);
                code.Add((byte)(n & 0xFF));
                return;
            }
            if (operands.Length == 1 && IsRegister(operands[0]))
            {
                code.Add((byte)(regBase + RegCode(operands[0], lineNumber, rawLine)));
                return;
            }
            throw Unsupported(mnemonic, lineNumber, rawLine);
        }

        //--- JR / DJNZ ----------------------------------------------------------------------

        private static void EmitRelative(List<byte> code, string mnemonic, string cond,
            string target, ushort loc, SymbolLookup lookup, int lineNumber, string rawLine)
        {
            ushort nn = Evaluate(target, loc, lookup, lineNumber, rawLine);
            int rel = nn - (loc + 2);
            if (rel < -128 || rel > 127)
                throw Fail(lineNumber, rawLine, "Jump distance " + rel + " is out of range for " + mnemonic + ".");
            if (mnemonic == "JR" && cond == null) code.Add(0x18);
            else if (mnemonic == "JR") code.Add(JrCondCode(cond, lineNumber, rawLine));
            else code.Add(0x10);
            code.Add(unchecked((byte)rel));
        }

        //--- JP / CALL ------------------------------------------------------------------------

        private static void EmitAbsolute(List<byte> code, string mnemonic, string cond,
            string target, ushort loc, SymbolLookup lookup, int lineNumber, string rawLine)
        {
            ushort nn = Evaluate(target, loc, lookup, lineNumber, rawLine);
            if (cond == null)
            {
                code.Add(mnemonic == "JP" ? (byte)0xC3 : (byte)0xCD);
            }
            else
            {
                code.Add(JpCallCondCode(cond, mnemonic, lineNumber, rawLine));
            }
            code.Add((byte)(nn & 0xFF));
            code.Add((byte)(nn >> 8));
        }

        //--- helpers ---------------------------------------------------------------------------

        private static void EmitCbPair(List<byte> code, byte baseOp, string operand,
            int lineNumber, string rawLine)
        {
            code.Add(0xCB);
            code.Add((byte)(baseOp + RegCode(operand, lineNumber, rawLine)));
        }

        private static void EmitPairOp(List<byte> code, string operand, bool pop,
            int lineNumber, string rawLine)
        {
            //PUSH: BC=C5, DE=D5, HL=E5. POP: BC=C1, DE=D1, HL=E1.
            //There is no PUSH/POP AF in the Z80 instruction set.
            byte op = string.Equals(operand, "BC", StringComparison.OrdinalIgnoreCase) ? (pop ? (byte)0xC1 : (byte)0xC5) :
                      string.Equals(operand, "DE", StringComparison.OrdinalIgnoreCase) ? (pop ? (byte)0xD1 : (byte)0xD5) :
                      string.Equals(operand, "HL", StringComparison.OrdinalIgnoreCase) ? (pop ? (byte)0xE1 : (byte)0xE5) :
                      (byte)0;
            if (op == 0)
                throw Fail(lineNumber, rawLine, "'" + operand + "' is not a register pair (BC, DE, HL).");
            code.Add(op);
        }

        private static byte PairLoadOp(string operand, int lineNumber, string rawLine)
        {
            //LD BC,nn=01, DE,nn=11, HL,nn=21. SP is handled by the caller.
            switch (operand.ToUpperInvariant())
            {
                case "BC": return 0x01;
                case "DE": return 0x11;
                case "HL": return 0x21;
                default:
                    throw Fail(lineNumber, rawLine,
                        "'" + operand + "' is not a loadable register pair (BC, DE, HL).");
            }
        }

        private static bool IsRegister(string operand)
        {
            switch (operand.ToUpperInvariant())
            {
                case "A": case "B": case "C": case "D": case "E": case "H": case "L":
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsRegPair(string operand)
        {
            switch (operand.ToUpperInvariant())
            {
                case "BC": case "DE": case "HL": case "SP":
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsHlIndirect(string operand)
        {
            return string.Equals(operand, "(HL)", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsIndirectPair(string operand)
        {
            return string.Equals(operand, "(BC)", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(operand, "(DE)", StringComparison.OrdinalIgnoreCase);
        }

        //IN/OUT port operands may be "(0x68)" or "(0x6800)"; a bare number is
        //accepted too. Only numeric literals are in the subset.
        private static bool IsPortExpression(string operand)
        {
            var text = operand.Trim();
            if (text.Length >= 2 && text[0] == '(' && text[text.Length - 1] == ')')
                text = text.Substring(1, text.Length - 2);
            if (text.Length == 0) return false;
            if (text.Length > 2 && text[0] == '0' && (text[1] == 'x' || text[1] == 'X'))
            {
                for (int i = 2; i < text.Length; i++)
                {
                    if (!IsHexDigit(text[i])) return false;
                }
                return true;
            }
            for (int i = 0; i < text.Length; i++)
            {
                if (!char.IsDigit(text[i])) return false;
            }
            return true;
        }

        private static bool IsHexDigit(char c)
        {
            return char.IsDigit(c) || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
        }

        private static ushort EvaluatePort(string operand)
        {
            var text = operand.Trim();
            if (text.Length >= 2 && text[0] == '(' && text[text.Length - 1] == ')')
                text = text.Substring(1, text.Length - 2);
            if (text.Length > 2 && text[0] == '0' && (text[1] == 'x' || text[1] == 'X'))
                return (ushort)int.Parse(text.Substring(2), System.Globalization.NumberStyles.HexNumber);
            return ushort.Parse(text);
        }

        private static ushort Evaluate(string operand, ushort loc, SymbolLookup lookup,
            int lineNumber, string rawLine)
        {
            try
            {
                return FallbackAssembler.EvaluateExpression(operand, loc, new Func<string, ushort>(lookup));
            }
            catch (FallbackAssembler.AssemblyAbort abort)
            {
                //Re-wrap with the line context the evaluator cannot see.
                throw Fail(lineNumber, rawLine, abort.Error.Message);
            }
        }

        private static byte RegCode(string operand, int lineNumber, string rawLine)
        {
            switch (operand.ToUpperInvariant())
            {
                case "B": return RegB;
                case "C": return RegC;
                case "D": return RegD;
                case "E": return RegE;
                case "H": return RegH;
                case "L": return RegL;
                case "A": return RegA;
                case "(HL)": return RegHLInd;
                default:
                    throw Fail(lineNumber, rawLine,
                        "'" + operand + "' is not a register. (Supported: A B C D E H L (HL).)");
            }
        }

        private static bool IsCond(string text)
        {
            switch (text.ToUpperInvariant())
            {
                case "NZ": case "Z": case "NC": case "C": case "PO": case "PE": case "P": case "M":
                    return true;
                default:
                    return false;
            }
        }

        private static byte JrCondCode(string cond, int lineNumber, string rawLine)
        {
            switch (cond.ToUpperInvariant())
            {
                case "NZ": return 0x20;
                case "Z": return 0x28;
                case "NC": return 0x30;
                case "C": return 0x38;
                default:
                    throw Fail(lineNumber, rawLine, "Unknown JR condition '" + cond + "'.");
            }
        }

        private static byte JpCallCondCode(string cond, string mnemonic, int lineNumber, string rawLine)
        {
            if (mnemonic == "JP")
            {
                switch (cond.ToUpperInvariant())
                {
                    case "NZ": return 0xC2;
                    case "Z": return 0xCA;
                    case "NC": return 0xD2;
                    case "C": return 0xDA;
                    case "PO": return 0xE2;
                    case "PE": return 0xEA;
                    case "P": return 0xF2;
                    case "M": return 0xF3;
                }
            }
            else
            {
                switch (cond.ToUpperInvariant())
                {
                    case "NZ": return 0xC4;
                    case "Z": return 0xCC;
                    case "NC": return 0xD4;
                    case "C": return 0xDC;
                    case "PO": return 0xE4;
                    case "PE": return 0xEC;
                    case "P": return 0xF4;
                    case "M": return 0xF8;
                }
            }
            throw Fail(lineNumber, rawLine, "Unknown " + mnemonic + " condition '" + cond + "'.");
        }

        private static void Require(string[] operands, int count, string mnemonic)
        {
            if (operands.Length < count)
                throw Fail(0, "", mnemonic + " needs " + count + " operand" + (count == 1 ? "" : "s") + ".");
        }

        //AssemblerError is a diagnostic record, not an exception, so every error
        //raised here travels as an AssemblyAbort carrying it; FallbackAssembler's
        //pass loop catches those and turns them into result diagnostics.
        private static FallbackAssembler.AssemblyAbort Fail(int lineNumber, string rawLine, string message)
        {
            return new FallbackAssembler.AssemblyAbort(new AssemblerError(
                AssemblerError.SeverityKind.Error, lineNumber, message, rawLine));
        }

        private static FallbackAssembler.AssemblyAbort Unsupported(string mnemonic, int lineNumber, string rawLine)
        {
            return Fail(lineNumber, rawLine, "Not supported by built-in assembler: " + mnemonic +
                ". Use the sjasmplus engine for the full instruction set.");
        }
    }
}