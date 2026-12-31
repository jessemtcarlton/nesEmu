using NesCore.MemoryCards;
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
        h.Ps1Card2Setting = s.Ps1Card2;
        h.Ps1AnalogSetting = s.Ps1Analog;
        h.Ps1SharedCardsSetting = s.Ps1SharedCards;
        h.Ps1CardChoiceOf = game => s.Ps1CardChoices.TryGetValue(game, out var c) ? c : "";
        h.ApplyPs1Pads();
        h.SetPs1Enhancements(s.Ps1PreciseGeometry, s.Ps1PerspectiveCorrect, s.Ps1SubpixelRaster);
    }

    /// <summary>Settings &gt; PlayStation: the BIOS (the library's for the disc's region, or one file the user chose), fast boot
    /// (a change re-inserts a running PlayStation game), the slot 2 card, the analog start, the picture enhancements and the
    /// sound interpolation (applied at once).</summary>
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
            new SettingsMenuItem("&Set the BIOS file…" + (_settings.Ps1Bios.Length > 0 ? " (" + Path.GetFileName(_settings.Ps1Bios) + ")" : ""),
                Click: () => Run(() => LocatePs1Bios(null)), Row: "ps1-bios-set"),
            new SettingsMenuItem("&Use the library's BIOS (forget the file)", false, _settings.Ps1Bios.Length > 0,
                () => { _settings.Ps1Bios = ""; ChangedPs1(true); }, Row: "ps1-bios-forget"),
        };
        return Menu(PlayStationText,
        [
            Menu("&BIOS", bios, "Sony's BIOS from your files: BeamRacer has none of its own. It is read where it is."),
            new SettingsMenuItem("&Fast boot (skip the BIOS intro)", _settings.Ps1FastBoot, true, () => { _settings.Ps1FastBoot = !_settings.Ps1FastBoot; ChangedPs1(true); },
                Tip: "The disc's program starts where the BIOS would show its intro. No BIOS code is changed.", Row: "ps1-fastboot"),
            new SettingsMenuItem("Memory card in slot &2", _settings.Ps1Card2, true, () => { _settings.Ps1Card2 = !_settings.Ps1Card2; ChangedPs1(false); },
                Tip: "A second memory card. Its contents are kept with slot 1's in the game's save.", Row: "ps1-card2"),
            new SettingsMenuItem(Ps1CardChoice.SharedSettingText.Replace("shared", "&shared", StringComparison.Ordinal), _settings.Ps1SharedCards, true,
                () => { _settings.Ps1SharedCards = !_settings.Ps1SharedCards; ChangedPs1(false); },
                Tip: Ps1CardChoice.SharedSettingTip, Row: "ps1-shared-cards"),
            new SettingsMenuItem("Pads start in &analog mode (DualShock)", _settings.Ps1Analog, true, () => { _settings.Ps1Analog = !_settings.Ps1Analog; ChangedPs1(false); },
                Tip: "The pads start with their sticks on, as if Analog were pressed; Analog still toggles them.", Row: "ps1-analog"),
            new SettingsMenuItem("&Precise geometry (PGXP, less wobble)", _settings.Ps1PreciseGeometry, true,
                () => { _settings.Ps1PreciseGeometry = !_settings.Ps1PreciseGeometry; ChangedPs1(false); },
                Tip: "3D vertices keep the GTE's full precision and depth, so models wobble less.", Row: "ps1-precise"),
            new SettingsMenuItem("Perspective-correct &textures", _settings.Ps1PerspectiveCorrect, _settings.Ps1PreciseGeometry,
                () => { _settings.Ps1PerspectiveCorrect = !_settings.Ps1PerspectiveCorrect; ChangedPs1(false); },
                Tip: "Textures on 3D polygons follow their depth instead of warping (needs precise geometry).", Row: "ps1-perspective"),
            new SettingsMenuItem("&Subpixel rasterising", _settings.Ps1SubpixelRaster, _settings.Ps1PreciseGeometry,
                () => { _settings.Ps1SubpixelRaster = !_settings.Ps1SubpixelRaster; ChangedPs1(false); },
                Tip: "3D edges fall between pixels instead of snapping to them (needs precise geometry).", Row: "ps1-subpixel"),
            InterpolationMenu(() => _settings.Ps1Interpolation, v => _settings.Ps1Interpolation = v, "ps1-interp"),
            PortsMenu(ConsoleSystem.PlayStation),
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
