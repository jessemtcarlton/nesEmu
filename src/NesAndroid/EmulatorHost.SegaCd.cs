using MdCore;
using NesCore.Media;

namespace NesAndroid;

/// <summary>The Sega CD on Android: a disc is read in place through its document provider (the activity hands over how to open
/// the cue sheet's track files, and the other discs of a multi-disc game), never copied into memory.</summary>
public sealed partial class EmulatorHost
{
    /// <summary>The RAM cartridge for the next disc, in KB (0 = none).</summary>
    public int McdCartRamSetting;

    /// <summary>The discs of the next Sega CD game, set by the activity before <see cref="LoadRom"/>: each disc's file name and
    /// how to open a file beside it (the cue sheet itself, its track files; seekable streams), in disc order, and the index of
    /// the one opened. Kept while the game runs (a reload of the console settings reopens them).</summary>
    public (IReadOnlyList<(string Name, Func<string, Stream> Open)> Discs, int First)? DiscSource;

    /// <summary>Opens the discs of <see cref="DiscSource"/> (or the one named <paramref name="displayName"/>), and the load of them
    /// on the Mega Drive core. Throws with nothing changed (the opened discs closed) when a disc cannot be read.</summary>
    (byte[] Identity, Action Load) PrepareDiscs(string displayName)
    {
        var src = DiscSource ?? throw new InvalidDataException("A Sega CD disc must be opened from its folder (the cue sheet and its track files): open it from the library.");
        var discs = new List<CdImage>();
        var names = new List<(string, string)>();
        try
        {
            foreach (var (name, open) in src.Discs)
            {
                discs.Add(CdImage.Open(name, open));
                names.Add((MediaSet.DisplayName(name), name));
            }
        }
        catch { foreach (var d in discs) d.Dispose(); throw; }
        int first = Math.Clamp(src.First, 0, discs.Count - 1);
        var region = MdRegionSetting;
        bool six = MdSixButtonSetting;
        int cartKb = McdCartRamSetting;
        var identity = discs[0].Identity();
        return (identity, () =>
        {
            try
            {
                Md.RegionOverride = region; Md.LowPass = MdLowPassSetting; Md.Ym.Ladder = MdLadderSetting;
                Md.McdBiosOverride = null; // by the BIOS setting (McdBiosFile.Mode)
                Md.McdCartRamSize = Math.Clamp(cartKb, 0, 512) * 1024;
                Md.LoadDiscs(discs, names, first, displayName);
                Md.SixButton[0] = Md.SixButton[1] = six;
            }
            catch
            {
                if (!ReferenceEquals(Md.Mcd is { Discs.Count: > 0 } running ? running.Discs[0] : null, discs[0])) foreach (var d in discs) d.Dispose();
                throw;
            }
        });
    }

    /// <summary>The running Sega CD, or null.</summary>
    public MegaCd? Mcd => ReferenceEquals(_core, Md) ? Md.Mcd : null;
}
