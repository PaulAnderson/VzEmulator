using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace VzEmulator.Peripherals
{
    public enum DriveStatusChangeType
    {
        Control,
        DataWrite,
        DataRead,
        WriteProtectRead,
        ActiveDriveChanged,
        MediaChanged,
    }

    public class DriveStatusChange
    {
        public DriveStatusChangeType ChangeType { get; set; }
        public int DriveNumber { get; set; }
        public int CurrentTrack { get; set; }
        public int CurrentSector { get; set; }
        public byte[] bytesWritten { get; set; }
        public byte[] bytesRead { get; set; }
        public int DataLocation { get; set; }
        public string ImageFileName { get; set; }
        //Whether per-sector persistence is armed for the drive that just wrote - its
        //completed sector writes are finding their way back to a file by themselves.
        //Flux drives never arm it: their medium persists only via an explicit save.
        public bool AutosaveArmed { get; set; }
        //True when the read or write happened with the head positioned between two
        //tracks rather than over one.
        public bool HeadBetweenTracks { get; set; }
    }
}
