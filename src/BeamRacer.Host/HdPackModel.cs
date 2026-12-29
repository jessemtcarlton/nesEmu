namespace NesEmu;

/// <summary>
/// View > HD pack (NES, Super NES, Game Boy / Color, GBA, Master System, Game Gear, Mega Drive, PC Engine), the same in the Windows app and the cross-platform app: use packs on or
/// off, a pack folder or .zip chosen for the running game (remembered by ROM name), forgetting it (back to the HdPacks folders),
/// the active pack's line, the HdPacks folder, and Record HD pack with its scale (Super NES and Game Boy). Each action saves the settings and says what happened (the status line).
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
    public static string Info(EmulatorHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (host.HdPack is { } hd) return $"Active: {Path.GetFileName(hd.Pack.Location.TrimEnd('\\', '/'))} ({hd.Scale}x, last frame {hd.LastRenderMs:0.0} ms)";
        if (host.HdTiles is { Pack: { } p } t) return $"Active: {Path.GetFileName(p.Location.TrimEnd('\\', '/'))} ({t.Scale}x, last frame {t.LastRenderMs:0.0} ms)";
        return "No HD pack active";
    }

    public const string RecordText = "&Record HD pack";
    public const string RecordTip = "Collect the tiles the game shows into a pack an artist can edit; stop to save it.";
    public const string ScaleText = "Recording &scale";
    public const string ScaleTip = "Size of each recorded tile in the pack's pictures: 8 pixels times the scale.";
    /// <summary>Scales Record HD pack offers (the PNG pages hold each tile at 8 x scale pixels).</summary>
    public static readonly int[] RecordScales = [1, 2, 3, 4];

    /// <summary>The systems whose games take HD packs (the menu is shown for them).</summary>
    public static readonly NesCore.Systems.ConsoleSystem[] Scope =
        [NesCore.Systems.ConsoleSystem.Nes, NesCore.Systems.ConsoleSystem.SuperNes, NesCore.Systems.ConsoleSystem.GameBoy, NesCore.Systems.ConsoleSystem.GameBoyColor,
         NesCore.Systems.ConsoleSystem.GameBoyAdvance, NesCore.Systems.ConsoleSystem.MasterSystem, NesCore.Systems.ConsoleSystem.GameGear,
         .. NesCore.Systems.SystemScope.MegaDrive, .. NesCore.Systems.SystemScope.PcEngine];

    /// <summary>The Record HD pack item's text: start, or stop with the tile count so far.</summary>
    public static string RecordLabel(EmulatorHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return host.HdRecordCount is { } n ? $"Stop &recording HD pack ({n} tiles)" : RecordText;
    }

    /// <summary>Starts or stops Record HD pack (the pack goes to the HdPacks folder); the status line.</summary>
    public static string ToggleRecord(EmulatorHost host, Settings settings)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(settings);
        if (host.RecordingHdPack) return EnsureFolder() is { } dir ? host.StopHdRecording(dir) : "The HdPacks folder cannot be made: " + Folder;
        return host.StartHdRecording(Math.Clamp(settings.HdRecordScale, 1, NesCore.HdPacks.HdTileRenderer.MaxScale));
    }

    /// <summary>Sets the recording scale (saved); the status line.</summary>
    public static string SetRecordScale(Settings settings, int scale)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.HdRecordScale = scale;
        settings.Save();
        return $"HD pack recordings at {scale}x";
    }

    /// <summary>The HdPacks folder, made if missing; null when it cannot be.</summary>
    public static string? EnsureFolder()
    {
        try { Directory.CreateDirectory(Folder); return Folder; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
