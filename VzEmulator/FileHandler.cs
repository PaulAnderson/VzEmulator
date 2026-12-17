using System;
using VzEmulator.Peripherals;

namespace VzEmulator
{
    internal class FileHandler
    {
        private FileIO reader { get; set; }
        private IMemoryAccessor memory { get; set; }
        private VideoMemory videoMemory { get; set; }

        public FileHandler(FileIO fileReader, IMemoryAccessor memory, VideoMemory videoMemory)
        {
            this.reader = fileReader;
            this.memory = memory;
            this.videoMemory = videoMemory;
        }

        /// <summary>
        /// Loads a file into memory and sets address pointers
        /// </summary>
        /// <param name="Filename"></param>
        /// <returns>The address range of the </returns>
        public AddressRange LoadFile(string Filename)
        {
            var file = reader.LoadFile(Filename);
            if (IsVzFile(file))
            {
                //valid vz file
                ushort addr = StartAddressOf(file);
                if (file.fileType != VzConstants.FileTypeBasic && file.fileType != VzConstants.FileTypeMC)
                {
                    throw new Exception($"Unknown File Header: 0x{file.header:X}");
                }
                return LoadPayload(file.fileType, addr, PayloadOf(file));
            }
            else
            {
                //invalid file
                throw new Exception($"Invalid .vz file. Unknown File Header: 0x{file.header:X4} or Type File: 0x{file.fileType:X2}");
            }
        }

        //The header magics that mark a .vz file: the 0x2020 form every writer here uses,
        //and the three legacy magics the older tools left behind.
        internal static bool IsVzFile(VzFile file)
        {
            return (file.header & 0xffff) == 0x2020
                | file.header == 0xA0D2020
                | file.header == 0x30465a56
                | file.header == 0x4f465a56;
        }

        //The load address a file's header names.
        internal static ushort StartAddressOf(VzFile file)
        {
            ushort addr = (ushort)file.startaddr_h;
            addr <<= 8;
            addr |= file.startaddr_l;
            return addr;
        }

        //The payload bytes behind a file's header.
        internal static byte[] PayloadOf(VzFile file)
        {
            var payload = new byte[file.content.Length - VzFile.ProgramContentStart];
            Array.Copy(file.content, VzFile.ProgramContentStart, payload, 0, payload.Length);
            return payload;
        }

        //A read .vz file's header fields and payload for a caller that wants to look at
        //the program rather than load it - the BASIC editor's Open .vz. Throws on a file
        //whose magic is not a .vz.
        internal void ReadVzFile(string fileName, out byte fileType, out ushort startAddress, out byte[] payload)
        {
            var file = reader.LoadFile(fileName);
            if (!IsVzFile(file))
                throw new Exception($"Invalid .vz file. Unknown File Header: 0x{file.header:X4}");
            fileType = file.fileType;
            startAddress = StartAddressOf(file);
            payload = PayloadOf(file);
        }

        //Payload bytes into memory at an address, with the pointers that go with the
        //file's type - shared by the .vz load above and the BASIC editor's tokenise-and-
        //load, so both leave the machine holding the same bookkeeping.
        internal AddressRange LoadPayload(byte fileType, ushort addr, byte[] payload)
        {
            ushort addrEnd;
            unchecked
            {
                addrEnd = (ushort)(addr + payload.Length);
            }

            //load content
            for (int i = 0; i < payload.Length; i++)
            {
                memory[addr + i] = payload[i];
            }

            //Save the pointer the file's type puts its start at
            if (fileType == VzConstants.FileTypeBasic)
            {
                //basic file
                memory[VzConstants.StartBasicProgramPtr] = (byte)(addr & 0x00FF);
                memory[VzConstants.StartBasicProgramPtr + 1] = (byte)((addr & 0xFF00) >> 8);

                //save end address pointer
                memory[VzConstants.EndBasicProgramPtr] = (byte)(addrEnd & 0x00FF);
                memory[VzConstants.EndBasicProgramPtr + 1] = (byte)((addrEnd & 0xFF00) >> 8);
                memory[VzConstants.DimVariablesPtr] = (byte)(addrEnd & 0x00FF);
                memory[VzConstants.DimVariablesPtr + 1] = (byte)((addrEnd & 0xFF00) >> 8);
                memory[VzConstants.InterruptHookPtr] = (byte)(addrEnd & 0x00FF);
                memory[VzConstants.InterruptHookPtr + 1] = (byte)((addrEnd & 0xFF00) >> 8);
            }
            else if (fileType == VzConstants.FileTypeMC)
            {
                //Machinecode file
                memory[VzConstants.UserExecWordPtr] = (byte)(addr & 0x00FF);
                memory[VzConstants.UserExecWordPtr + 1] = (byte)((addr & 0xFF00) >> 8);
            }
            else
            {
                throw new Exception($"Unknown file type: 0x{fileType:X2}");
            }

            //Refresh video memory in case the loaded file overlapped with video memory.
            videoMemory.UpdateVideoMemoryFromMainMemory();
            return new AddressRange(addr, addrEnd);
        }

        //Payload bytes out to disk as a .vz file, in the same 0x2020 header form the
        //machine's own SAVE writes, so its output loads through the ordinary Open .vz path.
        internal void SaveBasicPayload(string fileName, ushort startAddress, byte[] payload)
        {
            var file = new VzFile(payload.Length);
            file.header = 0x2020;
            file.fileType = VzConstants.FileTypeBasic;
            unchecked
            {
                file.startaddr_h = (byte)((startAddress & 0xFF00) >> 8);
                file.startaddr_l = (byte)(startAddress & 0xFF);
            }
            Array.Copy(payload, 0, file.content, VzFile.ProgramContentStart, payload.Length);
            reader.WriteFile(fileName, file.content);
        }

        public void SaveFile(byte FileType, string Filename, ushort StartAddress, ushort EndAddress)
        {
            var length = EndAddress - StartAddress;
            var file = new VzFile(length);
            file.header = 0x2020;
            file.fileType = FileType;
            unchecked
            {
                file.startaddr_h = (byte)((StartAddress & 0xFF00) >> 8);
                file.startaddr_l = (byte)(StartAddress & 0xFF);
            }
            for (int i = 0; i < file.content.Length - VzFile.ProgramContentStart; i++)
            {
                file.content[i + VzFile.ProgramContentStart] = memory[StartAddress + i];
            }

            reader.WriteFile(Filename, file.content);

        }

    }
}
