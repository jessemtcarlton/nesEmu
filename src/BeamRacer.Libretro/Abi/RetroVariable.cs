using System.Runtime.InteropServices;

namespace BeamRacer.Libretro.Abi;

/// <summary><c>struct retro_variable</c>: key and value, UTF-8.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct RetroVariable
{
    public IntPtr Key, Value;
}
