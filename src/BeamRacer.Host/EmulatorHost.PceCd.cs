using NesCore.Media;
using PceCore;

namespace NesEmu;

/// <summary>The PC Engine CD-ROM² / TurboGrafx-CD: a disc (a .cue with its tracks, a .chd, or a zip of either, read in place) on
/// the PC Engine core with BeamRacer's own System Card (<see cref="Pce.LoadCd"/>; there is no setting for an original card yet).
/// The Super System Card's RAM and the Arcade Card are always fitted (games for the 2.x card do not see them).</summary>
public sealed partial class EmulatorHost
{
    /// <summary>Starts a CD-ROM² game. Throws (<see cref="InvalidDataException"/> for a disc without a data track) with the running
    /// game untouched.</summary>
    void InstallPceCd(string path, string? ephemeralName = null)
    {
        var disc = CdImage.Open(path);
        bool? tg = PceTurboGrafxSetting;
        bool tap = PceMultitapSetting, six = PceSixButtonSetting;
        try
        {
            var identity = disc.Identity(); // what RetroAchievements and netplay identify the game by
            InstallCartCore(Pce, () =>
            {
                Pce.TurboGrafxOverride = tg;
                Pce.LoadCd(disc, Path.GetFileName(path));
                Pce.Multitap = tap;
                Array.Fill(Pce.SixButton, six);
            }, identity, ephemeralName == null ? path : null, null, ephemeralName, null);
            Pce.Cd!.Log = m => Notice?.Invoke(m);
        }
        catch
        {
            if (!ReferenceEquals(Pce.Cd?.Disc, disc)) disc.Dispose();
            throw;
        }
    }
}
