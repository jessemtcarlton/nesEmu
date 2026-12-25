using NesCore;

namespace SnesCore;

/// <summary>The MSU-1 add-on chip of the game in the console (<see cref="SnesMsu1"/>): present when the host gives the game's
/// files (<see cref="MsuMedia"/>) and the game has a "&lt;base&gt;.msu" beside it. Its registers are saved with the console.</summary>
public sealed partial class Snes
{
    /// <summary>The MSU-1 chip of the loaded game, or null for a game without one.</summary>
    [StateNullable] public SnesMsu1? Msu;

    /// <summary>The files beside the next game (the host's choice, read by <see cref="Load"/>): null for a game without them.</summary>
    [NonState] public SnesMsuMedia? MsuMedia;

    /// <summary>Drops the MSU-1 chip of the previous game (a game that is not loaded, or an add-on game, has none).</summary>
    void ClearMsu()
    {
        Msu?.Dispose();
        Msu = null;
        Apu.Msu = null;
    }

    /// <summary>Attaches the MSU-1 chip of the game being loaded, when its files are there.</summary>
    void AttachMsu()
    {
        ClearMsu();
        if (MsuMedia == null) return;
        Msu = SnesMsu1.Open(MsuMedia);
        Apu.Msu = Msu;
    }
}
