using System.Runtime.InteropServices;

namespace BeamRacer.Libretro.Abi;

/// <summary><c>struct retro_memory_descriptor</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct RetroMemoryDescriptor
{
    public ulong Flags;
    public IntPtr Ptr;
    public nuint Offset, Start, Select, Disconnect, Len;
    public IntPtr AddrSpace;
}
