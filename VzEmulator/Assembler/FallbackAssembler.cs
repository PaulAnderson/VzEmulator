using System;
using System.Collections.Generic;

namespace VzEmulator.Assembler
{
    //A minimal built-in Z80 assembler used when sjasmplus.exe cannot be found.
    //It covers the instruction subset a hand-typed demo program needs; anything
    //outside it gets a clear "not supported" error rather than wrong bytes.
    //
    //Two passes: the first walks the source to collect label addresses (forward
    //references evaluate to 0 during this pass), the second re-walks with the
    //completed symbol table and emits the code. Instruction lengths never depend
    //on operand values, so the two passes agree on every address.
    public class FallbackAssembler : IAssembler
    {
        public const string EngineName = "built-in";

        public string Name
        {
            get { return EngineName; }
        }

        public bool IsAvailable
        {
            get { return true; }
        }

        //Aborts the current pass with a clean diagnostic instead of an exception trace.
        //Internal (not private) so OpcodeEncoder can catch evaluator errors and
        //re-wrap them with its own line context.
        internal class AssemblyAbort : Exception
        {
            public readonly AssemblerError Error;
            public AssemblyAbort(AssemblerError error) : base(error.Format()) { Error = error; }
        }

        private class Statement
        {
            public int LineNumber;
            public string Raw;
            public string Label;        //may be null
            public bool IsDirective;
            public string Keyword;      //directive name (ORG...) or mnemonic (LD...)
            public string[] Operands;   //split at top-level commas; never null
        }

        private static readonly HashSet<string> Directives = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ORG", "EQU", "DEFB", "DEFW", "DEFM", "DEFS"
        };

        //Per-assembly emit state, kept out of the statement walk.
        private readonly List<byte> _emitBuffer = new List<byte>();
        private ushort _emitOrigin;

        public AssemblerResult Assemble(string source, ushort origin)
        {
            var result = new AssemblerResult
            {
                EngineName = EngineName,
                Origin = origin,
                EntryAddress = origin
            };

            var statements = Parse(source, result);
            if (statements == null) return result;
            if (statements.Count == 0)
            {
                //Matches sjasmplus, which also refuses to assemble an empty file.
                result.Errors.Add(new AssemblerError(AssemblerError.SeverityKind.Error, 0,
                    "Nothing to assemble."));
                return result;
            }

            try
            {
                //Pass 1: addresses only, forward references allowed. The table it
                //finishes is complete, so pass 2 encodes against the same one -
                //otherwise a label used before its definition would not be in the
                //table yet when pass 2 encodes the using line.
                var symbols = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase);
                RunPass(statements, origin, symbols, emit: false, result);
                RunPass(statements, origin, symbols, emit: true, result);

                result.Success = result.Errors.Count == 0;
            }
            catch (AssemblyAbort abort)
            {
                result.Errors.Add(abort.Error);
            }

