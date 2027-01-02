namespace NesCore.Systems;

/// <summary>
/// A cartridge game file as the hosts open it for the cores other than the NES (Game Boy, Super NES, Game Boy Advance): the ROM
/// taken out of a zip if needed, with an IPS/UPS/BPS patch applied (one given explicitly, else one inside the zip or a same-named
/// one next to the ROM), the way the NES loader treats its files.
/// </summary>
public sealed class RomImage
{
    /// <summary>The ROM image as the cartridge holds it (what RetroAchievements hashes).</summary>
    public required byte[] Image { get; init; }
    /// <summary>The ROM's name (inside a zip: the entry's name in the zip's folder).</summary>
    public required string Name { get; init; }
    /// <summary>Name of the patch that was applied, or null.</summary>
    public string? PatchedWith { get; init; }
    /// <summary>Why an automatically found patch was not applied, or null.</summary>
    public string? PatchWarning { get; init; }

    /// <summary>The status-bar line about the patch (applied, or why not), or null.</summary>
    public string? PatchStatus => PatchedWith != null ? "Patched with " + PatchedWith : PatchWarning != null ? "Patch not applied: " + PatchWarning : null;

    /// <summary>Reads a game from file bytes; <paramref name="extensions"/> pick the ROM entry of a zip. An explicit
    /// <paramref name="patch"/> that does not fit throws <see cref="InvalidDataException"/>; an automatic one that does not fit is
    /// skipped with <see cref="PatchWarning"/>. <paramref name="stripCopierHeader"/> (Super NES): a 512-byte copier header (file
    /// size 512 more than a multiple of 1 KiB) is removed after patching, so <see cref="Image"/> is the cartridge's ROM whatever
    /// the dump; a patch is applied to the file as it is (patches for headered dumps count the header), and one that does not
    /// fit it (a BPS / UPS checksum) is tried on the ROM without the header.</summary>
    public static RomImage Read(byte[] data, string fileName, IReadOnlyList<string> extensions, byte[]? patch = null, string? patchName = null,
        bool stripCopierHeader = false)
    {
        ArgumentNullException.ThrowIfNull(data);
        string origName = fileName;
        bool auto = patch == null;
        if (RomFiles.IsArchive(data))
        {
            byte[]? zp; string? zpn;
            (data, fileName, zp, zpn) = RomFiles.ExtractRom(data, fileName, extensions);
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
            try { data = Prepare(data, patch, stripCopierHeader); patched = patchName ?? "patch"; }
            catch (InvalidDataException ex) when (auto) { warn = (patchName ?? "patch") + ": " + ex.Message; }
        }
        if (stripCopierHeader && HasCopierHeader(data)) data = data[CopierHeaderSize..];
        return new RomImage { Image = data, Name = fileName, PatchedWith = patched, PatchWarning = warn };
    }

    /// <summary>Size of a Super NES copier header.</summary>
    public const int CopierHeaderSize = 0x200;

    /// <summary>A Super NES dump with a copier header (its size is 512 bytes past a multiple of 1 KiB).</summary>
    public static bool HasCopierHeader(ReadOnlySpan<byte> data) => (data.Length & 0x3FF) == CopierHeaderSize;

    /// <summary>The image a core runs from a ROM file's bytes (not a zip) and a patch, as <see cref="Read"/> makes it: the patch
    /// applied to the file as it is (for a headered Super NES dump, retried without the header when it does not fit), then with
    /// <paramref name="stripCopierHeader"/> the copier header removed. <paramref name="maxImage"/> caps the result (a patch that
    /// declares more throws <see cref="InvalidDataException"/>). Netplay rebuilds the host's image with it.</summary>
    public static byte[] Prepare(byte[] data, byte[]? patch, bool stripCopierHeader, int maxImage = RomPatcher.DefaultMaxOutput)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (patch != null)
        {
            int max = stripCopierHeader && HasCopierHeader(data) && maxImage <= int.MaxValue - CopierHeaderSize ? maxImage + CopierHeaderSize : maxImage;
            try { data = RomPatcher.Apply(data, patch, max); }
            catch (InvalidDataException) when (stripCopierHeader && HasCopierHeader(data))
            {
                data = RomPatcher.Apply(data[CopierHeaderSize..], patch, maxImage); // made for the ROM without the header
            }
        }
        return stripCopierHeader && HasCopierHeader(data) ? data[CopierHeaderSize..] : data;
    }
}
