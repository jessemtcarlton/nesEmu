using System.Runtime.InteropServices;

namespace BeamRacer.Libretro.Abi;

/// <summary><c>struct retro_controller_description</c>: a device a port can hold (its name and device id, maybe subclassed).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct RetroControllerDescription
{
    public IntPtr Description;
    public uint Id;
}
