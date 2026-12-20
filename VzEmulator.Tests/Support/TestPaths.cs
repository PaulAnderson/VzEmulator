using System;
using System.IO;

namespace VzEmulator.Tests.Support
{
    //Locates the pieces of the checkout the tests need without assuming where
    //the test output directory ends up (bin\Debug\net10.0-windows under the test
    //project, wherever that is on a build machine).
    internal static class TestPaths
    {
        private static readonly object WorkingDirectoryLock = new object();
        private static bool workingDirectoryFixed;

        public static string BinDirectory => AppContext.BaseDirectory;

        public static string SolutionRoot
        {
            get
            {
                var directory = new DirectoryInfo(BinDirectory);
                while (directory != null)
                {
                    if (File.Exists(Path.Combine(directory.FullName, "VzEmulator.sln")))
                        return directory.FullName;
                    directory = directory.Parent;
                }
                throw new InvalidOperationException(
                    "Could not find VzEmulator.sln above " + BinDirectory);
            }
        }

        //The app project directory inside the checkout; Roms\ and Fonts\ live there.
        public static string AppProjectDir => Path.Combine(SolutionRoot, "VzEmulator");

        public static string FixturesDir => Path.Combine(BinDirectory, "Fixtures");

        public static string Fixture(string name) => Path.Combine(FixturesDir, name);

        public static string RomPath(string name) => Path.Combine(AppProjectDir, "Roms", name);

        public static bool RomAvailable(string name) => File.Exists(RomPath(name));

        //Some production code resolves assets relative to the current directory
        //(the text renderer wants Fonts\font.png, default ROM slots want
        //Roms\Placeholder.Rom). Point the process at a directory that has them:
        //the test output directory when the Content copy landed there, otherwise
        //the app project directory in the checkout.
        public static void EnsureWorkingDirectory()
        {
            lock (WorkingDirectoryLock)
            {
                if (workingDirectoryFixed)
                    return;
                workingDirectoryFixed = true;

                if (HasAppAssets(BinDirectory))
                    Directory.SetCurrentDirectory(BinDirectory);
                else if (HasAppAssets(AppProjectDir))
                    Directory.SetCurrentDirectory(AppProjectDir);
            }
        }

        private static bool HasAppAssets(string directory)
        {
            return File.Exists(Path.Combine(directory, "Roms", "Placeholder.Rom"))
                && File.Exists(Path.Combine(directory, "Fonts", "font.png"));
        }
    }
}