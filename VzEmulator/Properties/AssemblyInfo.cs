using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

// General Information about an assembly is controlled through the following
// set of attributes. Change these attribute values to modify the information
// associated with an assembly.
[assembly: AssemblyTitle("Pauls Vz-300 Emulator")]
[assembly: AssemblyDescription("")]
[assembly: AssemblyConfiguration("")]
[assembly: AssemblyCompany("")]
[assembly: AssemblyProduct("VzEmulate")]
[assembly: AssemblyCopyright("Copyright Paul Anderson ©  2019 - 2024")]
[assembly: AssemblyTrademark("")]
[assembly: AssemblyCulture("")]

// Setting ComVisible to false makes the types in this assembly not visible
// to COM components.  If you need to access a type in this assembly from
// COM, set the ComVisible attribute to true on that type.
[assembly: ComVisible(false)]

// The following GUID is for the ID of the typelib if this project is exposed to COM
[assembly: Guid("bcd68f33-69ef-4b3f-9155-b20786f52614")]

// The headless command line disassembler (VzDisasm) drives the machine the same way the GUI
// does; it needs the internal MachineRunner entry points but the assembly is unsigned.
[assembly: InternalsVisibleTo("VzDisasm")]

// The unit/integration test suite exercises internals (VideoMemory, tokenizers,
// MachineRunner, ...); the test assembly is unsigned too.
[assembly: InternalsVisibleTo("VzEmulator.Tests")]

// Version information for an assembly consists of the following four values:
//
//      Major Version
//      Minor Version
//      Build Number
//      Revision
//
// You can specify all the values or you can default the Build and Revision Numbers
// by using the '*' as shown below:
// [assembly: AssemblyVersion("1.0.*")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
