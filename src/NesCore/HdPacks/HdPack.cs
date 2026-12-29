using System.Globalization;
using NesCore.Display;

namespace NesCore.HdPacks;

/// <summary>
/// A tile's identity in a pack: CHR ROM tile index (absolute CHR ROM offset / 16) or, for CHR RAM games, the tile's 16 bytes
/// (low plane bytes 0-7 in <see cref="Lo"/>, high plane bytes 8-15 in <see cref="Hi"/>, first byte in the top bits).
/// </summary>
public readonly record struct HdTileKey(ulong Lo, ulong Hi, bool IsData)
{
    public static HdTileKey Index(int index) => new((ulong)index, 0, false);

    /// <summary>
    /// The key of a tile given by its bytes (the systems other than the NES, and NES CHR RAM): 16 bytes are the key themselves
    /// (as a 32-digit CHR RAM tile, so a Game Boy tile reads like a NES one), any other length a 128-bit hash of the bytes and
    /// their count (two 64-bit FNV-1a passes with different seeds, each finished with a multiply-xorshift mix).
    /// </summary>
    public static HdTileKey FromData(ReadOnlySpan<byte> data)
    {
        if (data.Length == 16)
            return new HdTileKey(System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(data),
                System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(data[8..]), true);
        ulong a = 0xCBF29CE484222325UL ^ (ulong)data.Length, b = 0x84222325CBF29CE4UL + (ulong)data.Length;
        foreach (byte v in data)
        {
            a = (a ^ v) * 0x100000001B3UL;
            b = (b ^ (byte)~v) * 0x100000001B3UL;
        }
        return new HdTileKey(Mix(a), Mix(b ^ 0x9E3779B97F4A7C15UL), true);
    }

    static ulong Mix(ulong x)
    {
        x ^= x >> 33; x *= 0xFF51AFD7ED558CCDUL;
        x ^= x >> 33; x *= 0xC4CEB9FE1A85EC53UL;
        return x ^ (x >> 33);
    }
    public override string ToString() => IsData ? Lo.ToString("X16", CultureInfo.InvariantCulture) + Hi.ToString("X16", CultureInfo.InvariantCulture) : ((int)Lo).ToString("X", CultureInfo.InvariantCulture);
}

public sealed class HdImage
{
    public string Name = "";
    public uint[] Px = [];
    public int W, H;
    public bool Missing;
}

public enum HdCondType
{
    HMirror, VMirror, BgPriority,
    TileAtPosition, SpriteAtPosition, TileNearby, SpriteNearby,
    MemoryCheck, MemoryCheckConstant, PpuMemoryCheck, PpuMemoryCheckConstant,
    FrameRange,
}

public sealed class HdCondition
{
    public string Name = "";
    /// <summary>Index in <see cref="HdPack.ConditionList"/>.</summary>
    public int Id;
    public HdCondType Type;
    public int X, Y;
    public HdTileKey Tile;
    public uint Palette;
    public bool AnyPalette;
    /// <summary>Memory checks: operand address, operator (0 ==, 1 !=, 2 &gt;, 3 &lt;, 4 &gt;=, 5 &lt;=), second address or constant, mask.</summary>
    public int Addr1, Op, Operand, Mask = 0xFF;
    /// <summary>Snapshot slot of Addr1 / Operand (memoryCheck) in <see cref="HdFrameInfo.Watched"/>.</summary>
    public int Slot1, Slot2;
    /// <summary>frameRange: divisor and compare value.</summary>
    public int Divisor, Compare;

    /// <summary>Conditions that depend only on the frame (memory, frame number, absolute positions) are evaluated once per frame.</summary>
    public bool PerFrame => Type is HdCondType.MemoryCheck or HdCondType.MemoryCheckConstant or HdCondType.PpuMemoryCheck
        or HdCondType.PpuMemoryCheckConstant or HdCondType.FrameRange or HdCondType.TileAtPosition or HdCondType.SpriteAtPosition;
}

/// <summary>One condition reference in a rule's [a&amp;!b] prefix.</summary>
public readonly record struct HdCondRef(HdCondition Cond, bool Negate);

