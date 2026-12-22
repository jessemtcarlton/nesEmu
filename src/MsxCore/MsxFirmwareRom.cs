using NesCore;

namespace MsxCore;

/// <summary>
/// A ROM of BeamRacer's firmware (the BIOS, the SUB-ROM, the disk ROM): a <see cref="MsxRom"/> whose routine entries run C#
/// (<see cref="RunTrap"/>) when the CPU is about to execute them. With the user's original ROM in its place the traps are off
/// and the image is the original.
/// </summary>
public class MsxFirmwareRom : MsxRom
{
    [NonState] readonly Action?[]? _traps;
    /// <summary>False while the user's original ROM is in this place (no routines run in C#).</summary>
    [NonState] public bool TrapsOn = true;

    public MsxFirmwareRom(byte[] image, int baseAddress, Action?[]? traps) : base(image, baseAddress) => _traps = traps;

    /// <summary>This ROM has routines in C# and they are on.</summary>
    public bool HasTraps => _traps != null && TrapsOn;

    /// <summary>Runs the routine whose entry is <paramref name="pc"/>; false when there is none.</summary>
    public bool RunTrap(ushort pc)
    {
        int i = pc - Base;
        if (_traps == null || !TrapsOn || (uint)i >= (uint)_traps.Length || _traps[i] is not { } t) return false;
        t();
        return true;
    }
}
