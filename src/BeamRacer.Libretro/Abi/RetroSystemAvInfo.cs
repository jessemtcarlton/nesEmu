using System.Runtime.InteropServices;

namespace BeamRacer.Libretro.Abi;

/// <summary><c>struct retro_system_av_info</c> (geometry, then timing: frames per second and sample rate).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct RetroSystemAvInfo
{
    public RetroGameGeometry Geometry;
    public double Fps, SampleRate;
}
