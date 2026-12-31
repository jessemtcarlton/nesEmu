using System.Runtime.InteropServices;

namespace BeamRacer.Libretro.Abi;

/// <summary><c>struct retro_controller_info</c>: a port's devices (an array of these, one per port, ends with a zero entry).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct RetroControllerInfo
{
    public IntPtr Types;
    public uint NumTypes;
}