public sealed class HdTileRule
{
    public HdImage Image = null!;
    public HdTileKey Key;
    public uint Palette;
    public int X, Y;
    public float Brightness = 1;
    public bool Default;
    public HdCondRef[] Conds = [];
    /// <summary>1-based hires.txt line (diagnostics).</summary>
    public int Line;
    /// <summary>Index in <see cref="HdPack.Tiles"/>.</summary>
    public int Index;
    /// <summary>The image is fully opaque over this tile's area (fast copy path).</summary>
    public bool Opaque;
}

public sealed class HdBackground
{
    public HdImage Image = null!;
    public float Brightness = 1;
    public float HScroll, VScroll;
    /// <summary>0-9 behind background-priority sprites, 10-19 behind the background tiles, 20-29 behind foreground sprites, 30-39 in front of everything.</summary>
    public int Priority = 10;
    public int Left, Top;
    public HdCondRef[] Conds = [];
    public int Line;
}

/// <summary>&lt;addition&gt;: whenever <see cref="Key"/>/<see cref="Palette"/> is drawn, the replacement of <see cref="AddKey"/>/<see cref="AddPalette"/> is drawn too, offset by (X, Y) NES pixels.</summary>
public sealed class HdAddition
{
    public HdTileKey Key, AddKey;
    public uint Palette, AddPalette;
    public int X, Y;
}

[Flags]
public enum HdPackOptions
{
    None = 0,
    DisableSpriteLimit = 1,
    AlternateRegisterRange = 2,
    DisableContours = 4,
    DisableOriginalTiles = 8,
    DisableCache = 16,
}

/// <summary>
/// A Mesen-format HD pack (hires.txt + PNG images, optional OGG audio and patches), parsed from the format documentation
/// (mesen.ca/docs/hdpacks.html, format versions up to 105, plus the later &lt;addition&gt; / &lt;fallback&gt; / background priority
/// levels / extra options). Unknown tags and malformed lines are skipped and listed in <see cref="Warnings"/>.
/// </summary>
public sealed class HdPack : IDisposable
{
    public void Dispose() { Source?.Dispose(); Source = null; }

    public const int LatestVersion = 108;
    public int Version = 100;
    public int Scale = 1;
    public HdPackOptions Options;
    public string Location = "";
    /// <summary>&lt;system&gt;: the console the pack is for ("nes" when the pack does not say; <see cref="HdTileCapture"/> systems
    /// write their own name, such as "snes" or "gb").</summary>
    public string SystemName = "nes";
    public readonly List<HdImage> Images = new();
    public readonly List<HdTileRule> Tiles = new();
    public readonly Dictionary<HdTileKey, HdTileRule[]> TilesByKey = new();
    public readonly Dictionary<string, HdCondition> Conditions = new(StringComparer.OrdinalIgnoreCase);
    public readonly List<HdCondition> ConditionList = new();
    public readonly List<HdBackground> Backgrounds = new();
    public readonly List<HdAddition> Additions = new();
    public readonly Dictionary<HdTileKey, List<HdAddition>> AdditionsByKey = new();
    /// <summary>&lt;fallback&gt;: tile with no replacement for its palette -> look it up as this tile instead.</summary>
    public readonly Dictionary<HdTileKey, HdTileKey> Fallbacks = new();
    public readonly Dictionary<int, string> Bgm = new(), Sfx = new();
    /// <summary>Loop start (in samples) of BGM tracks that declare one.</summary>
    public readonly Dictionary<int, long> BgmLoop = new();
    public readonly List<(string File, string Sha1)> Patches = new();
    public readonly List<string> SupportedRoms = new();
    /// <summary>Overscan to apply (top, right, bottom, left) when the pack is loaded, or null.</summary>
    public (int Top, int Right, int Bottom, int Left)? Overscan;
    public readonly List<string> Warnings = new();
    /// <summary>Addresses whose values the conditions need (CPU: 0-$FFFF, PPU: $10000 + address), in snapshot slot order.</summary>
    public readonly List<int> WatchedAddresses = new();
    /// <summary>The pack's files (audio and patches are read from it on demand); disposed with the pack.</summary>
    public HdPackSource? Source;
    public bool HasTiles => Tiles.Count > 0 || Backgrounds.Count > 0;
    public bool HasAudio => Bgm.Count > 0 || Sfx.Count > 0;
    /// <summary>Conditions used by rules: true if any tile rule depends on position or sprite attributes (per-instance evaluation).</summary>
    public bool AnyConditions;

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Loads a pack from a folder / zip / hires.txt path. Throws InvalidDataException if there is no hires.txt.</summary>
    public static HdPack Load(string path)
    {
        var src = HdPackSource.Open(path) ?? throw new InvalidDataException("No hires.txt in " + path);
        try { return Load(src); }
        catch { src.Dispose(); throw; }
    }

