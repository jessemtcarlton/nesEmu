using System.Runtime.InteropServices;

namespace BeamRacer.Libretro.Abi;

/// <summary><c>struct retro_memory_map</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct RetroMemoryMap
{
    public IntPtr Descriptors;
    public uint NumDescriptors;
}
