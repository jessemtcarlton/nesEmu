using NesCore.Systems;
using SaturnCore;

namespace NesEmu;

public sealed partial class SystemMenusModel
{
    public const string SaturnText = "Sa&turn";

    /// <summary>The Saturn settings on the host and the BIOS finder (the chosen file is read where it is: never copied).</summary>
    static void ApplySaturn(Settings s, EmulatorHost h)
    {
        SaturnBiosFile.Chosen = s.SaturnBios.Length > 0 ? s.SaturnBios : null;
        h.SaturnRegionSetting = SaturnRegion.Of(s.SaturnRegion) == '?' ? "auto" : s.SaturnRegion;
        h.SaturnClockSetting = s.SaturnSetClock;
    }

    /// <summary>Settings &gt; Saturn: the BIOS (the library's for the disc's region, or one file the user chose), the region and
    /// the clock. A change restarts a running Saturn game (the console reads them at power on); its backup memory is kept.</summary>
    public SettingsMenuItem Saturn()
    {
        bool running = _host.RunningSystem == ConsoleSystem.Saturn;
        void ChangedSaturn()
        {
            ApplySaturn(_settings, _host);
            Changed(running);
        }
        var regions = new List<SettingsMenuItem>();
        string now = SaturnRegion.Of(_settings.SaturnRegion) == '?' ? "auto" : _settings.SaturnRegion;
        foreach (var (value, label) in SaturnRegion.Choices)
        {
            var v = value;
            regions.Add(new SettingsMenuItem("&" + label, now == v, true, () => { _settings.SaturnRegion = v; ChangedSaturn(); }, Row: "saturn-region"));
        }
        return Menu(SaturnText,
        [
            new SettingsMenuItem("&Set the BIOS file…" + (_settings.SaturnBios.Length > 0 ? " (" + Path.GetFileName(_settings.SaturnBios) + ")" : ""),
                Click: () => Run(() => LocateSaturnBios(null)), Tip: "One BIOS for every disc. Without one, the library's BIOS of the disc's region is used.", Row: "saturn-bios-set"),
            new SettingsMenuItem("&Use the library's BIOS (forget the file)", false, _settings.SaturnBios.Length > 0,
                () => { _settings.SaturnBios = ""; ChangedSaturn(); }, Tip: "The BIOS of each disc's region, from the library folders or beside the disc.", Row: "saturn-bios-forget"),
            Menu("&Region", regions, "The console's region. Automatic takes the disc's; Europe runs at 50 Hz."),
            new SettingsMenuItem("Set the &clock at power on", _settings.SaturnSetClock, true, () => { _settings.SaturnSetClock = !_settings.SaturnSetClock; ChangedSaturn(); },
                Tip: "The clock starts at your computer's time; off, the BIOS asks for the date and time.", Row: "saturn-clock"),
        ]);
    }

    /// <summary>Asks for a Saturn BIOS file (512 KB) and uses it for every disc from now on (the setting keeps its path; the file
    /// is not copied). <paramref name="why"/>: the reason it is asked for (no BIOS was found for a disc). True when one was set.</summary>
    public Task<bool> LocateSaturnBios(string? why) =>
        LocateFile(why == null ? null : why + "\n\nSelect a Saturn BIOS file (for example sega_101.bin or mpr-17933.bin) now?",
            "BeamRacer - Saturn BIOS required", "Locate a Saturn BIOS (512 KB)", Types("Saturn BIOS", "*.bin", "*.rom"),
            file =>
            {
                var b = SaturnBios.FromFile(file); // checks the size
                _settings.SaturnBios = Path.GetFullPath(file);
                ApplySaturn(_settings, _host);
                _settings.Save();
                return $"Saturn BIOS set: {Path.GetFileName(file)} ({b.Model ?? "an image BeamRacer does not know"}).";
            });
}
