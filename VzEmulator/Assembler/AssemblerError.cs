using System;

namespace VzEmulator.Assembler
{
    /// <summary>
    /// One diagnostic produced while assembling a source program.
    /// </summary>
    public class AssemblerError
    {
        public enum SeverityKind
        {
            Error,
            Warning
        }

        public SeverityKind Severity { get; }

        /// <summary>1-based source line number; 0 means "not attributable to a line".</summary>
        public int Line { get; }

        public string Message { get; }

        /// <summary>The raw offending source line, for context in the error pane.</summary>
        public string SourceLine { get; }

        public AssemblerError(SeverityKind severity, int line, string message, string sourceLine = null)
        {
            Severity = severity;
            Line = line;
            Message = message;
            SourceLine = sourceLine;
        }

        public string Format()
        {
            string prefix = Line > 0 ? "line " + Line + ": " : "";
            string kind = Severity == SeverityKind.Error ? "error: " : "warning: ";
            string result = prefix + kind + Message;
            if (!string.IsNullOrEmpty(SourceLine))
            {
                result += Environment.NewLine + "    " + SourceLine.Trim();
            }
            return result;
        }

        public override string ToString()
        {
            return Format();
        }
    }
}