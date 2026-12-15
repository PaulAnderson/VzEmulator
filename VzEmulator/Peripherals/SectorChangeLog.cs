using System;
using System.IO;
using System.Text;

namespace VzEmulator.Peripherals
{
    //An optional journal of every sector a running machine changes: one line per changed
    //sector, with the drive, track, sector and file offset, and the full old and new data
    //contents in hex. Append-only, so the history of a session's writes survives the
    //session - there is no established format for this among emulators (MAME's writable
    //CHDs track dirty regions but journal nothing human-readable), so the format is a
    //plain one any tool can grep or diff. Writing a log entry must never take the
    //emulator down: every failure is swallowed.
    public static class SectorChangeLog
    {
        private static readonly object logLock = new object();
        private static StreamWriter writer;
        private static string openPath;

        public static bool Enabled
        {
            get { return EmulatorSettings.LogSectorChanges; }
        }

        //driveNumber is the zero-based drive the write went to; it is logged one-based.
        //imagePath names the mounted image, used to derive the log's file when no log
        //file has been chosen.
        public static void Write(int driveNumber, Disk.Sector sector, byte[] oldData, byte[] newData, string imagePath)
        {
            if (!Enabled) return;

            var path = EmulatorSettings.SectorLogPath;
            if (string.IsNullOrEmpty(path))
            {
                //No log file chosen: an image with no file of its own has nowhere to journal to.
                if (string.IsNullOrEmpty(imagePath)) return;
                path = imagePath + ".sectors.log";
            }

            lock (logLock)
            {
                try
                {
                    if (writer == null || !string.Equals(openPath, path, StringComparison.OrdinalIgnoreCase))
                    {
                        if (writer != null) writer.Dispose();
                        var directory = Path.GetDirectoryName(path);
                        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                            Directory.CreateDirectory(directory);
                        writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read), Encoding.UTF8);
                        openPath = path;
                    }
                    writer.WriteLine(string.Format(
                        "{0:yyyy-MM-dd HH:mm:ss.fff} Drive={1} Track={2} Sector={3} Offset={4:X6} Old={5} New={6}",
                        DateTime.Now, driveNumber + 1, sector.trackNo, sector.sectorNo, sector.startIndex,
                        ToHex(oldData), ToHex(newData)));
                    writer.Flush();
                }
                catch
                {
                    //A journal that cannot be written is simply not written.
                }
            }
        }

        private static string ToHex(byte[] data)
        {
            if (data == null) return "";
            var builder = new StringBuilder(data.Length * 2);
            foreach (var b in data)
                builder.Append(b.ToString("X2"));
            return builder.ToString();
        }
    }
}