    public static HdPack Load(HdPackSource src)
    {
        var txt = src.Read("hires.txt") ?? throw new InvalidDataException("No hires.txt in " + src.Location);
        var pack = Parse(System.Text.Encoding.UTF8.GetString(txt), name =>
        {
            var b = src.Read(name);
            if (b == null) return null;
            var px = PngReader.Decode(b, out int w, out int h);
            return (px, w, h);
        });
        pack.Location = src.Location;
        pack.Source = src;
        return pack;
    }

    /// <summary>Parses hires.txt text; <paramref name="loadImage"/> decodes an image file by name (null if missing).</summary>
    public static HdPack Parse(string text, Func<string, (uint[] Px, int W, int H)?> loadImage)
    {
        var p = new HdPack();
        var lines = text.Replace("\r", "").Split('\n');
        // <ver> first: it changes how numbers in every other line are read
        foreach (var l in lines)
        {
            var t = l.Trim();
            if (t.StartsWith("<ver>", StringComparison.OrdinalIgnoreCase) && int.TryParse(t[5..].Trim(), NumberStyles.Integer, Inv, out int v)) { p.Version = v; break; }
        }
        // conditions next, so rules can reference conditions defined further down
        for (int i = 0; i < lines.Length; i++)
        {
            var t = lines[i].Trim();
            if (!t.StartsWith("<condition>", StringComparison.OrdinalIgnoreCase)) continue;
            try { p.ParseCondition(t[11..]); }
            catch (Exception ex) { p.Warnings.Add($"line {i + 1}: {ex.Message}"); }
        }
        for (int i = 0; i < lines.Length; i++)
        {
            var t = lines[i].Trim();
            if (t.Length == 0 || t.StartsWith("<condition>", StringComparison.OrdinalIgnoreCase)) continue;
            try { p.ParseLine(t, i + 1, loadImage); }
            catch (Exception ex) { p.Warnings.Add($"line {i + 1}: {ex.Message}"); }
        }
        foreach (var g in p.Tiles.GroupBy(r => r.Key)) p.TilesByKey[g.Key] = g.ToArray();
        for (int i = 0; i < p.Tiles.Count; i++) p.Tiles[i].Index = i;
        foreach (var c in p.Conditions.Values.Distinct()) { c.Id = p.ConditionList.Count; p.ConditionList.Add(c); }
        foreach (var a in p.Additions)
        {
            if (!p.AdditionsByKey.TryGetValue(a.Key, out var list)) p.AdditionsByKey[a.Key] = list = new();
            list.Add(a);
        }
        return p;
    }

