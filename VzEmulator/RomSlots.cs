using System;

namespace VzEmulator
{
    //The three ROM sockets on the bus, each holding one file chosen at runtime: the main
    //ROM at 0x0000 (a 16K socket that also takes a combined 24K ROM with DOS), an optional
    //DOS ROM at 0x4000, and an optional extra ROM at 0x6000. BuildImage assembles the
    //sockets into the memory image Machine.Setup applies. There is no UI or machine state
    //here, so the assembly rules can be checked on their own.
    public class RomSlots
    {
        public const int MainStart = 0x0000;
        //The main socket takes anything up to the end of the extra socket: a combined 24K ROM
        //fills it to 0x5FFF, and a ROM bigger than that spills its overflow into the DOS and
        //extra sockets below, the same span a 16K + 8K pair would fill.
        public const int MainMaxSize = 0x6800;
        public const int DosStart = 0x4000;
        public const int DosSize = 0x2000;
        //The DOS socket likewise spills up to 0x2800 - 0x4000 through 0x67FF into the extra
        //socket's span - before it is too big to fit anywhere.
        public const int DosMaxSize = 0x2800;
        public const int ExtraStart = 0x6000;
        public const int ExtraSize = 0x0800;
        public const int ImageSize = 0x6800; //up to the end of the extra socket

        private const string DefaultMainRomFilename = "Roms/VZ300.ROM";
        private const string DefaultDosRomFilename = "Roms/VZDOS.ROM";
        private const string PlaceHolderRomFilename = "Roms/Placeholder.Rom";

        private readonly Func<string, byte[]> readFile;
        private string mainFileName;
        private byte[] mainContent;
        private string dosFileName;
        private byte[] dosContent;
        private string extraFileName;
        private byte[] extraContent;

        public RomSlots(Func<string, byte[]> readFile)
        {
            this.readFile = readFile;
        }

        //The defaults the emulator has always booted with: VZ300.ROM when present, the
        //placeholder otherwise. A separate DOS ROM is only plugged in when the main one is
        //small enough to need it - the combined 24K VZ300.ROM carries its own DOS at
        //0x4000-0x5FFF, and overwriting that with VZDOS.ROM by default would change what
        //the machine boots with. The ROMs window lets the user plug one in over a combined
        //main ROM deliberately, with the overlap flagged.
        public static RomSlots CreateDefaults(Func<string, byte[]> readFile)
        {
            //In portable mode these anchor to the exe folder; outside it they stay
            //working-directory-relative, exactly as they have always been.
            var main = AppPaths.Resolve(DefaultMainRomFilename);
            var dos = AppPaths.Resolve(DefaultDosRomFilename);
            var placeholder = AppPaths.Resolve(PlaceHolderRomFilename);
            var roms = new RomSlots(readFile);
            roms.SetMain(System.IO.File.Exists(main) ? main : placeholder);
            if (roms.MainLength <= 0x4000 && System.IO.File.Exists(dos))
                roms.SetDos(dos);
            return roms;
        }

        public string MainFileName { get { return mainFileName; } }
        public int MainLength { get { return mainContent == null ? 0 : mainContent.Length; } }
        public bool MainLoaded { get { return mainContent != null; } }

        public string DosFileName { get { return dosFileName; } }
        public int DosLength { get { return dosContent == null ? 0 : dosContent.Length; } }
        public bool DosLoaded { get { return dosContent != null; } }

        public string ExtraFileName { get { return extraFileName; } }
        public int ExtraLength { get { return extraContent == null ? 0 : extraContent.Length; } }
        public bool ExtraLoaded { get { return extraContent != null; } }

        public void SetMain(string fileName)
        {
            mainContent = ReadSlot(fileName, MainMaxSize, "main ROM", MainMaxSize.ToString("X4"));
            mainFileName = mainContent == null ? null : fileName;
        }

