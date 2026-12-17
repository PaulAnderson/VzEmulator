using System;
using System.Collections.Generic;
using System.IO;

namespace VzEmulator
{
    //The app's small store of persistent preferences. It has no other home: there is no
    //settings mechanism anywhere else, and Properties.Settings exists but is empty. A
    //plain key=value file under %APPDATA%\VzEmulator, read on first access and rewritten
    //on every change. Nothing here may ever throw - a settings file that cannot be read
    //or written simply leaves the defaults in place.
    public static class EmulatorSettings
    {
        private static readonly object settingsLock = new object();
        private static bool loaded;
        private static readonly Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static string SettingsPath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VzEmulator", "settings.ini");
            }
        }

        private static void Load()
        {
            lock (settingsLock)
            {
                if (loaded) return;
                loaded = true;
                try
                {
                    if (!File.Exists(SettingsPath)) return;
                    foreach (var line in File.ReadAllLines(SettingsPath))
                    {
                        var text = line.Trim();
                        if (text.Length == 0 || text.StartsWith(";") || text.StartsWith("#")) continue;
                        var split = text.IndexOf('=');
                        if (split <= 0) continue;
                        values[text.Substring(0, split).Trim()] = text.Substring(split + 1).Trim();
                    }
                }
                catch
                {
                    //A settings file that cannot be read simply holds its defaults.
                }
            }
        }

        private static void Save()
        {
            lock (settingsLock)
            {
                try
                {
                    var lines = new List<string>();
                    foreach (var pair in values)
                        lines.Add(pair.Key + "=" + pair.Value);
                    File.WriteAllLines(SettingsPath, lines);
                }
                catch
                {
                    //Preferences that cannot be saved are simply not saved.
                }
            }
        }

        private static string GetString(string key, string fallback)
        {
            Load();
            lock (settingsLock)
            {
                string value;
                return values.TryGetValue(key, out value) ? value : fallback;
            }
        }

        private static bool GetBool(string key, bool fallback)
        {
            var text = GetString(key, null);
            if (text == null) return fallback;
            bool parsed;
            return bool.TryParse(text, out parsed) ? parsed : fallback;
        }

        private static int GetInt(string key, int fallback)
        {
            var text = GetString(key, null);
            if (text == null) return fallback;
            int parsed;
            return int.TryParse(text, out parsed) ? parsed : fallback;
        }

        //Whether a disk mounted from a file gets per-sector autosave to that file by
        //default. On unless the user has turned it off.
        public static bool AutosaveDisks
        {
            get { return GetBool("AutosaveDisks", true); }
            set { Load(); lock (settingsLock) { values["AutosaveDisks"] = value ? "true" : "false"; } Save(); }
        }

        //Whether completed sector writes are journaled, old and new contents in hex.
        public static bool LogSectorChanges
        {
            get { return GetBool("LogSectorChanges", false); }
            set { Load(); lock (settingsLock) { values["LogSectorChanges"] = value ? "true" : "false"; } Save(); }
        }

        //The sector log's file. Empty means derive the log's name from the mounted
        //image's own file, beside it.
        public static string SectorLogPath
        {
            get { return GetString("SectorLogPath", ""); }
            set { Load(); lock (settingsLock) { values["SectorLogPath"] = value ?? ""; } Save(); }
        }

        //Whether the virtual RS-232 link is armed. Mirrors the menu checkbox, so a
        //link that was on when the app closed comes back on at the next start.
        public static bool Rs232Enabled
        {
            get { return GetBool("Rs232Enabled", false); }
            set { Load(); lock (settingsLock) { values["Rs232Enabled"] = value ? "true" : "false"; } Save(); }
        }

        //Which transport the RS-232 link uses: "Server" (the emulator listens for a
        //terminal) or "Client" (the emulator dials a terminal). Any other value is
        //treated as Server.
        public static string Rs232Mode
        {
            get { return GetString("Rs232Mode", "Server"); }
            set { Load(); lock (settingsLock) { values["Rs232Mode"] = value ?? "Server"; } Save(); }
        }

        //The TCP port a server listens on, or a client dials. 23 by default, so a
        //plain `telnet localhost` or netcat works with zero configuration; change it
        //when the default is taken (the Windows Telnet service, for instance).
        public static int Rs232TcpPort
        {
            get { return GetInt("Rs232TcpPort", 23); }
            set { Load(); lock (settingsLock) { values["Rs232TcpPort"] = value.ToString(); } Save(); }
        }

        //The host a client-mode link dials. Only consulted when Rs232Mode is Client.
        public static string Rs232TcpHost
        {
            get { return GetString("Rs232TcpHost", "localhost"); }
            set { Load(); lock (settingsLock) { values["Rs232TcpHost"] = value ?? "localhost"; } Save(); }
        }

        //Whether the memory window's byte view shows decoded 16-bit words and an ASCII
        //column instead of hex bytes and raw glyphs. Off by default, so the view opens
        //the way it has always looked.
        public static bool MemoryViewDecodedMode
        {
            get { return GetBool("MemoryViewDecodedMode", false); }
            set { Load(); lock (settingsLock) { values["MemoryViewDecodedMode"] = value ? "true" : "false"; } Save(); }
        }

        //The assembler window's source text, restored between sessions. Capped at
        //64 KB so a stray paste cannot bloat the settings file without limit.
        public static string AssemblerSource
        {
            get { return GetString("AssemblerSource", ""); }
            set
            {
                var text = value ?? "";
                if (text.Length > 65536) text = text.Substring(0, 65536);
                Load(); lock (settingsLock) { values["AssemblerSource"] = text; } Save();
            }
        }

        //The assembler window's origin address, in the same text form the user types
        //("0x8000" by default).
        public static string AssemblerOrigin
        {
            get { return GetString("AssemblerOrigin", "0x8000"); }
            set { Load(); lock (settingsLock) { values["AssemblerOrigin"] = value ?? "0x8000"; } Save(); }
        }

        //Which assembler engine the window uses: "sjasmplus" or "built-in".
        public static string AssemblerEngine
        {
            get { return GetString("AssemblerEngine", "sjasmplus"); }
            set { Load(); lock (settingsLock) { values["AssemblerEngine"] = string.IsNullOrEmpty(value) ? "sjasmplus" : value; } Save(); }
        }

        //An explicit path to sjasmplus.exe. Empty means auto-detect: the copy shipped
        //in the app's Tools folder, then sjasmplus.exe on the PATH.
        public static string AssemblerSjasmplusPath
        {
            get { return GetString("AssemblerSjasmplusPath", ""); }
            set { Load(); lock (settingsLock) { values["AssemblerSjasmplusPath"] = value ?? ""; } Save(); }
        }

        //The BASIC editor window's source text, restored between sessions. Capped at
        //64 KB like the assembler's, so a stray paste cannot bloat the settings file.
        public static string BasicEditorSource
        {
            get { return GetString("BasicEditorSource", ""); }
            set
            {
                var text = value ?? "";
                if (text.Length > 65536) text = text.Substring(0, 65536);
                Load(); lock (settingsLock) { values["BasicEditorSource"] = text; } Save();
            }
        }
    }
}