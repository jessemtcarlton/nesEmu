using NesCore.Systems;
using Ps1Core;

namespace NesEmu;

public sealed partial class SystemMenusModel
{
    public const string PlayStationText = "&PlayStation";

    /// <summary>The PlayStation settings on the host and the BIOS finder (the chosen file is read where it is: never copied).</summary>
    static void ApplyPs1(Settings s, EmulatorHost h)
    {
        Ps1BiosFile.Chosen = s.Ps1Bios.Length > 0 ? s.Ps1Bios : null;
        h.Ps1FastBootSetting = s.Ps1FastBoot;
    }

    /// <summary>Settings &gt; PlayStation: the BIOS (the library's for the disc's region, or one file the user chose) and fast
    /// boot. A change re-inserts a running PlayStation game.</summary>
    public SettingsMenuItem PlayStation()
    {
        bool running = _host.RunningSystem == ConsoleSystem.PlayStation;
        void ChangedPs1(bool reload)
        {
            ApplyPs1(_settings, _host);
            Changed(reload && running);
        }
        var bios = new List<SettingsMenuItem>
        {
            LibraryChoice("&Automatic (the library's BIOS for the disc's region)", _settings.Ps1Bios.Length == 0, "ps1",
                () => { _settings.Ps1Bios = ""; ChangedPs1(true); }, "ps1-bios"),
            new SettingsMenuItem(_settings.Ps1Bios.Length > 0 ? "&This file: " + Path.GetFileName(_settings.Ps1Bios) : "&One file (choose it below)",
                _settings.Ps1Bios.Length > 0, _settings.Ps1Bios.Length > 0, null, Row: "ps1-bios"),
            SettingsMenuItem.Separator,
            new SettingsMenuItem("&Set the BIOS file…", Click: () => Run(() => LocatePs1Bios(null)), Row: "ps1-bios-set"),
        };
        return Menu(PlayStationText,
        [
            Menu("&BIOS", bios, "Sony's BIOS from your files: BeamRacer has none of its own. It is read where it is."),
            new SettingsMenuItem("&Fast boot (skip the BIOS intro)", _settings.Ps1FastBoot, true, () => { _settings.Ps1FastBoot = !_settings.Ps1FastBoot; ChangedPs1(true); },
                Tip: "The disc's program starts where the BIOS would show its intro. No BIOS code is changed.", Row: "ps1-fastboot"),
        ]);
    }

    /// <summary>Asks for a PlayStation BIOS file (512 KB) and uses it for every region from now on (the setting keeps its path; the
    /// file is not copied). <paramref name="why"/>: the reason it is asked for (no BIOS was found for a disc). True when one was set.</summary>
    public Task<bool> LocatePs1Bios(string? why) =>
        LocateFile(why == null ? null : why + "\n\nSelect a PlayStation BIOS file (for example SCPH1001.BIN) now?",
            "BeamRacer - PlayStation BIOS required", "Locate a PlayStation BIOS (512 KB)", Types("PlayStation BIOS", "*.bin", "*.rom"),
            file =>
            {
                var b = Ps1Bios.FromFile(file); // checks the size
                _settings.Ps1Bios = Path.GetFullPath(file);
                ApplyPs1(_settings, _host);
                _settings.Save();
                return $"PlayStation BIOS set: {Path.GetFileName(file)} ({b.Model}).";
            });
}
