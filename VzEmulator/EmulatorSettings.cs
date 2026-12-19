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
                    //On a fresh profile the folder may not exist yet, and WriteAllLines
                    //does not create it - without this nothing would ever persist.
                    Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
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

        //Whether a disk mounted from a file is checked before it mounts. On by
        //default; when off the loader behaves the way it has always behaved.
        public static bool ValidateDisksOnMount
        {
            get { return GetBool("ValidateDisksOnMount", true); }
            set { Load(); lock (settingsLock) { values["ValidateDisksOnMount"] = value ? "true" : "false"; } Save(); }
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

        //Whether the VNC server is armed. Mirrors the Emulation menu checkbox, so a
        //server that was on when the app closed comes back on at the next start.
        public static bool VncEnabled
        {
            get { return GetBool("VncEnabled", false); }
            set { Load(); lock (settingsLock) { values["VncEnabled"] = value ? "true" : "false"; } Save(); }
        }

        //The TCP port the VNC server listens on. 5901 by default - one above the
        //RFB convention of 5900, which system VNC services often occupy. The
        //--vnc-port CLI default is 5900.
        public static int VncPort
        {
            get { return GetInt("VncPort", 5901); }
            set { Load(); lock (settingsLock) { values["VncPort"] = value.ToString(); } Save(); }
        }

        //The address the VNC server binds to. 127.0.0.1 by default, so only the
        //local machine can connect; widen it deliberately to let other machines in.
        public static string VncBind
        {
            get { return GetString("VncBind", "127.0.0.1"); }
            set { Load(); lock (settingsLock) { values["VncBind"] = value ?? "127.0.0.1"; } Save(); }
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

        //The variable names pinned in the BASIC debugger's watch window, comma-separated,
        //kept across sessions so a pin survives closing the window. Capped like the
        //editor's source: a stray paste cannot bloat the settings file.
        public static string BasicVariableWatchList
        {
            get { return GetString("BasicVariableWatchList", ""); }
            set
            {
                var text = value ?? "";
                if (text.Length > 65536) text = text.Substring(0, 65536);
                Load(); lock (settingsLock) { values["BasicVariableWatchList"] = text; } Save();
            }
        }

        //Recently opened files, most recent first, kept across sessions. One key per
        //slot - Recent0 to Recent9 - each holding "escapedPath|kind|context". The path
        //is URI-escaped so the pipe delimiter can never appear inside it (Windows
        //allows pipes in file names); the context is the drive number for a disk, the
        //ROM socket number for a ROM, and 0 otherwise.
        public enum RecentFileKind { Disk, Vz, Image, Rom }

        public struct RecentFileEntry
        {
            public string Path { get; private set; }
            public RecentFileKind Kind { get; private set; }
            public int Context { get; private set; }

            public RecentFileEntry(string path, RecentFileKind kind, int context)
            {
                Path = path;
                Kind = kind;
                Context = context;
            }
        }

        //How many files the list remembers. Opening an eleventh evicts the oldest.
        public const int RecentFileCount = 10;

        //Remember a file as the most recently opened one. Re-opening a file already on
        //the list moves it to the front with the new kind and context. Like everything
        //here, this never throws: a bad path or an unwritable settings file simply
        //leaves the list as it was.
        public static void AddRecentFile(string path, RecentFileKind kind, int context)
        {
            Load();
            lock (settingsLock)
            {
                try
                {
                    if (string.IsNullOrEmpty(path)) return;
                    var normalized = NormalizeRecentPath(path);
                    if (normalized == null) return;

                    //Drop any existing entry for the same file, then shift the rest
                    //down to make room at the front.
                    var survivors = new List<RecentFileEntry>();
                    for (var i = 0; i < RecentFileCount; i++)
                    {
                        var entry = DecodeRecent(GetString("Recent" + i, null));
                        if (!entry.HasValue) continue;
                        //The same file re-opened elsewhere: the new entry below
                        //replaces it, whatever kind or context it had.
                        if (NormalizeRecentPath(entry.Value.Path) == normalized) continue;
                        survivors.Add(entry.Value);
                        if (survivors.Count == RecentFileCount - 1) break;
                    }

                    var ordered = new List<RecentFileEntry> { new RecentFileEntry(normalized, kind, context) };
                    ordered.AddRange(survivors);
                    for (var i = 0; i < RecentFileCount; i++)
                    {
                        if (i < ordered.Count) values["Recent" + i] = EncodeRecent(ordered[i]);
                        else values.Remove("Recent" + i);
                    }
                    Save();
                }
                catch
                {
                    //A file that cannot be remembered is simply not remembered.
                }
            }
        }

        //The remembered files, most recent first. Entries whose file no longer exists
        //are dropped, and the list is rewritten so they do not linger.
        public static List<RecentFileEntry> GetRecentFiles()
        {
            var files = new List<RecentFileEntry>();
            var dropped = false;
            for (var i = 0; i < RecentFileCount; i++)
            {
                var entry = DecodeRecent(GetString("Recent" + i, null));
                if (!entry.HasValue)
                {
                    dropped = true; //a corrupt slot is cleaned up too
                    continue;
                }
                if (!File.Exists(entry.Value.Path))
                {
                    dropped = true;
                    continue;
                }
                files.Add(entry.Value);
            }
            if (dropped) RewriteRecentSlots(files);
            return files;
        }

        //Forget everything.
        public static void ClearRecentFiles()
        {
            Load();
            lock (settingsLock)
            {
                for (var i = 0; i < RecentFileCount; i++)
                    values.Remove("Recent" + i);
                Save();
            }
        }

        //Rewrite the Recent0..9 keys from a compacted list and persist.
        private static void RewriteRecentSlots(List<RecentFileEntry> files)
        {
            lock (settingsLock)
            {
                for (var i = 0; i < RecentFileCount; i++)
                {
                    if (i < files.Count) values["Recent" + i] = EncodeRecent(files[i]);
                    else values.Remove("Recent" + i);
                }
                Save();
            }
        }

        //The absolute path an entry is compared and stored by, or null when the path
        //is unusable (GetFullPath throws on illegal characters, which must not escape).
        private static string NormalizeRecentPath(string path)
        {
            try { return Path.GetFullPath(path); }
            catch { return null; }
        }

        private static string EncodeRecent(RecentFileEntry entry)
        {
            return Uri.EscapeDataString(entry.Path) + "|" + entry.Kind + "|" + entry.Context;
        }

        //Decode one stored value, or null when it is malformed - a corrupt slot is
        //simply dropped, never an error.
        private static RecentFileEntry? DecodeRecent(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var first = text.IndexOf('|');
            if (first <= 0) return null;
            var rest = text.Substring(first + 1);
            var second = rest.IndexOf('|');
            if (second <= 0) return null;

            string path;
            try { path = Uri.UnescapeDataString(text.Substring(0, first)); }
            catch { return null; }

            RecentFileKind kind;
            var kindText = rest.Substring(0, second);
            if (!Enum.TryParse(kindText, out kind)) return null;
            if (!Enum.IsDefined(typeof(RecentFileKind), kind)) return null;

            int context;
            if (!int.TryParse(rest.Substring(second + 1), out context)) return null;

            return new RecentFileEntry(path, kind, context);
        }
    }
}