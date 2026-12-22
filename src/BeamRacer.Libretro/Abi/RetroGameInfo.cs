using System.Runtime.InteropServices;

namespace BeamRacer.Libretro.Abi;

/// <summary><c>struct retro_game_info</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct RetroGameInfo
{
    public IntPtr Path, Data;
    public nuint Size;
    public IntPtr Meta;
}
