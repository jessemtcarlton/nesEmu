using NesCore.Systems;

namespace NesCore.Music;

/// <summary>Bounds every music parser and the playlist reader keep (docs/MEDIA.md, "Hostile input"): nothing is allocated from a
/// header field before it is checked against these.</summary>
public static class MusicLimits
{
    /// <summary>Largest music file read from disk (a GSF library can hold a whole 16 MB cartridge, compressed).</summary>
    public const int MaxFileBytes = 32 << 20;
    /// <summary>Largest inflated payload (VGZ, a PSF's program): the largest GBA cartridge.</summary>
    public const int MaxInflatedBytes = 32 << 20;
    /// <summary>Largest playlist file and number of entries.</summary>
    public const int MaxPlaylistBytes = 1 << 20, MaxPlaylistEntries = 10_000;
    /// <summary>Longest playlist line, title or tag kept.</summary>
    public const int MaxLineChars = 4096, MaxTextChars = 512;
    /// <summary>Most tracks a file may declare (NSF, KSS, HES and SID count songs in one byte or word).</summary>
    public const int MaxTracks = 256;
    /// <summary>Longest track time taken from a file or a list (2 hours).</summary>
    public const int MaxTrackMs = 2 * 3600 * 1000;
    /// <summary>Most library levels a PSF file may chain through _lib tags.</summary>
    public const int MaxLibDepth = 4;
    /// <summary>Most libraries one open may load (a fan-out of _lib2..._lib9 at every level would be 7380 reads), and the bytes it
    /// may read and inflate for them: a library's file size, then its inflated program (64 MB together).</summary>
    public const int MaxLibLoads = 16;
    public const long MaxLibBytes = 64L << 20;
}

/// <summary>The music rip formats the player opens, their file names and the console each one is music of.</summary>
public static class MusicFormats
{
    /// <summary>Extensions of the music files (every format, NSF included), lower case.</summary>
    public static readonly string[] Extensions = [".nsf", ".nsfe", ".gbs", ".vgm", ".vgz", ".spc", ".sid", ".hes", ".kss", ".sap", ".gsf", ".minigsf"];

    /// <summary>Extensions the music player core opens (everything but NSF, which runs on the NES core).</summary>
    public static readonly string[] PlayerExtensions = [".gbs", ".vgm", ".vgz", ".spc", ".sid", ".hes", ".kss", ".sap", ".gsf", ".minigsf"];

    /// <summary>A music file's name.</summary>
    public static bool IsMusicName(string fileName) => Extensions.Contains(Path.GetExtension(fileName).ToLowerInvariant());

    /// <summary>A music file the music player core opens (not NSF).</summary>
    public static bool IsPlayerName(string fileName) => PlayerExtensions.Contains(Path.GetExtension(fileName).ToLowerInvariant());

    /// <summary>The format code of a file name, as extended playlists write it ("NSF", "GBS", "VGM", "SPC", "SID", "HES", "KSS",
    /// "SAP", "GSF"), or "" when the name is not a music file.</summary>
    public static string CodeOfName(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".nsf" or ".nsfe" => "NSF",
        ".gbs" => "GBS",
        ".vgm" or ".vgz" => "VGM",
        ".spc" => "SPC",
        ".sid" => "SID",
        ".hes" => "HES",
        ".kss" => "KSS",
        ".sap" => "SAP",
        ".gsf" or ".minigsf" => "GSF",
        _ => "",
    };

    /// <summary>The console whose music a file is, by its name (the library lists it under that system). A VGM log names its
    /// chips in its header: <see cref="SystemOfContent"/> refines it.</summary>
    public static ConsoleSystem? SystemOfName(string fileName) => CodeOfName(fileName) switch
    {
        "NSF" => ConsoleSystem.Nes,
        "GBS" => ConsoleSystem.GameBoy,
        "VGM" => ConsoleSystem.MegaDrive,
        "SPC" => ConsoleSystem.SuperNes,
        "SID" => ConsoleSystem.Commodore64,
        "HES" => ConsoleSystem.PcEngine,
        "KSS" => ConsoleSystem.Msx,
        "SAP" => ConsoleSystem.Atari8Bit,
        "GSF" => ConsoleSystem.GameBoyAdvance,
        _ => null,
    };

