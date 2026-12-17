namespace VzEmulator.Assembler
{
    /// <summary>
    /// Turns Z80 assembler source text into machine code.
    /// </summary>
    public interface IAssembler
    {
        /// <summary>Human-readable engine name shown in summaries and the UI.</summary>
        string Name { get; }

        /// <summary>False when the engine cannot run here (e.g. sjasmplus.exe missing).</summary>
        bool IsAvailable { get; }

        /// <summary>
        /// Assemble <paramref name="source"/>, expecting code to be placed at
        /// <paramref name="origin"/>. Never throws; failures come back as
        /// diagnostics in the result.
        /// </summary>
        AssemblerResult Assemble(string source, ushort origin);
    }
}