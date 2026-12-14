using System.Text.Json;
using NesCore.Display;

namespace NesEmu;

public sealed class Settings
{
    public List<string> RecentFiles { get; set; } = new();
    public int Scale { get; set; } = 3;
    public DisplayOptions Display { get; set; } = new();
    /// <summary>Legacy key, kept so old settings files load; forwards to Display.</summary>
    public bool IntegerScaling { get => Display.IntegerScaling; set => Display.IntegerScaling = value; }
    public bool ShowFps { get; set; }
    /// <summary>Game view renderer: "D3D11" (GPU shaders, vsync-locked pacing; falls back to GDI if unavailable) or "GDI".</summary>
    public string Renderer { get; set; } = "D3D11";
    /// <summary>EmulatorHost.SyncMode: 0 = auto (lock to the display + dynamic rate control), 1 = timer, 2 = VRR (G-Sync / FreeSync).</summary>
    public int SyncMode { get; set; }
    /// <summary>Speed percent; 0 = unlimited.</summary>
    public int Speed { get; set; } = 100;
    /// <summary>Fast-forward speed percent (0 = unlimited).</summary>
    public int FastForwardSpeed { get; set; }
    /// <summary>Keep the original pitch (time-stretched audio) at fast-forward / slow motion; off = muted.</summary>
    public bool PitchCorrectAudio { get; set; } = true;
    /// <summary>Frameskip 0-9, -1 = auto.</summary>
    public int FrameSkip { get; set; }
    /// <summary>Run-ahead frames 0-4 (input-lag reduction). Default 1: nearly every NES game polls input at least one frame
    /// before it shows the result, so 1 removes a frame of lag with no visible artefacts, at ~2x emulation CPU (tiny on a desktop).</summary>
    public int RunAhead { get; set; } = 1;
    /// <summary>Legacy (old settings files): Zapper port 0 = off, 1 or 2. Migrated to Port1/Port2 on load.</summary>
    public int ZapperPort { get; set; }
    /// <summary>NesCore.PortDevice per port (0 = controller, 1 = Zapper, 2 = Arkanoid, 3/4 = Power Pad side A/B).</summary>
    public int Port1 { get; set; }
    public int Port2 { get; set; }
    /// <summary>NesCore.ExpansionDevice (0 = none, 1 = Famicom 4-player, 2 = Arkanoid Famicom).</summary>
    public int Expansion { get; set; }
    public bool FourScore { get; set; }
    /// <summary>Pick the devices from the ROM header / known-title list when a ROM is loaded.</summary>
    public bool AutoDevices { get; set; } = true;
    /// <summary>Turbo presses per second: 30, 20, 15 or 10.</summary>
    public int TurboRate { get; set; } = 15;
    /// <summary>Rewind (hold Backspace) enabled.</summary>
    public bool RewindEnabled { get; set; } = true;
    /// <summary>Draw more than 8 sprites per scanline (reduces flicker; flags/timing unchanged).</summary>
    public bool RemoveSpriteLimit { get; set; }

    /// <summary>Lua scripting: recent script files, auto-reload on change, burn the overlay into screenshots.</summary>
    public List<string> LuaRecent { get; set; } = new();
    public bool LuaAutoReload { get; set; } = true;
    public bool LuaScreenshotOverlay { get; set; } = true;

    /// <summary>Palette id (see NesCore.Palettes), custom .pal path and NTSC generator parameters.</summary>
    public int PaletteId { get; set; }
    public string PaletteFile { get; set; } = "";
    public double NtscHue { get; set; }
    public double NtscSaturation { get; set; } = 1;
    public double NtscBrightness { get; set; }
    public double NtscContrast { get; set; } = 1;
    public double NtscGamma { get; set; } = 1;

    /// <summary>Game library window (folder, favourites, play history, layout), see LibraryForm.</summary>
    public LibrarySettings Library { get; set; } = new();
    /// <summary>Test runs (--selftest): never write settings.json.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool NoSave { get; set; }

    /// <summary>Portable mode: a "portable.txt" next to the exe keeps settings, saves and screenshots in a UserData folder
    /// beside it (the portable zip ships with that file); otherwise %AppData%\NesEmu.</summary>
    public static bool Portable { get; } = File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.txt"));
    /// <summary>Test runs (--selftest, --pacing) redirect all user data here so they never touch the real saves.</summary>
    public static string? TestDir { get; set; }
    static string Dir => TestDir ?? (Portable
        ? Path.Combine(AppContext.BaseDirectory, "UserData")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NesEmu"));
    static string FilePath => Path.Combine(Dir, "settings.json");
    public static string ScreenshotDir => Path.Combine(Dir, "Screenshots");
    public static string SaveDir => Path.Combine(Dir, "saves");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                { var st = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings(); st.Display ??= new(); st.Display.Normalize(); st.Library ??= new(); return st; }
        }
        catch { }
        return new Settings();
    }

    public void Save()
    {
        if (NoSave) return;
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    public void AddRecent(string path)
    {
        RecentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        RecentFiles.Insert(0, path);
        if (RecentFiles.Count > 10) RecentFiles.RemoveRange(10, RecentFiles.Count - 10);
    }
}
