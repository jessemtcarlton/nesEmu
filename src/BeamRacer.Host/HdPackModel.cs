namespace NesEmu;

/// <summary>
/// View > HD pack (NES), the same in the Windows app and the cross-platform app: use packs on or off, a pack folder or .zip
/// chosen for the running game (remembered by ROM name), forgetting it (back to the HdPacks folders), the active pack's line,
/// and the HdPacks folder. Each action saves the settings and says what happened (the status line).
/// </summary>
public static class HdPackModel
{
    public const string MenuText = "&HD pack";
    public const string UseText = "&Use HD pack";
    public const string UseTip = "HD packs in HdPacks\\<ROM name>\\ beside the app, the settings folder or the ROM.";
    public const string LoadText = "&Load HD pack for this game…";
    public const string LoadTip = "Choose a pack's hires.txt or .zip for this game; it is remembered.";
    public const string ForgetText = "&Forget chosen pack (use the HdPacks folder)";
    public const string FolderText = "Open HdPacks &folder";
    public const string PickTitle = "Choose an HD pack (its hires.txt, or a .zip)";
    public static readonly (string Name, string[] Patterns) PickType = ("HD pack (hires.txt, .zip)", ["hires.txt", "*.zip"]);

    /// <summary>The HdPacks folder in the settings folder.</summary>
    public static string Folder => Path.Combine(Settings.DataDir, "HdPacks");

    /// <summary>Hands the host the remembered packs and the use setting (at start).</summary>
    public static void Init(EmulatorHost host, Settings settings)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(settings);
        host.HdPackChoice = name => settings.HdPackPaths.TryGetValue(name, out var p) && (Directory.Exists(p) || File.Exists(p)) ? p : null;
        host.SetHdPacks(settings.UseHdPacks);
    }

    /// <summary>Turns packs on or off; the status line.</summary>
    public static string SetUse(EmulatorHost host, Settings settings, bool on)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(settings);
        settings.UseHdPacks = on;
        settings.Save();
        host.SetHdPacks(on);
        return host.HdPackStatus ?? "";
    }

    /// <summary>Remembers the pack picked for the running game (a hires.txt: its folder; a .zip: itself) and uses it; the status line.</summary>
    public static string Choose(EmulatorHost host, Settings settings, string picked)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(picked);
        if (host.RomPath == null) return "Open a game first";
        string path = picked.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? picked : Path.GetDirectoryName(picked) ?? picked;
        settings.HdPackPaths[host.RomName] = path;
        settings.UseHdPacks = true;
        settings.Save();
        host.SetHdPacks(true);
        return (host.HdPackStatus ?? "") + (host.HdPack?.Pack.Patches.Count > 0 ? " (reload the ROM to apply the pack's patch)" : "");
    }

    /// <summary>A pack is remembered for the running game.</summary>
    public static bool HasChoice(EmulatorHost host, Settings settings) => host.RomPath != null && settings.HdPackPaths.ContainsKey(host.RomName);

    /// <summary>Forgets the running game's chosen pack; the status line.</summary>
    public static string Forget(EmulatorHost host, Settings settings)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(settings);
        if (host.RomPath == null) return "";
        settings.HdPackPaths.Remove(host.RomName);
        settings.Save();
        host.SetHdPacks(settings.UseHdPacks);
        return host.HdPackStatus ?? "";
    }

    /// <summary>The active pack's line (greyed out in the menu).</summary>
    public static string Info(EmulatorHost host) =>
        host.HdPack is not { } hd ? "No HD pack active" : $"Active: {Path.GetFileName(hd.Pack.Location.TrimEnd('\\', '/'))} ({hd.Scale}x, last frame {hd.LastRenderMs:0.0} ms)";

    /// <summary>The HdPacks folder, made if missing; null when it cannot be.</summary>
    public static string? EnsureFolder()
    {
        try { Directory.CreateDirectory(Folder); return Folder; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
