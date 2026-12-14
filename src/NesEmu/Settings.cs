using System.Text.Json;

namespace NesEmu;

public sealed class Settings
{
    public List<string> RecentFiles { get; set; } = new();
    public int Scale { get; set; } = 3;
    public bool IntegerScaling { get; set; } = true;
    public bool ShowFps { get; set; }
    /// <summary>Speed percent; 0 = unlimited.</summary>
    public int Speed { get; set; } = 100;
    /// <summary>Fast-forward speed percent (0 = unlimited).</summary>
    public int FastForwardSpeed { get; set; }
    /// <summary>Frameskip 0-9, -1 = auto.</summary>
    public int FrameSkip { get; set; }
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

    static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NesEmu");
    static string FilePath => Path.Combine(Dir, "settings.json");
    public static string SaveDir => Path.Combine(Dir, "saves");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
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