    void ParseLine(string t, int lineNo, Func<string, (uint[] Px, int W, int H)?> loadImage)
    {
        HdCondRef[] conds = [];
        if (t.StartsWith('['))
        {
            int e = t.IndexOf(']');
            if (e < 0) throw new FormatException("missing ]");
            conds = ParseCondRefs(t[1..e]);
            t = t[(e + 1)..].TrimStart();
        }
        if (!t.StartsWith('<')) return; // comment / free text
        int close = t.IndexOf('>');
        if (close < 0) throw new FormatException("missing >");
        string tag = t[1..close].Trim().ToLowerInvariant(), rest = t[(close + 1)..].Trim();
        // a trailing closing tag (<tag>value</tag>) is tolerated
        int endTag = rest.IndexOf("</", StringComparison.Ordinal);
        if (endTag >= 0) rest = rest[..endTag].Trim();
        var f = rest.Split(',').Select(s => s.Trim()).ToArray();
        switch (tag)
        {
            case "ver": break;
            case "system": SystemName = rest.ToLowerInvariant(); break;
            case "scale": Scale = Math.Clamp(int.Parse(rest, Inv), 1, 16); break;
            case "supportedrom": SupportedRoms.Add(rest.ToLowerInvariant()); break;
            case "img":
            {
                var img = new HdImage { Name = rest };
                var d = loadImage(rest);
                if (d == null) { img.Missing = true; Warnings.Add($"line {lineNo}: image not found: {rest}"); }
                else (img.Px, img.W, img.H) = d.Value;
                Images.Add(img);
                break;
            }
            case "tile":
            {
                if (f.Length < 5) throw new FormatException("<tile> needs at least 5 fields");
                int imgIdx = int.Parse(f[0], Inv);
                if ((uint)imgIdx >= (uint)Images.Count) throw new FormatException("bad image index " + imgIdx);
                var r = new HdTileRule
                {
                    Image = Images[imgIdx], Key = ParseTile(f[1], Version >= 103), Palette = ParsePalette(f[2]),
                    X = int.Parse(f[3], Inv), Y = int.Parse(f[4], Inv), Conds = conds, Line = lineNo,
                };
                if (f.Length > 5 && f[5].Length > 0) r.Brightness = float.Parse(f[5], Inv);
                if (Version < 105) r.Brightness = Math.Min(r.Brightness, 1f);
                r.Brightness = Math.Max(0, r.Brightness);
                if (f.Length > 6) r.Default = f[6].Equals("Y", StringComparison.OrdinalIgnoreCase);
                r.Opaque = IsOpaque(r.Image, r.X, r.Y, 8 * Scale, 8 * Scale);
                if (conds.Length > 0) AnyConditions = true;
                Tiles.Add(r);
                break;
            }
            case "background":
            {
                var img = Images.FirstOrDefault(i => i.Name.Equals(f[0], StringComparison.OrdinalIgnoreCase));
                if (img == null)
                {
                    img = new HdImage { Name = f[0] };
                    var d = loadImage(f[0]);
                    if (d == null) { img.Missing = true; Warnings.Add($"line {lineNo}: background not found: {f[0]}"); }
                    else (img.Px, img.W, img.H) = d.Value;
                }
                var b = new HdBackground { Image = img, Conds = conds, Line = lineNo };
                if (f.Length > 1 && f[1].Length > 0) b.Brightness = Math.Max(0, float.Parse(f[1], Inv));
                if (f.Length > 2 && f[2].Length > 0) b.HScroll = float.Parse(f[2], Inv);
                if (f.Length > 3 && f[3].Length > 0) b.VScroll = float.Parse(f[3], Inv);
                if (f.Length > 4 && f[4].Length > 0)
                {
                    // Y/N (versions up to 105: show background-priority sprites in front of the image) or a 0-39 priority level
                    if (f[4].Equals("Y", StringComparison.OrdinalIgnoreCase)) b.Priority = 0;
                    else if (f[4].Equals("N", StringComparison.OrdinalIgnoreCase)) b.Priority = 10;
                    else b.Priority = Math.Clamp(int.Parse(f[4], Inv), 0, 39);
                }
                if (f.Length > 5 && f[5].Length > 0) b.Left = int.Parse(f[5], Inv);
                if (f.Length > 6 && f[6].Length > 0) b.Top = int.Parse(f[6], Inv);
                Backgrounds.Add(b);
                break;
            }
            case "options":
                foreach (var o in f)
                    switch (o.ToLowerInvariant())
                    {
                        case "disablespritelimit": Options |= HdPackOptions.DisableSpriteLimit; break;
                        case "alternateregisterrange": Options |= HdPackOptions.AlternateRegisterRange; break;
                        case "disablecontours": Options |= HdPackOptions.DisableContours; break;
                        case "disableoriginaltiles": Options |= HdPackOptions.DisableOriginalTiles; break;
                        case "disablecache": Options |= HdPackOptions.DisableCache; break;
                        case "": break;
                        default: Warnings.Add($"line {lineNo}: unknown option {o}"); break;
                    }
                break;
            case "overscan":
                if (f.Length >= 4) Overscan = (int.Parse(f[0], Inv), int.Parse(f[1], Inv), int.Parse(f[2], Inv), int.Parse(f[3], Inv));
                break;
            case "bgm":
            case "sfx":
            {
                if (f.Length < 3) throw new FormatException($"<{tag}> needs album,track,file");
                int id = (int.Parse(f[0], Inv) & 0xFF) << 8 | (int.Parse(f[1], Inv) & 0xFF);
                (tag == "bgm" ? Bgm : Sfx)[id] = f[2];
                if (tag == "bgm" && f.Length > 3 && long.TryParse(f[3], NumberStyles.Integer, Inv, out long loop)) BgmLoop[id] = loop;
                break;
            }
            case "patch":
                if (f.Length < 2) throw new FormatException("<patch> needs file,sha1");
                Patches.Add((f[0], f[1].ToLowerInvariant()));
                break;
            case "fallback":
                if (f.Length < 2) throw new FormatException("<fallback> needs tile,fallback tile");
                Fallbacks[ParseTile(f[0], true)] = ParseTile(f[1], true);
                break;
            case "addition":
                if (f.Length < 6) throw new FormatException("<addition> needs tile,palette,added tile,added palette,x,y");
                Additions.Add(new HdAddition
                {
                    Key = ParseTile(f[0], true), Palette = ParsePalette(f[1]), AddKey = ParseTile(f[2], true), AddPalette = ParsePalette(f[3]),
                    X = int.Parse(f[4], Inv), Y = int.Parse(f[5], Inv),
                });
                break;
            default:
                Warnings.Add($"line {lineNo}: unsupported tag <{tag}>");
                break;
        }
    }

