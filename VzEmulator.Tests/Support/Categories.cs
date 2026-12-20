namespace VzEmulator.Tests.Support
{
    //Test tiers carried as xUnit traits so `dotnet test --filter` can pick them:
    //
    //  Unit        - no disk, no ROM, no CPU: pure functions and small fakes
    //  Integration - real Machine/runner objects, still no user interaction
    //  Rom         - needs the untracked ROM images; skip-guarded so the suite
    //                still runs (minus these) on a machine that has none
    //  Slow        - long-running or resource-heavy; opt in explicitly
    internal static class Categories
    {
        public const string Unit = "Unit";
        public const string Integration = "Integration";
        public const string Rom = "Rom";
        public const string Slow = "Slow";
    }
}