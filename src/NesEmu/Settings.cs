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
    /// <summary>Speed percent; 0 = unlimited.</summary>
    public int Speed { get; set; } = 100;
    /// <summary>Fast-forward speed percent (0 = unlimited).</summary>
    public int FastForwardSpeed { get; set; }
    /// <summary>Frameskip 0-9, -1 = auto.</summary>
    public int FrameSkip { get; set; }
    /// <summary>Zapper port: 0 = off, 1 or 2.</summary>
    public int ZapperPort { get; set; }
    /// <summary>Rewind (hold Backspace) enabled.</summary>
    public bool RewindEnabled { get; set; } = true;
    /// <summary>Draw more than 8 sprites per scanline (reduces flicker; flags/timing unchanged).</summary>
    public bool RemoveSpriteLimit { get; set; }

    /// <summary>Palette id (see NesCore.Palettes), custom .pal path and NTSC generator parameters.</summary>
    public int PaletteId { get; set; }
    public string PaletteFile { get; set; } = "";
    public double NtscHue { get; set; }
    public double NtscSaturation { get; set; } = 1;
    public double NtscBrightness { get; set; }
    public double NtscContrast { get; set; } = 1;
    public double NtscGamma { get; set; } = 1;

    static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NesEmu");
    static string FilePath => Path.Combine(Dir, "settings.json");
    public static string ScreenshotDir => Path.Combine(Dir, "Screenshots");
    public static string SaveDir => Path.Combine(Dir, "saves");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                { var st = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings(); st.Display ??= new(); st.Display.Normalize(); return st; }
        }
        catch { }
        return new Settings();
    }

    public void Save()
    {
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
