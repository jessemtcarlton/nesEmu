using System.Text;
using NesCore.Systems;

namespace NesCore.NetplayContent;

/// <summary>
/// What a netplay host announces about its game (protocol 8, the Game message): the system, the content hash of the unpatched
/// game (the ROM data without containers and headers, so equivalent dumps match), the hash of the image it actually runs, names
/// for messages, and what it can send (the patch it plays with; the game itself when the host user allowed that).
/// Everything here comes from a remote party: <see cref="Read"/> checks every length and range.
/// </summary>
public sealed class NetplayGameOffer
{
    /// <summary>Longest patch the host may send (IPS / UPS / BPS).</summary>
    public const int MaxPatchBytes = 16 << 20;
    /// <summary>Longest game content the joiner looks for (the matcher reads files up to this size).</summary>
    public const int MaxContentBytes = 32 << 20;
    /// <summary>Longest header + trainer the host may announce (iNES: 16 + 512).</summary>
    public const int MaxPrefixBytes = 16 + 512;
    const int MaxText = 200;

    /// <summary>The system and model the host runs the game on.</summary>
    public ConsoleSystem System;
    /// <summary>The plugin platform's id when <see cref="System"/> is one (<see cref="Platforms.WriteSystem"/>); for a plugin not installed
    /// here <see cref="System"/> is <see cref="Platforms.WireExternal"/>.</summary>
    public string? PlatformId;
    /// <summary>The host core's <see cref="IConsoleCore.ContentCrc"/> of the running game (the Hello check).</summary>
    public uint CoreCrc;
    /// <summary>Content of the unpatched game: the ROM data without the iNES / fwNES header and trainer (NES), the whole ROM
    /// (Game Boy); zips are opened. Equal content = equivalent dumps. Size, CRC32 (a quick filter, as index.csv's
    /// crc32_no_header) and SHA-256 (the match, as No-Intro DATs' sha256).</summary>
    public int ContentSize;
    public uint ContentCrc32;
    public byte[] ContentSha256 = new byte[32];
    /// <summary>The header (+ trainer) of the host's unpatched file: a joiner rebuilds the host's exact file from its own content
    /// with it, so a different header on the joiner's copy changes nothing.</summary>
    public byte[] Prefix = Array.Empty<byte>();
    /// <summary>The image the host runs (header included, patch applied): what the joiner must end up with.</summary>
    public int ImageSize;
    public byte[] ImageSha256 = new byte[32];
    /// <summary>Names for messages: from the host's DAT when it has one, else its file name's tags.</summary>
    public string Title = "", Region = "", Revision = "";
    /// <summary>The host's file name (no folders). The joiner loads the game under this name so file-name rules (the PAL tag) agree.</summary>
    public string FileName = "";
    /// <summary>The patch the host plays with (it sends it on request), or null.</summary>
    public NetplayPatchInfo? Patch;
    /// <summary>The host sends the game itself (its user confirmed the right to share it for this session).</summary>
    public bool RomOffered;

    /// <summary>The content hash is known (a host that could not read its file announces zeros and cannot be matched).</summary>
    public bool HasContent => ContentSize > 0 && ContentSha256.Any(b => b != 0);