    static bool IsOpaque(HdImage img, int x, int y, int w, int h)
    {
        if (img.Missing || x < 0 || y < 0 || x + w > img.W || y + h > img.H) return false;
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
                if ((img.Px[(y + j) * img.W + x + i] >> 24) != 0xFF) return false;
        return true;
    }

    HdCondRef[] ParseCondRefs(string s)
    {
        var parts = s.Split('&', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var res = new List<HdCondRef>();
        foreach (var part in parts)
        {
            bool neg = part.StartsWith('!');
            string name = neg ? part[1..].Trim() : part;
            if (!Conditions.TryGetValue(name, out var c))
            {
                c = name.ToLowerInvariant() switch
                {
                    "hmirror" => new HdCondition { Name = "hmirror", Type = HdCondType.HMirror },
                    "vmirror" => new HdCondition { Name = "vmirror", Type = HdCondType.VMirror },
                    "bgpriority" => new HdCondition { Name = "bgpriority", Type = HdCondType.BgPriority },
                    _ => throw new FormatException("unknown condition " + name),
                };
                Conditions[name] = c;
            }
            res.Add(new HdCondRef(c, neg));
        }
        return res.ToArray();
    }

    void ParseCondition(string rest)
    {
        var f = rest.Split(',').Select(s => s.Trim()).ToArray();
        if (f.Length < 2) throw new FormatException("<condition> needs a name and a type");
        var c = new HdCondition { Name = f[0] };
        string type = f[1].ToLowerInvariant();
        switch (type)
        {
            case "tileatposition": case "spriteatposition": case "tilenearby": case "spritenearby":
                if (f.Length < 6) throw new FormatException(type + " needs x,y,tile,palette");
                c.Type = type switch
                {
                    "tileatposition" => HdCondType.TileAtPosition, "spriteatposition" => HdCondType.SpriteAtPosition,
                    "tilenearby" => HdCondType.TileNearby, _ => HdCondType.SpriteNearby,
                };
                c.X = int.Parse(f[2], Inv); c.Y = int.Parse(f[3], Inv);
                c.Tile = ParseTile(f[4], Version >= 104);
                if (f[5].Length == 0) c.AnyPalette = true; else c.Palette = ParsePalette(f[5]);
                break;
            case "memorycheck": case "memorycheckconstant": case "ppumemorycheck": case "ppumemorycheckconstant":
            {
                if (f.Length < 5) throw new FormatException(type + " needs address,operator,operand");
                c.Type = type switch
                {
                    "memorycheck" => HdCondType.MemoryCheck, "memorycheckconstant" => HdCondType.MemoryCheckConstant,
                    "ppumemorycheck" => HdCondType.PpuMemoryCheck, _ => HdCondType.PpuMemoryCheckConstant,
                };
                bool hex = Version >= 102;
                bool ppu = c.Type is HdCondType.PpuMemoryCheck or HdCondType.PpuMemoryCheckConstant;
                c.Addr1 = ParseNum(f[2], hex) & (ppu ? 0x3FFF : 0xFFFF);
                c.Op = f[3] switch
                {
                    "==" => 0, "!=" => 1, ">" => 2, "<" => 3, ">=" => 4, "<=" => 5,
                    _ => throw new FormatException("bad operator " + f[3]),
                };
                c.Operand = ParseNum(f[4], hex);
                if (f.Length > 5 && f[5].Length > 0) c.Mask = ParseNum(f[5], true) & 0xFF;
                int space = ppu ? 0x10000 : 0;
                c.Slot1 = Watch(space + c.Addr1);
                if (c.Type is HdCondType.MemoryCheck or HdCondType.PpuMemoryCheck) c.Slot2 = Watch(space + (c.Operand & (ppu ? 0x3FFF : 0xFFFF)));
                else c.Operand &= 0xFF;
                break;
            }
            case "framerange":
                if (f.Length < 4) throw new FormatException("frameRange needs divisor,compare");
                c.Type = HdCondType.FrameRange;
                c.Divisor = Math.Max(1, int.Parse(f[2], Inv)); c.Compare = int.Parse(f[3], Inv);
                break;
            case "hmirror": c.Type = HdCondType.HMirror; break;
            case "vmirror": c.Type = HdCondType.VMirror; break;
            case "bgpriority": c.Type = HdCondType.BgPriority; break;
            default: throw new FormatException("unknown condition type " + f[1]);
        }
        Conditions[c.Name] = c;
    }

    int Watch(int addr)
    {
        int i = WatchedAddresses.IndexOf(addr);
        if (i >= 0) return i;
        WatchedAddresses.Add(addr);
        return WatchedAddresses.Count - 1;
    }

    static int ParseNum(string s, bool hex)
    {
        s = s.Trim();
        if (s.StartsWith('$')) { s = s[1..]; hex = true; }
        else if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) { s = s[2..]; hex = true; }
        return hex ? int.Parse(s, NumberStyles.HexNumber, Inv) : int.Parse(s, Inv);
    }