            if (result.Success)
            {
                result.Code = _emitBuffer.ToArray();
                result.EntryAddress = _emitOrigin;
            }
            else
            {
                result.Code = new byte[0];
            }
            return result;
        }

        //Splits the source into statements: one per non-empty, non-comment line,
        //optionally with a leading "label:" and an optional operand list.
        private static List<Statement> Parse(string source, AssemblerResult result)
        {
            var statements = new List<Statement>();
            var lines = (source ?? "").Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                var raw = lines[i];
                var text = StripComment(raw);
                if (text.Trim().Length == 0) continue;

                var statement = new Statement { LineNumber = i + 1, Raw = raw };
                var trimmed = text.Trim();

                //Leading "label:" (and "label: instruction" on the same line).
                int colon = trimmed.IndexOf(':');
                if (colon > 0 && IsIdentifierStart(trimmed[0]) && AllIdentifierChars(trimmed, 0, colon - 1))
                {
                    statement.Label = trimmed.Substring(0, colon);
                    trimmed = trimmed.Substring(colon + 1).Trim();
                    if (trimmed.Length == 0)
                    {
                        statements.Add(statement);
                        continue;
                    }
                }

                var space = IndexOfWordBreak(trimmed);
                statement.Keyword = (space < 0 ? trimmed : trimmed.Substring(0, space)).ToUpperInvariant();
                statement.IsDirective = Directives.Contains(statement.Keyword);
                statement.Operands = space < 0
                    ? new string[0]
                    : SplitOperands(trimmed.Substring(space + 1).Trim());

                //"COUNT EQU 3" puts the directive after the name, so keyword is
                //"COUNT" and the operands start with the "3". Rebuild it into the
                //standard directive shape: keyword EQU, operands [name, value].
                if (!statement.IsDirective)
                {
                    var first = statement.Keyword;
                    var rest = space < 0 ? "" : trimmed.Substring(space + 1).Trim();
                    int secondBreak = IndexOfWordBreak(rest);
                    if (rest.Length > 0 && secondBreak > 0)
                    {
                        string second = rest.Substring(0, secondBreak);
                        if (string.Equals(second, "EQU", StringComparison.OrdinalIgnoreCase) &&
                            IsBareIdentifier(first))
                        {
                            string value = rest.Substring(secondBreak + 1).Trim();
                            statement.Keyword = "EQU";
                            statement.IsDirective = true;
                            statement.Operands = value.Length == 0
                                ? new[] { first }
                                : new[] { first, value };
                        }
                    }
                }
                statements.Add(statement);
            }
            return statements;
        }

        private static bool IsIdentifierStart(char c)
        {
            return char.IsLetter(c) || c == '_';
        }

        private static bool AllIdentifierChars(string text, int from, int to)
        {
            for (int i = from; i <= to; i++)
            {
                if (!char.IsLetterOrDigit(text[i]) && text[i] != '_') return false;
            }
            return true;
        }

        private static int IndexOfWordBreak(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (char.IsWhiteSpace(text[i])) return i;
            }
            return -1;
        }

        //Removes a trailing ';' comment that is not inside a quoted string.
        private static string StripComment(string line)
        {
            bool inDouble = false, inSingle = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"') inDouble = !inDouble;
                else if (c == '\'') inSingle = !inSingle;
                else if (c == ';' && !inDouble && !inSingle) return line.Substring(0, i);
            }
            return line;
        }

        //Splits "A, (HL), 5" into ["A", "(HL)", "5"] at top-level commas,
        //ignoring commas inside parentheses and quotes.
        private static string[] SplitOperands(string text)
        {
            var parts = new List<string>();
            int depth = 0;
            bool inDouble = false, inSingle = false;
            int start = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '"') inDouble = !inDouble;
                else if (c == '\'') inSingle = !inSingle;
                else if (!inDouble && !inSingle)
                {
                    if (c == '(') depth++;
                    else if (c == ')') depth--;
                    else if (c == ',' && depth == 0)
                    {
                        parts.Add(text.Substring(start, i - start).Trim());
                        start = i + 1;
                    }
                }
            }
            parts.Add(text.Substring(start).Trim());
            return parts.ToArray();
        }

        //Walks every statement once. When emit is false the walk only tracks
        //addresses and symbols (forward references evaluate to 0); when emit is
        //true the encoded bytes are appended to the emit buffer.
        private void RunPass(List<Statement> statements, ushort origin,
            Dictionary<string, ushort> symbols, bool emit, AssemblerResult result)
        {
            ushort loc = origin;
            bool orgSeen = false;

            if (emit)
            {
                _emitBuffer.Clear();
                _emitOrigin = origin;
            }

            //Errors surface as AssemblyAbort, which propagates straight up to
            //Assemble()'s catch - no per-statement try here.
            foreach (var statement in statements)
            {
                //Registration happens in pass 1 only - pass 2 encodes against
                //the completed table and re-adding would look like a duplicate.
                if (statement.Label != null && !emit)
                {
                    if (symbols.ContainsKey(statement.Label))
                        throw Abort(statement, "Label '" + statement.Label + "' is defined twice.");
                    symbols[statement.Label] = loc;
                }

                if (statement.IsDirective)
                {
                    loc = RunDirective(statement, symbols, loc, origin, emit, ref orgSeen);
                    continue;
                }

                byte[] code;
                if (emit)
                {
                    code = OpcodeEncoder.Encode(statement.Keyword, statement.Operands, loc,
                        name => LookupSymbol(symbols, name), statement.LineNumber, statement.Raw);
                    foreach (var b in code) _emitBuffer.Add(b);
                }
                else
                {
                    //Pass 1 lets forward references read as 0; the real check
                    //happens in pass 2 when the symbol table is complete.
                    //Backward references are already in the table, and reading them
                    //as 0 would make a backward jump look wildly out of range.
                    code = OpcodeEncoder.Encode(statement.Keyword, statement.Operands, loc,
                        name => Pass1Lookup(symbols, name), statement.LineNumber, statement.Raw);
                }
                loc += (ushort)code.Length;
            }
        }

        //Handles ORG/EQU/DEFB/DEFW/DEFM/DEFS and returns the updated location.
        private ushort RunDirective(Statement statement, Dictionary<string, ushort> symbols,
            ushort loc, ushort origin, bool emit, ref bool orgSeen)
        {
            switch (statement.Keyword)
            {
                case "ORG":
                {
                    if (statement.Operands.Length != 1)
                        throw Abort(statement, "ORG takes exactly one address expression.");
                    ushort value = Evaluate(statement.Operands[0], loc, symbols);
                    if (orgSeen)
                        throw Abort(statement, "Multiple ORG directives are not supported by the built-in assembler.");
                    orgSeen = true;
                    if (value != origin)
                        throw Abort(statement, "ORG (0x" + value.ToString("X4") +
                            ") does not match the requested origin (0x" + origin.ToString("X4") + ").");
                    return value;
                }
                case "EQU":
                {
                    if (statement.Operands.Length != 2)
                        throw Abort(statement, "EQU takes a name and a value expression.");
                    var name = statement.Operands[0];
                    if (!IsBareIdentifier(name))
                        throw Abort(statement, "EQU target '" + name + "' is not a valid name.");
                    //Same pass-1-only rule as labels: pass 2 re-executes the EQU
                    //against the table pass 1 already completed.
                    if (!emit && symbols.ContainsKey(name))
                        throw Abort(statement, "Symbol '" + name + "' is defined twice.");
                    symbols[name] = Evaluate(statement.Operands[1], loc, symbols);
                    return loc;
                }
                case "DEFS":
                {
                    if (statement.Operands.Length != 1)
                        throw Abort(statement, "DEFS takes one count expression.");
                    int count = Evaluate(statement.Operands[0], loc, symbols);
                    if (emit)
                    {
                        for (int i = 0; i < count; i++) _emitBuffer.Add(0);
                    }
                    return (ushort)(loc + count);
                }
                case "DEFB":
                case "DEFW":
                case "DEFM":
                {
                    bool isWord = statement.Keyword == "DEFW";
                    if (statement.Operands.Length == 0)
                        throw Abort(statement, statement.Keyword + " takes at least one value.");
                    foreach (var operand in statement.Operands)
                    {
                        if (operand.Length >= 2 && (operand[0] == '"' || operand[0] == '\'') &&
                            operand[operand.Length - 1] == operand[0])
                        {
                            var text = operand.Substring(1, operand.Length - 2);
                            foreach (var ch in text)
                            {
                                if (emit) _emitBuffer.Add((byte)ch);
                                loc++;
                            }
                            if (isWord && text.Length % 2 != 0)
                            {
                                if (emit) _emitBuffer.Add(0);
                                loc++;
                            }
                            continue;
                        }
                        ushort value = Evaluate(operand, loc, symbols);
                        if (emit)
                        {
                            _emitBuffer.Add((byte)(value & 0xFF));
                            if (isWord) _emitBuffer.Add((byte)(value >> 8));
                        }
                        loc += isWord ? (ushort)2 : (ushort)1;
                    }
                    return loc;
                }
                default:
                    throw Abort(statement, "Unknown directive: " + statement.Keyword);
            }
        }

        private static bool IsBareIdentifier(string text)
        {
            if (text.Length == 0 || !IsIdentifierStart(text[0])) return false;
            return AllIdentifierChars(text, 0, text.Length - 1);
        }

        private static AssemblyAbort Abort(Statement statement, string message)
        {
            return new AssemblyAbort(new AssemblerError(AssemblerError.SeverityKind.Error,
                statement.LineNumber, message, statement.Raw));
        }

        //Pass-1 lookup: known symbols resolve, unknown ones (forward references)
        //read as 0 and are checked for real in pass 2.
        private static ushort Pass1Lookup(Dictionary<string, ushort> symbols, string name)
        {
            ushort value;
            return symbols.TryGetValue(name, out value) ? value : (ushort)0;
        }

        //Looks a symbol up for the encoder. The dictionary here is the completed
        //pass-2 table, so a miss really is an undefined label.
        private static ushort LookupSymbol(Dictionary<string, ushort> symbols, string name)
        {
            ushort value;
            if (symbols.TryGetValue(name, out value)) return value;
            throw new AssemblyAbort(new AssemblerError(AssemblerError.SeverityKind.Error, 0,
                "Undefined label '" + name + "'."));
        }

        //Evaluates one expression: numbers (0x hex, trailing-h hex, decimal),
        //symbols, '$' (current address), and the operators
        //+ - * / << >> & | % with parentheses and unary minus.
        private static ushort Evaluate(string text, ushort loc, Dictionary<string, ushort> symbols)
        {
            return EvaluateExpression(text, loc, name => LookupSymbol(symbols, name));
        }

        //Shared with OpcodeEncoder: evaluates one expression with an external
        //symbol lookup, which decides for itself whether a miss is an error
        //(pass 2) or zero (pass 1's forward references).
        internal static ushort EvaluateExpression(string text, ushort loc, Func<string, ushort> lookup)
        {
            var tokens = Tokenize(text);
            int pos = 0;
            var value = ParseExpression(tokens, ref pos, loc, lookup);
            if (pos < tokens.Count)
                throw new AssemblyAbort(new AssemblerError(AssemblerError.SeverityKind.Error, 0,
                    "Unexpected token '" + tokens[pos].Text + "' in expression '" + text + "'."));
            return value;
        }

        private class Token
        {
            public string Text;
            public bool IsNumber;
            public bool IsOperator;
            public int Number;
        }

        private static List<Token> Tokenize(string text)
        {
            var tokens = new List<Token>();
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }

                if (c == '(' || c == ')')
                {
                    tokens.Add(new Token { Text = c.ToString(), IsOperator = true });
                    i++;
                    continue;
                }

                if (c == '$')
                {
                    tokens.Add(new Token { Text = "$", IsOperator = true });
                    i++;
                    continue;
                }

                if (IsIdentifierStart(c))
                {
                    int start = i;
                    i++;
                    while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_')) i++;
                    tokens.Add(new Token { Text = text.Substring(start, i - start) });
                    continue;
                }

                if (char.IsDigit(c))
                {
                    int start = i;
                    if (c == '0' && i + 1 < text.Length && (text[i + 1] == 'x' || text[i + 1] == 'X'))
                    {
                        i += 2;
                        while (i < text.Length && IsHexDigit(text[i])) i++;
                        var hex = text.Substring(start + 2, i - start - 2);
                        tokens.Add(new Token { Text = text.Substring(start, i - start), IsNumber = true,
                            Number = ParseHex(hex) });
                    }
                    else
                    {
                        while (i < text.Length && char.IsDigit(text[i])) i++;
                        if (i < text.Length && (text[i] == 'h' || text[i] == 'H'))
                        {
                            var hex = text.Substring(start, i - start);
                            i++;
                            tokens.Add(new Token { Text = text.Substring(start, i - start), IsNumber = true,
                                Number = ParseHex(hex) });
                        }
                        else
                        {
                            tokens.Add(new Token { Text = text.Substring(start, i - start), IsNumber = true,
                                Number = int.Parse(text.Substring(start, i - start)) });
                        }
                    }
                    continue;
                }

                if (i + 1 < text.Length)
                {
                    var two = text.Substring(i, 2);
                    if (two == "<<" || two == ">>")
                    {
                        tokens.Add(new Token { Text = two, IsOperator = true });
                        i += 2;
                        continue;
                    }
                }
                if ("+-*/&|%<>".IndexOf(c) >= 0)
                {
                    tokens.Add(new Token { Text = c.ToString(), IsOperator = true });
                    i++;
                    continue;
                }
                throw new AssemblyAbort(new AssemblerError(AssemblerError.SeverityKind.Error, 0,
                    "Unexpected character '" + c + "' in expression '" + text + "'."));
            }
            return tokens;
        }

        private static bool IsHexDigit(char c)
        {
            return char.IsDigit(c) || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
        }

        private static int ParseHex(string digits)
        {
            return int.Parse(digits, System.Globalization.NumberStyles.HexNumber);
        }

        //expression := term { (+|-|&||) term }
        private static ushort ParseExpression(List<Token> tokens, ref int pos, ushort loc,
            Func<string, ushort> lookup)
        {
            var value = ParseTerm(tokens, ref pos, loc, lookup);
            while (pos < tokens.Count)
            {
                var op = tokens[pos].Text;
                if (op == "+" || op == "-" || op == "|" || op == "&")
                {
                    pos++;
                    var term = ParseTerm(tokens, ref pos, loc, lookup);
                    if (op == "+") value = (ushort)(value + term);
                    else if (op == "-") value = (ushort)(value - term);
                    else if (op == "|") value |= term;
                    else value &= term;
                }
                else break;
            }
            return value;
        }

        //term := factor { (*|/|<<|>>|%) factor }
        private static ushort ParseTerm(List<Token> tokens, ref int pos, ushort loc,
            Func<string, ushort> lookup)
        {
            var value = ParseFactor(tokens, ref pos, loc, lookup);
            while (pos < tokens.Count)
            {
                var op = tokens[pos].Text;
                if (op == "*") { pos++; value = (ushort)(value * ParseFactor(tokens, ref pos, loc, lookup)); }
                else if (op == "/")
                {
                    pos++;
                    var divisor = ParseFactor(tokens, ref pos, loc, lookup);
                    if (divisor == 0)
                        throw new AssemblyAbort(new AssemblerError(AssemblerError.SeverityKind.Error, 0,
                            "Division by zero in expression."));
                    value = (ushort)(value / divisor);
                }
                else if (op == "%")
                {
                    pos++;
                    var divisor = ParseFactor(tokens, ref pos, loc, lookup);
                    if (divisor == 0)
                        throw new AssemblyAbort(new AssemblerError(AssemblerError.SeverityKind.Error, 0,
                            "Division by zero in expression."));
                    value = (ushort)(value % divisor);
                }
                else if (op == "<<") { pos++; value = (ushort)(value << ParseFactor(tokens, ref pos, loc, lookup)); }
                else if (op == ">>") { pos++; value = (ushort)(value >> ParseFactor(tokens, ref pos, loc, lookup)); }
                else break;
            }
            return value;
        }

        //factor := [-] primary
        private static ushort ParseFactor(List<Token> tokens, ref int pos, ushort loc,
            Func<string, ushort> lookup)
        {
            if (pos < tokens.Count && tokens[pos].Text == "-")
            {
                pos++;
                return (ushort)(0 - ParseFactor(tokens, ref pos, loc, lookup));
            }
            return ParsePrimary(tokens, ref pos, loc, lookup);
        }

        private static ushort ParsePrimary(List<Token> tokens, ref int pos, ushort loc,
            Func<string, ushort> lookup)
        {
            if (pos >= tokens.Count)
                throw new AssemblyAbort(new AssemblerError(AssemblerError.SeverityKind.Error, 0,
                    "Expression ended unexpectedly."));
            var token = tokens[pos];
            if (token.IsOperator && token.Text == "(")
            {
                pos++;
                var value = ParseExpression(tokens, ref pos, loc, lookup);
                if (pos >= tokens.Count || tokens[pos].Text != ")")
                    throw new AssemblyAbort(new AssemblerError(AssemblerError.SeverityKind.Error, 0,
                        "Missing ')' in expression."));
                pos++;
                return value;
            }
            pos++;
            if (token.IsNumber) return (ushort)token.Number;
            if (token.Text == "$") return loc;
            //The lookup decides what a miss means: an error in pass 2, zero in pass 1.
            return lookup(token.Text);
        }
    }
}