using NesCore.Media;
using SaturnCore;

namespace NesAndroid;

/// <summary>The Saturn on Android: a disc of <see cref="DiscSource"/> read in place through its document provider (the other
/// discs of a set in the Media menu), on the user's BIOS for the disc's region (the library's, or one imported in Settings &gt;
/// Saturn), with the region and the clock of Settings &gt; Saturn.</summary>
public sealed partial class EmulatorHost
{
    /// <summary>Settings &gt; Saturn: the region ("auto" the disc's, "jp", "us", "eu": <see cref="SaturnRegion.Choices"/>) and the
    /// clock set to the phone's time at power on. Both apply at the next start of a game.</summary>
    public volatile string SaturnRegionSetting = "auto";
    public volatile bool SaturnClockSetting = true;

    /// <summary>A Saturn game is running.</summary>
    public bool SaturnActive => _core is Saturn;

    /// <summary>Opens the discs of <see cref="DiscSource"/>: their identity and the load. Throws with nothing changed (the discs
    /// closed) when one cannot be read; the load throws <see cref="InvalidDataException"/> without a BIOS.</summary>
    (byte[] Identity, Action Load) PrepareSaturnDisc(out Saturn core)
    {
        var src = DiscSource ?? throw new InvalidDataException("A Saturn disc must be opened from its folder (the cue sheet and its track files): open it from the library.");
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
        char region = SaturnRegion.For(SaturnRegionSetting, discs[first]);
        var sat = new Saturn
        {
            AreaCode = SaturnRegion.AreaCode(region),
            BiosProvider = () => SaturnBiosFile.Find(region),
            ClockAtPowerOn = SaturnClockSetting ? DateTime.Now : null,
        };
        core = sat;
        var identity = discs[0].Identity();
        return (identity, () =>
        {
            try { sat.LoadDiscs(discs, names, first); }
            catch
            {
                if (sat.Discs.Count == 0 || !ReferenceEquals(sat.Discs[0], discs[0])) foreach (var d in discs) d.Dispose();
                throw;
            }
        });
    }
}