    /// <summary>Largest game image a joiner accepts from a host, per system (NES 4 MB, Game Boy / Color 8 MB, Super NES 8 MB, GBA
    /// 32 MB, the Sega 8-bit consoles 4 MB, the Mega Drive 10 MB, the 32X 8 MB, the Virtual Boy 4 MB, the Pokémon Mini 2 MB, the
    /// Game &amp; Watch 64 KB, PC Engine and SuperGrafx HuCards 4 MB: the largest cartridges each had, with room).</summary>
    public static int MaxRomBytes(ConsoleSystem system) => system switch
    {
        ConsoleSystem.Nes => 4 << 20,
        ConsoleSystem.GameBoy or ConsoleSystem.GameBoyColor or ConsoleSystem.SuperNes => 8 << 20,
        ConsoleSystem.GameBoyAdvance => 32 << 20,
        ConsoleSystem.Sg1000 or ConsoleSystem.MasterSystem or ConsoleSystem.GameGear => 4 << 20,
        ConsoleSystem.VirtualBoy => 4 << 20, // the largest game pak is 2 MB
        ConsoleSystem.PokemonMini => 2 << 20, // the cartridge bus's 21 address lines (PmCore Pm.MaxRomSize)
        ConsoleSystem.GameAndWatch => 64 << 10, // a program ROM dump is 1,856 or 4,096 bytes
        ConsoleSystem.MegaDrive => 10 << 20,
        ConsoleSystem.Sega32X => 8 << 20,
        ConsoleSystem.SegaCd => 0, // a disc is never sent: each player opens their own copy (matched by CdImage.Identity)
        ConsoleSystem.PcEngine or ConsoleSystem.SuperGrafx => 4 << 20,
        ConsoleSystem.Vic20 or ConsoleSystem.Commodore64 => 16 << 20, // tapes (.tap) are the largest: a few MB
        ConsoleSystem.Atari8Bit => 16 << 20, // disks and tapes: at most a few MB
        ConsoleSystem.Msx or ConsoleSystem.Msx2 => 4 << 20, // the largest cartridges are 2 MB, disks 720 KB
        ConsoleSystem.PlayStation => 0, // a disc is never sent (as the Sega CD's)
        ConsoleSystem.FmTowns => 4 << 20, // floppy images (a 2HD disk is 1.2 MB); a CD's tracks are not sent (both sides open their own copy)
        _ when Platforms.Find(system)?.Info is { } p => Math.Min(p.MaxRomBytes, MaxContentBytes),
        _ => 0,
    };

    /// <summary>Systems whose games netplay can't carry (the headless test cores, a plugin platform without netplay support): a
    /// host doesn't announce one and a joiner refuses one with a clear message.</summary>
    public static bool Unsupported(ConsoleSystem system) => system is ConsoleSystem.Test or ConsoleSystem.PcEngineCd // CD games: the disc is not offered over netplay yet
        or ConsoleSystem.Saturn // not yet: its discs are not matched over netplay and its states (1-4 MB) are untried for rollback
        or ConsoleSystem.Nintendo64 // rollback reruns the corrected frames in one host frame, and an N64 frame takes 8-13 ms (n64test --part state; docs/site/cores/n64.md)
        or ConsoleSystem.Music // the music player: nothing to play together
        || (byte)system == Platforms.WireExternal || Platforms.Find(system)?.Info is { Netplay: false };

    /// <summary>"\"Super Mario Bros.\" (USA) (Rev 1)": the name, region and revision as known.</summary>
    public string Describe()
    {
        var sb = new StringBuilder();
        sb.Append('"').Append(Title.Length > 0 ? Title : FileName.Length > 0 ? FileName : "the host's game").Append('"');
        if (Region.Length > 0) sb.Append(" (").Append(Region).Append(')');
        if (Revision.Length > 0) sb.Append(" (").Append(Revision).Append(')');
        return sb.ToString();
    }

    /// <summary>The message a joiner sees when it has no copy of the game (and cannot or will not receive it).</summary>
    public string NeedMessage(string? datName = null)
    {
        var who = this;
        if (datName != null)
        {
            var p = GameNameParts.Parse(datName);
            who = new NetplayGameOffer { Title = p.Title, Region = p.Region, Revision = p.Revision, FileName = FileName };
        }
        var sb = new StringBuilder("You need ").Append(who.Describe()).Append(" for the ").Append(Platforms.NameOf(System, PlatformId)).Append(" to join this game");
        sb.Append(HasContent ? " - no copy was found in your library or recent files." : ".");
        if (FileName.Length > 0) sb.Append(" The host's file: ").Append(FileName).Append('.');
        if (Patch != null) sb.Append(" The host plays it with the patch \"").Append(Patch.Name).Append("\", which it sends you.");
        if (HasContent) sb.Append(" Any dump of the same game works (with or without a header, zipped or not).");
        return sb.ToString();
    }

    public void Write(BinaryWriter w)
    {
        ArgumentNullException.ThrowIfNull(w);
        Platforms.WriteSystem(w, System); // a plugin platform by its id (protocol 15)
        w.Write(CoreCrc);
        w.Write(ContentSize); w.Write(ContentCrc32); w.Write(ContentSha256);
        w.Write((ushort)Prefix.Length); w.Write(Prefix);
        w.Write(ImageSize); w.Write(ImageSha256);
        w.Write(Cut(Title)); w.Write(Cut(Region)); w.Write(Cut(Revision)); w.Write(Cut(FileName));
        w.Write(Patch != null);
        if (Patch != null) { w.Write(Cut(Patch.Name)); w.Write(Cut(Patch.Format)); w.Write(Patch.Size); w.Write(Patch.Sha256); }
        w.Write(RomOffered);
    }