    /// <summary>The console of a music file by its first bytes: a VGM's chip clocks (VGM 1.71 header: SN76489 0Ch, YM2413 10h, YM2612 2Ch, AY-3-8910 74h, Game Boy 80h, NES APU 84h,
    /// K051649 9Ch, HuC6280 A4h, POKEY B0h, VSU C4h), a KSS's Sega PSG
    /// flag; else <see cref="SystemOfName"/>.</summary>
    public static ConsoleSystem? SystemOfContent(string fileName, ReadOnlySpan<byte> head)
    {
        var byName = SystemOfName(fileName);
        if (byName == ConsoleSystem.MegaDrive && head.Length >= 0x40 && head[..4].SequenceEqual("Vgm "u8))
        {
            if (VgmClock(head, 0x2C) != 0) return ConsoleSystem.MegaDrive;            // YM2612
            if (VgmClock(head, 0x84) != 0) return ConsoleSystem.Nes;                  // NES APU
            if (VgmClock(head, 0x80) != 0) return ConsoleSystem.GameBoy;              // Game Boy DMG
            if (VgmClock(head, 0xA4) != 0) return ConsoleSystem.PcEngine;             // HuC6280
            if (head.Length >= 0xB4 && VgmClock(head, 0xB0) != 0) return ConsoleSystem.Atari8Bit; // POKEY
            if (head.Length >= 0xC8 && VgmClock(head, 0xC4) != 0) return ConsoleSystem.VirtualBoy; // VSU
            if (VgmClock(head, 0x74) != 0 || VgmClock(head, 0x9C) != 0) return ConsoleSystem.Msx; // AY-3-8910, K051649
            if (VgmClock(head, 0x0C) != 0 || VgmClock(head, 0x10) != 0) return ConsoleSystem.MasterSystem; // SN76489, YM2413
        }
        if (byName == ConsoleSystem.Msx && head.Length >= 0x10 && (head[..4].SequenceEqual("KSCC"u8) || head[..4].SequenceEqual("KSSX"u8))
            && (head[0x0F] & 0x02) != 0)
            return (head[0x0F] & 0x04) != 0 ? ConsoleSystem.GameGear : ConsoleSystem.MasterSystem;
        return byName;
    }

    static uint VgmClock(ReadOnlySpan<byte> head, int at) => head.Length >= at + 4 ? BitConverter.ToUInt32(head.Slice(at, 4)) & 0x3FFFFFFF : 0;

    /// <summary>The format code a file's bytes say, or "" (the name is used then). Lets a renamed rip open.</summary>
    public static string CodeOfContent(ReadOnlySpan<byte> head)
    {
        if (head.Length < 4) return "";
        if (head[..4].SequenceEqual("NESM"u8) || head[..4].SequenceEqual("NSFE"u8)) return "NSF";
        if (head[..3].SequenceEqual("GBS"u8)) return "GBS";
        if (head[..4].SequenceEqual("Vgm "u8) || (head[0] == 0x1F && head[1] == 0x8B)) return "VGM";
        if (head.Length >= 27 && head[..27].SequenceEqual("SNES-SPC700 Sound File Data"u8)) return "SPC";
        if (head[..4].SequenceEqual("PSID"u8) || head[..4].SequenceEqual("RSID"u8)) return "SID";
        if (head[..4].SequenceEqual("HESM"u8)) return "HES";
        if (head[..4].SequenceEqual("KSCC"u8) || head[..4].SequenceEqual("KSSX"u8)) return "KSS";
        if (head[..4].SequenceEqual("SAP\r"u8) || head[..4].SequenceEqual("SAP\n"u8)) return "SAP";
        if (head[..3].SequenceEqual("PSF"u8) && head[3] == 0x22) return "GSF";
        return "";
    }

    /// <summary>Whether track numbers of a format are 1-based in a NEZplug extended playlist line: only NSF's decimal numbers
    /// (NEZplug's in_nez.txt: "NSF playlist only has 1-based songno for historical reason"; "$" hex numbers are 0-based for every
    /// format). Other players count GBS (and every format) from 1: Game_Music_Emu and foo_gep, per zumi.neocities.org "GBS tagging"
    /// and the hydrogenaudio and HCS forum threads. Published rips exist both ways (unverified which); BeamRacer follows the NEZplug document.</summary>
    public static bool OneBasedInPlaylists(string code) => code == "NSF";
}