        public void SetDos(string fileName)
        {
            dosContent = ReadSlot(fileName, DosMaxSize, "DOS ROM", DosMaxSize.ToString("X4"));
            dosFileName = dosContent == null ? null : fileName;
        }

        public void SetExtra(string fileName)
        {
            extraContent = ReadSlot(fileName, ExtraSize, "extra ROM", ExtraSize.ToString("X4"));
            extraFileName = extraContent == null ? null : fileName;
        }

        private byte[] ReadSlot(string fileName, int maxSize, string slotName, string maxSizeHex)
        {
            if (string.IsNullOrEmpty(fileName))
                return null;
            var content = readFile(fileName);
            if (content == null || content.Length == 0)
                throw new ArgumentException("The " + slotName + " file is empty: " + fileName);
            if (content.Length > maxSize)
                throw new ArgumentException(string.Format("The {0} is {1} bytes - too large for its socket (max 0x{2})",
                    slotName, content.Length, maxSizeHex));
            return content;
        }

        //The bytes the machine would see at 0x0000-0x67FF with these sockets: the main ROM
        //from 0x0000 (it fills the whole span when big enough), then the DOS ROM over it at
        //0x4000 when one is loaded and enabled, then the extra ROM at 0x6000. Each ROM loads
        //over whatever the previous ones left, so an explicitly plugged socket always wins
        //the overlap. With the DOS ROM disabled the 0x4000-0x5FFF area is cleared, as the
        //Dos Rom checkbox always did - main ROM overflow past 0x6000 still reaches the extra
        //socket, the DOS disable only covers the DOS socket's own span.
        public byte[] BuildImage(bool dosEnabled)
        {
            var image = new byte[ImageSize];
            if (mainContent != null)
                Array.Copy(mainContent, 0, image, MainStart, Math.Min(mainContent.Length, ImageSize));
            if (dosEnabled && dosContent != null)
                Array.Copy(dosContent, 0, image, DosStart, Math.Min(dosContent.Length, DosMaxSize));
            if (extraContent != null)
                Array.Copy(extraContent, 0, image, ExtraStart, Math.Min(extraContent.Length, ExtraSize));
            if (!dosEnabled)
                Array.Clear(image, DosStart, DosSize);
            return image;
        }

        //A combined 24K main ROM already occupies 0x4000-0x5FFF. Loading a separate DOS ROM
        //on top of it is allowed, but it overwrites that part of the main ROM in memory.
        public bool DosOverwritesMainRom
        {
            get { return dosContent != null && mainContent != null && mainContent.Length > 0x4000; }
        }

        //How much of the 0x4000-0x5FFF span the main ROM fills from its own overflow - zero
        //unless the main ROM runs past 0x4000, and only meaningful while the DOS ROM is
        //enabled, since disabling it clears that area from the image.
        public int MainBytesIntoDosArea(bool dosEnabled)
        {
            if (!dosEnabled || mainContent == null)
                return 0;
            return Math.Max(0, Math.Min(mainContent.Length, DosStart + DosSize) - DosStart);
        }

        //How much of the 0x6000-0x67FF span the main ROM fills from its own overflow. This
        //ignores the DOS enable: main ROM bytes past 0x6000 reach the image either way, they
        //are just overwritten wherever an extra ROM is also loaded.
        public int MainBytesIntoExtraArea
        {
            get
            {
                if (mainContent == null)
                    return 0;
                return Math.Max(0, Math.Min(mainContent.Length, ImageSize) - ExtraStart);
            }
        }

        //How much of the 0x6000-0x67FF span the DOS ROM fills from its own overflow - the
        //bytes of a DOS ROM loaded past its 0x2000 socket that spill into the extra socket.
        public int DosBytesIntoExtraArea(bool dosEnabled)
        {
            if (!dosEnabled || dosContent == null)
                return 0;
            return Math.Max(0, Math.Min(dosContent.Length, ImageSize - DosStart) - DosSize);
        }
    }
}