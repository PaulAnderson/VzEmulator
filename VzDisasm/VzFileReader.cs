using System;

namespace VzDisasm
{
    // Reads the VzFile program format the GUI loads (.vz files): a 4-byte header, the
    // file type at offset 21, the load address at 22-23 and the program from 24. The
    // header test and the offsets are the same ones FileHandler.LoadFile uses, so the
    // offline path loads a file exactly where the GUI would have put it.
    public static class VzFileReader
    {
        public class ParsedFile
        {
            public ushort StartAddress;
            public byte FileType;
            public byte[] Content;
        }

        public static bool IsVzFile(byte[] file)
        {
            if (file == null || file.Length < 24)
                return false;

            var header = file[0] | (file[1] << 8) | (file[2] << 16) | (file[3] << 24);
            return (header & 0xffff) == 0x2020
                || header == 0xA0D2020
                || header == 0x30465a56
                || header == 0x4f465a56;
        }

        public static ParsedFile Parse(byte[] file)
        {
            if (!IsVzFile(file))
                throw new ArgumentException("not a VzFile", "file");

            var parsed = new ParsedFile
            {
                StartAddress = (ushort)(file[22] | (file[23] << 8)),
                FileType = file[21],
                Content = new byte[file.Length - 24],
            };
            Array.Copy(file, 24, parsed.Content, 0, parsed.Content.Length);
            return parsed;
        }
    }
}