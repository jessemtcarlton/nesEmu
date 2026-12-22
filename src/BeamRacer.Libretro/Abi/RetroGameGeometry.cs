using System.Runtime.InteropServices;

namespace BeamRacer.Libretro.Abi;

/// <summary><c>struct retro_game_geometry</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct RetroGameGeometry
{
    public uint BaseWidth, BaseHeight, MaxWidth, MaxHeight;
    public float AspectRatio;
}
