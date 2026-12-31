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
        Ps1BiosFile.UseBuiltIn = s.Ps1BuiltInBios;
        h.Ps1FastBootSetting = s.Ps1FastBoot;
        h.SetPs1Picture(Ps1Picture(s));
        h.Ps1Card2Setting = s.Ps1Card2;
        h.Ps1AnalogSetting = s.Ps1Analog;
        h.Ps1SharedCardsSetting = s.Ps1SharedCards;
        h.Ps1CardChoiceOf = game => s.Ps1CardChoices.TryGetValue(game, out var c) ? c : "";
        h.ApplyPs1Pads();
    }

    /// <summary>The picture enhancements of <paramref name="s"/> (Settings &gt; PlayStation).</summary>
    public static PictureOptions Ps1Picture(Settings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return new PictureOptions
        {
            PreciseGeometry = s.Ps1PreciseGeometry, PerspectiveCorrect = s.Ps1PerspectiveCorrect, SubpixelRaster = s.Ps1SubpixelRaster,
            Scale = Math.Clamp(s.Ps1Scale, 1, PictureOptions.MaxScale), TrueColour = s.Ps1TrueColour, Widescreen = s.Ps1Widescreen,
            TextureFilter = s.Ps1TextureFilter, Sharp2D = s.Ps1Sharp2D,
        };
    }

    /// <summary>The internal resolution's label (one name in every app).</summary>
    public const string Ps1ScaleText = "&Internal resolution";
    /// <summary>Settings &gt; PlayStation: the BIOS (yours: the library's for the disc's region, or one file the user chose; or
    /// BeamRacer's built-in one), fast boot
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
        void UseBuiltIn(bool on)
        {
            _settings.Ps1BuiltInBios = on;
            ChangedPs1(true);
        }
        var bios = new List<SettingsMenuItem>
        {
            new SettingsMenuItem("&Your BIOS file (recommended)", !_settings.Ps1BuiltInBios, true, () => UseBuiltIn(false), Row: "ps1-bios"),
            new SettingsMenuItem("&BeamRacer's built-in (no file needed; fewer games run)", _settings.Ps1BuiltInBios, true, () => UseBuiltIn(true), Row: "ps1-bios"),
            SettingsMenuItem.Separator,
            new SettingsMenuItem("&Set the BIOS file…" + (_settings.Ps1Bios.Length > 0 ? " (" + Path.GetFileName(_settings.Ps1Bios) + ")" : ""),
                Click: () => Run(() => LocatePs1Bios(null)), Row: "ps1-bios-set"),
            new SettingsMenuItem("&Use the library's BIOS (forget the file)", false, _settings.Ps1Bios.Length > 0,
                () => { _settings.Ps1Bios = ""; ChangedPs1(true); }, Row: "ps1-bios-forget"),
        };
        var scales = new List<SettingsMenuItem>();
        for (int k = 1; k <= PictureOptions.MaxScale; k++)
        {
            int scale = k;
            scales.Add(new SettingsMenuItem(scale == 1 ? "&1x (the console's resolution)" : $"&{scale}x", Math.Clamp(_settings.Ps1Scale, 1, PictureOptions.MaxScale) == scale, true,
                () => { _settings.Ps1Scale = scale; ChangedPs1(false); }, Row: "ps1-scale"));
        }
        return Menu(PlayStationText,
        [
            Menu("&BIOS", bios, "Sony's BIOS from your files (it is read where it is), or BeamRacer's own, which runs fewer games so far."),
            new SettingsMenuItem("&Fast boot (skip the BIOS intro)", _settings.Ps1FastBoot, true, () => { _settings.Ps1FastBoot = !_settings.Ps1FastBoot; ChangedPs1(true); },
                Tip: "The disc's program starts where the BIOS would show its intro. No BIOS code is changed.", Row: "ps1-fastboot"),
            new SettingsMenuItem("&Precise geometry (PGXP, less wobble)", _settings.Ps1PreciseGeometry, true,
                () => { _settings.Ps1PreciseGeometry = !_settings.Ps1PreciseGeometry; ChangedPs1(false); },
                Tip: "3D vertices keep the GTE's full precision and depth, so models wobble less.", Row: "ps1-precise"),
            new SettingsMenuItem("Perspective-correct &textures", _settings.Ps1PerspectiveCorrect, _settings.Ps1PreciseGeometry,
                () => { _settings.Ps1PerspectiveCorrect = !_settings.Ps1PerspectiveCorrect; ChangedPs1(false); },
                Tip: "Textures on 3D polygons follow their depth instead of warping (needs precise geometry).", Row: "ps1-perspective"),
            new SettingsMenuItem("&Subpixel rasterising", _settings.Ps1SubpixelRaster, _settings.Ps1PreciseGeometry,
                () => { _settings.Ps1SubpixelRaster = !_settings.Ps1SubpixelRaster; ChangedPs1(false); },
                Tip: "3D edges fall between pixels instead of snapping to them (needs precise geometry).", Row: "ps1-subpixel"),
            Menu(Ps1ScaleText + (_settings.Ps1Scale > 1 ? $": {Math.Min(_settings.Ps1Scale, PictureOptions.MaxScale)}x" : ""), scales,
                "Draws the picture at 2-8 times the console's resolution. Only the picture changes."),
            new SettingsMenuItem("True &colour (no dithering)", _settings.Ps1TrueColour, true,
                () => { _settings.Ps1TrueColour = !_settings.Ps1TrueColour; ChangedPs1(false); },
                Tip: "Keeps 24-bit colour and leaves out the dither; off keeps the console's 15-bit look.", Row: "ps1-truecolour"),
            new SettingsMenuItem("&Widescreen (16:9)", _settings.Ps1Widescreen, _settings.Ps1PreciseGeometry,
                () => { _settings.Ps1Widescreen = !_settings.Ps1Widescreen; ChangedPs1(false); },
                Tip: "Shows more at the sides of 3D games at 16:9; 2D is stretched (needs precise geometry).", Row: "ps1-widescreen"),
            new SettingsMenuItem("Texture fi&ltering (bilinear)", _settings.Ps1TextureFilter, true,
                () => { _settings.Ps1TextureFilter = !_settings.Ps1TextureFilter; ChangedPs1(false); },
                Tip: "Smooths textures by blending the nearest texels. Only the picture changes.", Row: "ps1-filter"),
            new SettingsMenuItem("&Keep 2D sharp", _settings.Ps1Sharp2D, _settings.Ps1TextureFilter,
                () => { _settings.Ps1Sharp2D = !_settings.Ps1Sharp2D; ChangedPs1(false); },
                Tip: "With texture filtering, sprites and 2D screens keep the console's sharp pixels.", Row: "ps1-sharp2d"),
            new SettingsMenuItem("Memory card in slot &2", _settings.Ps1Card2, true, () => { _settings.Ps1Card2 = !_settings.Ps1Card2; ChangedPs1(false); },
                Tip: "A second memory card. Its contents are kept with slot 1's in the game's save.", Row: "ps1-card2"),
            new SettingsMenuItem(Ps1CardChoice.SharedSettingText.Replace("shared", "&shared", StringComparison.Ordinal), _settings.Ps1SharedCards, true,
                () => { _settings.Ps1SharedCards = !_settings.Ps1SharedCards; ChangedPs1(false); },
                Tip: Ps1CardChoice.SharedSettingTip, Row: "ps1-shared-cards"),
            new SettingsMenuItem("Pads start in &analog mode (DualShock)", _settings.Ps1Analog, true, () => { _settings.Ps1Analog = !_settings.Ps1Analog; ChangedPs1(false); },
                Tip: "The pads start with their sticks on, as if Analog were pressed; Analog still toggles them.", Row: "ps1-analog"),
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
