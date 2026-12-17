using System.Collections.Generic;

namespace VzEmulator.Assembler
{
    /// <summary>
    /// Outcome of one assembly run: the machine code, where it will live,
    /// and any diagnostics the engine reported.
    /// </summary>
    public class AssemblerResult
    {
        public bool Success { get; set; }

        /// <summary>Human-readable engine name, e.g. "sjasmplus" or "built-in".</summary>
        public string EngineName { get; set; }

        /// <summary>Origin address the code was assembled for.</summary>
        public ushort Origin { get; set; }

        /// <summary>
        /// Address the CPU should be started at. Equals <see cref="Origin"/> in v1,
        /// because entry is via the ORG origin (label-based entry is deferred).
        /// </summary>
        public ushort EntryAddress { get; set; }

        public byte[] Code { get; set; }

        public List<AssemblerError> Errors { get; } = new List<AssemblerError>();

        public List<AssemblerError> Warnings { get; } = new List<AssemblerError>();

        public int ByteCount
        {
            get { return Code == null ? 0 : Code.Length; }
        }

        public string Summary()
        {
            if (!Success)
            {
                int errorCount = Errors.Count;
                return "Assembly failed (" + errorCount + " error" + (errorCount == 1 ? "" : "s") + ")";
            }
            return "Assembled " + ByteCount + " byte" + (ByteCount == 1 ? "" : "s") +
                   " at 0x" + Origin.ToString("X4") + " (" + EngineName + ")";
        }
    }
}