    static string Cut(string s) => s.Length > MaxText ? s[..MaxText] : s;

    /// <summary>Reads and validates an offer from a peer; throws <see cref="InvalidDataException"/> for anything out of range.</summary>
    public static NetplayGameOffer Read(BinaryReader r)
    {
        ArgumentNullException.ThrowIfNull(r);
        try
        {
            var o = new NetplayGameOffer { System = Platforms.ReadSystem(r, out var platformId) };
            o.PlatformId = platformId;
            if (!Enum.IsDefined(o.System) && !Platforms.IsPlugin(o.System) && (byte)o.System != Platforms.WireExternal) throw new InvalidDataException("unknown system");
            o.CoreCrc = r.ReadUInt32();
            o.ContentSize = r.ReadInt32(); o.ContentCrc32 = r.ReadUInt32(); o.ContentSha256 = Exact(r, 32);
            if (o.ContentSize is < 0 or > MaxContentBytes) throw new InvalidDataException("content size out of range");
            int pre = r.ReadUInt16();
            if (pre > MaxPrefixBytes) throw new InvalidDataException("header too long");
            o.Prefix = Exact(r, pre);
            o.ImageSize = r.ReadInt32(); o.ImageSha256 = Exact(r, 32);
            if (o.ImageSize is < 0 or > MaxContentBytes + MaxPrefixBytes + MaxPatchBytes) throw new InvalidDataException("image size out of range");
            o.Title = Text(r); o.Region = Text(r); o.Revision = Text(r); o.FileName = SafeFileName(Text(r));
            if (r.ReadBoolean())
            {
                var p = new NetplayPatchInfo { Name = SafeFileName(Text(r)), Format = Text(r), Size = r.ReadInt32(), Sha256 = Exact(r, 32) };
                if (p.Size is <= 0 or > MaxPatchBytes) throw new InvalidDataException("patch size out of range");
                o.Patch = p;
            }
            o.RomOffered = r.ReadBoolean();
            if (o.RomOffered && (o.ImageSize <= 0 || o.ImageSize > MaxRomBytes(o.System))) o.RomOffered = false; // too large to accept: as if not offered
            return o;
        }
        catch (EndOfStreamException) { throw new InvalidDataException("The host's game description is truncated"); }
        // a string length that is not a valid 7-bit number, or one past the end: BinaryReader's own refusals
        catch (Exception e) when (e is FormatException or IOException or OverflowException or DecoderFallbackException)
        { throw new InvalidDataException("The host's game description is malformed (" + e.GetType().Name + ")", e); }
    }

    static byte[] Exact(BinaryReader r, int n)
    {
        var b = r.ReadBytes(n);
        if (b.Length != n) throw new EndOfStreamException();
        return b;
    }

    static string Text(BinaryReader r)
    {
        string s = r.ReadString();
        if (s.Length > MaxText) throw new InvalidDataException("text too long");
        return NetplayText.Clean(s, MaxText); // no line breaks, direction overrides or other invisible characters (NetplayText)
    }

    /// <summary>A peer's file name as a bare, safe name: folders, drive letters and characters no file system takes are dropped
    /// (the name is shown and used to pick a file-name rule, and a kept patch is stored under it inside the app's own folder).</summary>
    public static string SafeFileName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        name = NetplayText.Clean(name, 400);
        int cut = Math.Max(name.LastIndexOf('/'), Math.Max(name.LastIndexOf('\\'), name.LastIndexOf(':')));
        string s = name[(cut + 1)..];
        var bad = new HashSet<char>(Path.GetInvalidFileNameChars()) { '<', '>', ':', '"', '/', '\\', '|', '?', '*' };
        var sb = new StringBuilder(s.Length);
        foreach (char c in s) sb.Append(bad.Contains(c) || char.IsControl(c) ? '_' : c);
        s = sb.ToString().Trim().TrimEnd('.');
        while (s.StartsWith('.')) s = s[1..];
        return s.Length > 120 ? s[..120] : s;
    }
}
