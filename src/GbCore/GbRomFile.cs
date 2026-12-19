using NesCore;
using NesCore.Systems;

namespace GbCore;

/// <summary>
/// A Game Boy game file as the hosts open it: the ROM taken out of a zip if needed, with an IPS/UPS/BPS patch applied (one given
/// explicitly, else one inside the zip or a same-named one next to the ROM), the way the NES loader treats its files.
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
        ArgumentNullException.ThrowIfNull(data);
        string origName = fileName;
        bool auto = patch == null;
        if (RomFiles.IsZip(data))
        {
            byte[]? zp; string? zpn;
            (data, fileName, zp, zpn) = RomFiles.ExtractRom(data, fileName, RomFiles.GameBoyExtensions);
            if (patch == null) (patch, patchName) = (zp, zpn);
        }
        if (patch == null && RomPatcher.FindSibling(fileName, origName) is { } sib)
        {
            try { (patch, patchName) = (File.ReadAllBytes(sib), Path.GetFileName(sib)); }
            catch (IOException) { } // an unreadable sibling patch is like none: the game runs unpatched
            catch (UnauthorizedAccessException) { }
        }
        string? patched = null, warn = null;
        if (patch != null)
        {
            try { data = RomPatcher.Apply(data, patch); patched = patchName ?? "patch"; }
            catch (InvalidDataException ex) when (auto) { warn = (patchName ?? "patch") + ": " + ex.Message; }
        }
        return new GbRomFile { Image = data, Name = fileName, PatchedWith = patched, PatchWarning = warn };
    }
}
