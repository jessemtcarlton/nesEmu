namespace Ps1Core;

/// <summary>
/// A PlayStation BIOS image: the user's (512 KB) or BeamRacer's built-in one (<see cref="Ps1BuiltInBios"/>, id 0), its CRC32
/// and the region it boots discs for. The known images are listed by CRC32 with their model and region (identifiers only: no BIOS is part of
/// BeamRacer); an unknown 512 KB image is accepted with an unknown region.
/// </summary>
public sealed class Ps1Bios
{
    public const int Size = 512 * 1024;

    /// <summary>The ROM.</summary>
    public byte[] Image { get; }
    /// <summary>CRC32 of the ROM (the BIOS id in save states).</summary>
    public uint Crc { get; }
    /// <summary>'U' North America, 'E' Europe, 'J' Japan, '?' unknown.</summary>
    public char Region { get; }
    /// <summary>The model and version, or "unknown BIOS".</summary>
    public string Model { get; }
    /// <summary>BeamRacer's own BIOS (<see cref="Ps1BuiltInBios"/>): its <see cref="Crc"/> is 0, the built-in id.</summary>
    public bool IsBuiltIn { get; }

    Ps1Bios(byte[] image, uint crc, char region, string model, bool builtIn = false)
    {
        Image = image;
        Crc = crc;
        Region = region;
        Model = model;
        IsBuiltIn = builtIn;
    }

    /// <summary>BeamRacer's built-in BIOS for a region (id 0).</summary>
    internal static Ps1Bios BuiltIn(byte[] image, char region) => new(image, 0, region, "BeamRacer built-in BIOS", true);

    /// <summary>The known images: CRC32, model, region. The CRCs are those of the user's files listed in
    /// docs/cleanroom/PS1.md (hashes only); the region of each is the model number's (SCPH-xxx0 Japan, xxx1 America,
    /// xxx2 Europe); SCPH-7003 breaks the pattern and is taken as America (unverified).</summary>
    static readonly (uint Crc, string Model, char Region)[] Known =
    [
        (0x37157331, "SCPH-1001 / DTL-H3000 (v2.2)", 'U'),
        (0x1E26792F, "DTL-H3002 (v2.2)", 'E'),
        (0x171BDCEC, "SCPH-101 (v4.5)", 'U'),
        (0x8C93A399, "SCPH-5000 (v3.0)", 'J'),
        (0xFF3EEB8C, "SCPH-5500 (v3.0)", 'J'),
        (0x502224B6, "SCPH-7001 (v4.1)", 'U'),
        (0x4D9E7C86, "SCPH-5502 (v3.0)", 'E'),
        (0xEC541CD0, "SCPH-7000 (v4.0)", 'J'),
        (0x8D8CB7E4, "SCPH-7003 (v3.0)", 'U'),
        (0x318178BF, "SCPH-7502 (v4.1)", 'E'),
    ];

    /// <summary>The usual file names of the known images (the libretro core's firmware list, looked for in the frontend's
    /// system directory).</summary>
    public static readonly IReadOnlyList<string> KnownFileNames =
        ["scph1001.bin", "scph5501.bin", "scph7001.bin", "scph101.bin", "scph5500.bin", "scph5000.bin", "scph7000.bin", "scph5502.bin", "scph7502.bin", "dtlh3002.bin"];

    /// <summary>The known model of a CRC, or null.</summary>
    public static (string Model, char Region)? Lookup(uint crc)
    {
        foreach (var k in Known) if (k.Crc == crc) return (k.Model, k.Region);
        return null;
    }

    /// <summary>A BIOS from its bytes; a wrong size is an InvalidDataException with a message for the user.</summary>
    public static Ps1Bios FromImage(byte[] image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (image.Length != Size)
            throw new InvalidDataException($"A PlayStation BIOS is 512 KB (524288 bytes); this file has {image.Length} bytes.");
        uint crc = RomPatcher.Crc32(image);
        if (crc == 0) crc = 1; // 0 is the built-in BIOS's id
        var k = Lookup(crc);
        return new Ps1Bios(image, crc, k?.Region ?? '?', k?.Model ?? "unknown BIOS");
    }

    /// <summary>A BIOS from a file (read in place, never copied).</summary>
    public static Ps1Bios FromFile(string path)
    {
        var info = new FileInfo(path);
        if (info.Length != Size)
            throw new InvalidDataException($"A PlayStation BIOS is 512 KB (524288 bytes); {info.Name} has {info.Length} bytes.");
        return FromImage(File.ReadAllBytes(path));
    }

    /// <summary>The region a disc's licence letter asks for ('A' to 'U', 'E' to 'E', 'I' to 'J'), or '?' for none.</summary>
    public static char RegionForDisc(byte licence) => licence switch
    {
        (byte)'A' => 'U',
        (byte)'E' => 'E',
        (byte)'I' => 'J',
        _ => '?',
    };
}
