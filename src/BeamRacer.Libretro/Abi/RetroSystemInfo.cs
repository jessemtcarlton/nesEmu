using System.Runtime.InteropServices;

namespace BeamRacer.Libretro.Abi;

/// <summary><c>struct retro_system_info</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct RetroSystemInfo
{
    public IntPtr LibraryName, LibraryVersion, ValidExtensions;
    /// <summary>C <c>bool</c>: 1 = the core reads the game from its path itself.</summary>
    public byte NeedFullpath;
    public byte BlockExtract;
}
