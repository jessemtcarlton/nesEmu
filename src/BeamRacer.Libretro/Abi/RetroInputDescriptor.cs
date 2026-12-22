using System.Runtime.InteropServices;

namespace BeamRacer.Libretro.Abi;

/// <summary><c>struct retro_input_descriptor</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct RetroInputDescriptor
{
    public uint Port, Device, Index, Id;
    public IntPtr Description;
}
