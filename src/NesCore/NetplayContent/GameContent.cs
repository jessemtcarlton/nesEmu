using System.Security.Cryptography;
using NesCore.Systems;

namespace NesCore.NetplayContent;

/// <summary>
/// The "content" of a game file for netplay matching: the bytes that make the game, without what differs between equivalent
/// dumps. NES: the iNES / NES 2.0 header (16 bytes) and a 512-byte trainer are not content, nor the fwNES header of a disk
/// image; Super NES: a 512-byte copier header (a file 512 bytes longer than a multiple of 1 KiB, the rule the core loads by);
/// Game Boy and Game Boy Advance: the whole ROM. Zips are opened before (<see cref="Unpack"/>).
/// </summary>
public static class GameContent
{
    /// <summary>How many leading bytes of <paramref name="raw"/> are header (and trainer), not content.</summary>
    public static int PrefixLength(ReadOnlySpan<byte> raw, ConsoleSystem system)
    {
        if (system == ConsoleSystem.SuperNes) return (raw.Length & 0x3FF) == 0x200 ? 0x200 : 0;
        if (Platforms.Find(system) is { Info: not null } plugin) return Platforms.ContentHeaderLength(plugin, raw); // a plugin platform's dump header
        if (system != ConsoleSystem.Nes || raw.Length < 16) return 0;
        if (raw[0] == 'N' && raw[1] == 'E' && raw[2] == 'S' && raw[3] == 0x1A)
        {
            int n = 16 + ((raw[6] & 4) != 0 ? 512 : 0);
            return Math.Min(n, raw.Length);
        }
        if (raw[0] == 'F' && raw[1] == 'D' && raw[2] == 'S' && raw[3] == 0x1A) return 16; // fwNES disk header
        return 0;
    }

    public static ReadOnlySpan<byte> ContentOf(ReadOnlySpan<byte> raw, ConsoleSystem system) => raw[PrefixLength(raw, system)..];

    public static byte[] Sha256(ReadOnlySpan<byte> data) => SHA256.HashData(data);

    /// <summary>The file extensions of a system's ROMs inside a zip.</summary>
    public static IReadOnlyList<string> Extensions(ConsoleSystem system) => RomFiles.Extensions(system);

    /// <summary>A game file as the loaders see it: a zip's ROM entry (the zip's own patch entry too), or the bytes themselves.
    /// Throws <see cref="InvalidDataException"/> for a damaged zip.</summary>
    public static (byte[] Raw, string Name, byte[]? ZipPatch, string? ZipPatchName) Unpack(byte[] file, string fileName, ConsoleSystem system)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (!RomFiles.IsArchive(file)) return (file, fileName, null, null);
        return RomFiles.ExtractRom(file, fileName, Extensions(system));
    }

    /// <summary>The host's exact unpatched file rebuilt from a joiner's own copy: the host's header (+ trainer) and the joiner's content.</summary>
    public static byte[] Rebuild(ReadOnlySpan<byte> localRaw, NetplayGameOffer offer)
    {
        ArgumentNullException.ThrowIfNull(offer);
        var content = ContentOf(localRaw, offer.System);
        var r = new byte[offer.Prefix.Length + content.Length];
        offer.Prefix.CopyTo(r, 0);
        content.CopyTo(r.AsSpan(offer.Prefix.Length));
        return r;
    }

    /// <summary>True when <paramref name="raw"/> holds the offer's content (size, CRC32, SHA-256).</summary>
    public static bool Matches(ReadOnlySpan<byte> raw, NetplayGameOffer offer)
    {
        ArgumentNullException.ThrowIfNull(offer);
        var c = ContentOf(raw, offer.System);
        return c.Length == offer.ContentSize && RomPatcher.Crc32(c) == offer.ContentCrc32 && Sha256(c).AsSpan().SequenceEqual(offer.ContentSha256);
    }
}
