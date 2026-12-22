using AtariCore;
using NesCore.Systems;

namespace NesAndroid;

/// <summary>The Atari 400/800/XL/XE computers (AtariCore Atari8): the machines' settings.</summary>
public sealed partial class EmulatorHost
{
    /// <summary>The model for the next Atari computer game.</summary>
    public Atari8Model A8ModelSetting = Atari8Model.Xl;
    /// <summary>Video standard: null = by the file's name.</summary>
    public bool? A8PalSetting;
    /// <summary>Use the user's original OS (and BASIC) when imported; else BeamRacer's own OS.</summary>
    public bool A8PreferOriginal = true;
    /// <summary>The user's original ROMs, or null.</summary>
    public Func<Atari8Roms?>? A8Roms;

    /// <summary>The running Atari computer, or null.</summary>
    public Atari8? A8 => _core as Atari8;

    Atari8 MakeA8(string name)
    {
        var m = new Atari8(A8ModelSetting, A8PalSetting ?? Atari8Content.IsPalName(name));
        var roms = A8Roms?.Invoke();
        try { m.SetOriginals(roms?.OsFor(m.Model), roms?.Basic); }
        catch (InvalidDataException) { }
        m.PreferOriginal = A8PreferOriginal;
        return m;
    }
}
