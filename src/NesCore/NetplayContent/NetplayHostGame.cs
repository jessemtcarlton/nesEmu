using NesCore.Library;
using NesCore.Systems;

namespace NesCore.NetplayContent;

/// <summary>
/// The host's side of a netplay game: the <see cref="Offer"/> it announces, the patch bytes it sends on request and the image it
/// sends when the user allowed that. Built from the file the host opened the way the loaders read it (zip entry, explicit patch,
/// else a patch inside the zip, else a same-named one next to the ROM), and checked against the image actually running: when the
/// running image is not "file + patch" (a patch from an HD pack, a file changed on disk since), the running image itself is the
/// announced game and no patch is sent.
/// </summary>
public sealed class NetplayHostGame
{
    public required NetplayGameOffer Offer { get; init; }
    /// <summary>The patch the host plays with (sent on request), or null.</summary>
    public byte[]? Patch { get; init; }
    /// <summary>The image the host runs (sent on request when <see cref="NetplayGameOffer.RomOffered"/>).</summary>
    public required byte[] Image { get; init; }

    /// <summary>Builds the host's game. <paramref name="fileBytes"/> / <paramref name="filePath"/>: the file as opened (null bytes =
    /// unknown, the running image is announced as it is); <paramref name="patch"/>: an explicitly applied patch; <paramref name="dat"/>:
    /// names from No-Intro DATs (null = from the file name); <paramref name="offerRom"/>: the host user confirmed for this session that
    /// they may share the file (only sizes within <see cref="NetplayGameOffer.MaxRomBytes"/> are offered).</summary>
    public static NetplayHostGame Create(ConsoleSystem system, uint coreCrc, byte[] image, byte[]? fileBytes, string filePath,
        byte[]? patch = null, string? patchName = null, NoIntroDat? dat = null, bool offerRom = false)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(filePath);
        byte[] imageSha = GameContent.Sha256(image);
        byte[] baseRaw = image;
        byte[]? usedPatch = null; string? usedPatchName = null;
        string name = Path.GetFileName(filePath);
        if (fileBytes != null)
        {
            try
            {
                var (raw, inner, zp, zpn) = GameContent.Unpack(fileBytes, filePath, system);
                name = Path.GetFileName(inner);
                if (patch == null && zp != null) (patch, patchName) = (zp, zpn);
                if (patch == null && Path.IsPathRooted(filePath) && RomPatcher.FindSibling(inner, filePath) is { } sib && new FileInfo(sib).Length <= NetplayGameOffer.MaxPatchBytes)
                    (patch, patchName) = (File.ReadAllBytes(sib), Path.GetFileName(sib));
                bool snes = system == ConsoleSystem.SuperNes; // the Super NES runs its ROM without a copier header (RomImage)
                if (patch != null && patch.Length <= NetplayGameOffer.MaxPatchBytes && Patched(raw, patch, snes) is { } pi && GameContent.Sha256(pi).AsSpan().SequenceEqual(imageSha))
                { baseRaw = raw; usedPatch = patch; usedPatchName = patchName ?? "patch" + new NetplayPatchInfo { Format = NetplayPatchInfo.FormatOf(patch) }.Extension; }
                else if (GameContent.Sha256(RomImage.Prepare(raw, null, snes)).AsSpan().SequenceEqual(imageSha)) baseRaw = raw;
            }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException) { } // the running image is the game
        }
        int pre = Math.Min(GameContent.PrefixLength(baseRaw, system), NetplayGameOffer.MaxPrefixBytes);
        var content = baseRaw.AsSpan(pre);
        var offer = new NetplayGameOffer
        {
            System = system, CoreCrc = coreCrc,
            ContentSize = content.Length, ContentCrc32 = RomPatcher.Crc32(content), ContentSha256 = GameContent.Sha256(content),
            Prefix = baseRaw.AsSpan(0, pre).ToArray(),
            ImageSize = image.Length, ImageSha256 = imageSha,
            FileName = NetplayGameOffer.SafeFileName(name),
            RomOffered = offerRom && image.Length <= NetplayGameOffer.MaxRomBytes(system),
        };
        if (content.Length > NetplayGameOffer.MaxContentBytes) { offer.ContentSize = 0; offer.ContentSha256 = new byte[32]; } // nobody could match it
        var parts = dat?.Find(system, offer.ContentCrc32, offer.ContentSize, offer.ContentSha256) is { } dn ? GameNameParts.Parse(dn) : GameNameParts.Parse(name);
        offer.Title = parts.Title; offer.Region = parts.Region; offer.Revision = parts.Revision;
        if (usedPatch != null)
            offer.Patch = new NetplayPatchInfo
            {
                Name = NetplayGameOffer.SafeFileName(usedPatchName!), Format = NetplayPatchInfo.FormatOf(usedPatch), Size = usedPatch.Length, Sha256 = GameContent.Sha256(usedPatch),
            };
        return new NetplayHostGame { Offer = offer, Patch = usedPatch, Image = image };
    }

    static byte[]? Patched(byte[] raw, byte[] patch, bool stripCopierHeader)
    {
        try { return RomImage.Prepare(raw, patch, stripCopierHeader); }
        catch (InvalidDataException) { return null; }
    }

    /// <summary>A game known only by its running image (no file): announced as it is, no patch. Used for a NES core when the front
    /// end gave no file (the cartridge keeps its image).</summary>
    public static NetplayHostGame? FromCore(IConsoleCore core, string romName)
    {
        ArgumentNullException.ThrowIfNull(core);
        if (core is not Nes { Cart.Image: { } img }) return null;
        return Create(core.System, core.ContentCrc, img, null, RomIndex.IsRom(romName) ? romName : romName + ".nes");
    }
}