    /// <summary>32 hex digits = CHR RAM tile data; 34 or more (an even count) = the bytes of another system's tile (BeamRacer's
    /// extension, <see cref="HdTileKey.FromData"/>); otherwise a CHR ROM tile index (hex from format 103/104 on, decimal before).</summary>
    public static HdTileKey ParseTile(string s, bool hexIndex)
    {
        s = s.Trim();
        if (s.Length == 32)
            return new HdTileKey(ulong.Parse(s[..16], NumberStyles.HexNumber, Inv), ulong.Parse(s[16..], NumberStyles.HexNumber, Inv), true);
        if (s.Length > 32)
        {
            if ((s.Length & 1) != 0 || s.Length > 2 * MaxTileBytes) throw new FormatException("tile data must be whole bytes, at most " + MaxTileBytes);
            return HdTileKey.FromData(Convert.FromHexString(s));
        }
        return HdTileKey.Index(ParseNum(s, hexIndex));
    }

    /// <summary>Largest tile written as data: an 8x8 tile at 8 bits per pixel.</summary>
    public const int MaxTileBytes = 64;

    /// <summary>8 hex digits: the 4 palette bytes (byte 0 = $3F00 for tiles, $FF for sprites).</summary>
    public static uint ParsePalette(string s) => uint.Parse(s.Trim(), NumberStyles.HexNumber, Inv);

    /// <summary>The pack declares supported ROMs and <paramref name="sha1s"/> (lower-case hex) contains none of them.</summary>
    public bool RejectsRom(params string[] sha1s) => SupportedRoms.Count > 0 && !sha1s.Any(h => SupportedRoms.Contains(h));

    /// <summary>The &lt;patch&gt; entry for a ROM whose SHA-1 is one of <paramref name="sha1s"/>, read from the pack (null = none).</summary>
    public (byte[] Data, string Name)? FindPatch(params string[] sha1s)
    {
        foreach (var (file, sha) in Patches)
            if (sha1s.Contains(sha) && Source?.Read(file) is { } d) return (d, file);
        return null;
    }
}
