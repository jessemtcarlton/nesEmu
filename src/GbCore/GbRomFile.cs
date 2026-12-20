using NesCore.Systems;

namespace GbCore;

/// <summary>
/// A Game Boy game file as the hosts open it: the ROM taken out of a zip if needed, with an IPS/UPS/BPS patch applied (one given
/// explicitly, else one inside the zip or a same-named one next to the ROM), the way the NES loader treats its files
/// (<see cref="RomImage"/>, shared with the other cartridge consoles).
/// </summary>
public sealed class GbRomFile
{
    /// <summary>The ROM image as the cartridge holds it (what RetroAchievements hashes).</summary>
    public required byte[] Image { get; init; }
    /// <summary>The ROM's name (inside a zip: the entry's name in the zip's folder).</summary>
    public required string Name { get; init; }
    /// <summary>Name of the patch that was applied, or null.</summary>
    public string? PatchedWith { get; init; }
    /// <summary>Why an automatically found patch was not applied, or null.</summary>
    public string? PatchWarning { get; init; }

    /// <summary>Reads a game from file bytes. An explicit <paramref name="patch"/> that does not fit throws
    /// <see cref="InvalidDataException"/>; an automatic one that does not fit is skipped with <see cref="PatchWarning"/>.</summary>
    public static GbRomFile Read(byte[] data, string fileName, byte[]? patch = null, string? patchName = null)
    {
        var r = RomImage.Read(data, fileName, RomFiles.GameBoyExtensions, patch, patchName);
        return new GbRomFile { Image = r.Image, Name = r.Name, PatchedWith = r.PatchedWith, PatchWarning = r.PatchWarning };
    }
}
