using NesCore.Media;

namespace NesAndroid;

/// <summary>The PC Engine CD-ROM² on Android: the disc of <see cref="DiscSource"/> (a .cue and its track files, a .chd, or a zip of
/// either) read in place through its document provider, on the PC Engine core with BeamRacer's own System Card.</summary>
public sealed partial class EmulatorHost
{
    /// <summary>Opens the disc of <see cref="DiscSource"/>: its identity (netplay and RetroAchievements) and the load onto the PC
    /// Engine core. Throws with nothing changed (the disc closed) when it cannot be read.</summary>
    (byte[] Identity, Action Load) PreparePceDisc(string displayName)
    {
        var src = DiscSource ?? throw new InvalidDataException("A PC Engine CD-ROM disc must be opened from its folder (the cue sheet and its track files, or its zip): open it from the library.");
        var (name, open) = src.Discs[Math.Clamp(src.First, 0, src.Discs.Count - 1)];
        var disc = CdImage.Open(name, open);
        byte[] identity;
        try { identity = disc.Identity(); }
        catch { disc.Dispose(); throw; }
        bool? tg = PceTurboGrafxSetting;
        bool tap = PceMultitapSetting, six = PceSixButtonSetting;
        return (identity, () =>
        {
            try
            {
                Pce.TurboGrafxOverride = tg;
                Pce.LoadCd(disc, displayName);
                Pce.Multitap = tap;
                Array.Fill(Pce.SixButton, six);
                Pce.Cd!.Log = m => Notice?.Invoke(m);
            }
            catch
            {
                if (!ReferenceEquals(Pce.Cd?.Disc, disc)) disc.Dispose();
                throw;
            }
        });
    }
}
