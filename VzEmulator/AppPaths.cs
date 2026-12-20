using System;
using System.IO;

namespace VzEmulator
{
    //Portable mode: an empty portable.txt next to the exe anchors every app-relative
    //path to the exe folder and moves settings.ini out of %APPDATA% into the exe
    //folder, so the whole tree can sit on a USB stick or be copied between machines.
    //The marker is checked once at start-up and cached; it is never re-read, and this
    //class must never call into EmulatorSettings (that would risk a cycle through its
    //settings lock).
    public static class AppPaths
    {
        private static readonly string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
        private static readonly bool isPortable =
            File.Exists(Path.Combine(baseDirectory, "portable.txt"));

        public static string BaseDirectory { get { return baseDirectory; } }

        public static bool IsPortable { get { return isPortable; } }

        //Where the settings file lives: beside the exe in portable mode, in the usual
        //application data folder otherwise.
        public static string SettingsPath
        {
            get
            {
                return IsPortable
                    ? Path.Combine(BaseDirectory, "settings.ini")
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VzEmulator", "settings.ini");
            }
        }

        //Anchors an app-relative path to the exe folder. Outside portable mode the
        //input is returned untouched, preserving today's working-directory-relative
        //behaviour exactly.
        public static string Resolve(string path)
        {
            if (!IsPortable || string.IsNullOrEmpty(path) || Path.IsPathRooted(path))
                return path;
            return Path.GetFullPath(Path.Combine(BaseDirectory, path));
        }
    }
}