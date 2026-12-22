using BeamRacer.Sdk;

namespace NesCore.Systems;

/// <summary>
/// Finds a plugin platform's BIOS file for a game, the way the apps find the GBA's: the file chosen in the platform's settings,
/// else one with the platform's file name next to the game, else in the BIOS folder. The settings' mode decides between it and
/// the core's built-in replacement (<see cref="PluginSettings.BiosMode"/>: auto, builtin, original, library). The library's copy
/// (<see cref="Firmware.FirmwareIndex"/>) is used by "library", and by "auto" when no file is found.
/// </summary>
public static class PluginBios
{
    /// <summary>The BIOS image to load with a game (null: the built-in replacement, or no BIOS). Throws
    /// <see cref="InvalidDataException"/> with a message when the settings ask for the original and none is usable.</summary>
    public static byte[]? For(PlatformEntry platform, ISettingsView settings, string? gamePath, string? biosFolder)
    {
        ArgumentNullException.ThrowIfNull(platform);
        ArgumentNullException.ThrowIfNull(settings);
        if (platform.Info?.Bios is not { Count: > 0 } list) return null;
        var spec = list[0];
        string mode = settings.Get(PluginSettings.BiosMode);
        if (mode == "builtin" && spec.HasBuiltIn) return null;
        var lib = FromLibrary(platform, spec);
        if (mode == "library")
            return lib ?? throw new InvalidDataException($"No {spec.Description} was found in the library folders.");
        foreach (var path in Candidates(spec, settings.Get(PluginSettings.BiosFile), gamePath, biosFolder))
        {
            var img = TryRead(spec, path);
            if (img != null) return img;
        }
        if (mode == "auto" && lib != null) return lib;
        if (mode == "original" || !spec.HasBuiltIn)
            throw new InvalidDataException($"{platform.Name} needs {spec.Description} ({spec.FileName}): choose it in Emulation > Platform settings > {platform.Name}, or put it next to the game.");
        return null;
    }

    /// <summary>The user's BIOS image with this CRC32 (a state or movie made with it), or null when it is not found.</summary>
    public static byte[]? WithCrc(PlatformEntry platform, uint crc, ISettingsView settings, string? gamePath, string? biosFolder)
    {
        ArgumentNullException.ThrowIfNull(platform);
        ArgumentNullException.ThrowIfNull(settings);
        if (platform.Info?.Bios is not { Count: > 0 } list) return null;
        foreach (var path in Candidates(list[0], settings.Get(PluginSettings.BiosFile), gamePath, biosFolder))
            if (TryRead(list[0], path) is { } img && RomPatcher.Crc32(img) == crc) return img;
        return Firmware.FirmwareCatalog.Platforms.FirstOrDefault(p => p.PluginId == platform.Id) is { } fp
            ? Firmware.FirmwareIndex.Current.WithCrc(fp.Key, crc) : null;
    }

    /// <summary>The library's image for the platform's BIOS (its firmware platform's first role, the NTSC / US variant first).</summary>
    static byte[]? FromLibrary(PlatformEntry platform, BiosSpec spec)
    {
        if (Firmware.FirmwareCatalog.Platforms.FirstOrDefault(p => p.PluginId == platform.Id) is not { } fp) return null;
        var img = Firmware.FirmwareIndex.Current.ReadPick(fp.Key, fp.Roles[0].Id, "U", "");
        return img != null && (spec.Size <= 0 || img.Length == spec.Size) ? img : null;
    }

    static IEnumerable<string> Candidates(BiosSpec spec, string chosen, string? gamePath, string? biosFolder)
    {
        if (!string.IsNullOrEmpty(chosen)) yield return chosen;
        if (gamePath != null && Path.GetDirectoryName(gamePath) is { Length: > 0 } dir) yield return Path.Combine(dir, spec.FileName);
        if (!string.IsNullOrEmpty(biosFolder)) yield return Path.Combine(biosFolder, spec.FileName);
    }

    static byte[]? TryRead(BiosSpec spec, string path)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || fi.Length > 16 << 20 || (spec.Size > 0 && fi.Length != spec.Size)) return null;
            return File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }
}
