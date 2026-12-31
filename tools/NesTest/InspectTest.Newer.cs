using System.IO.Compression;
using FmTownsCore;
using MdCore;
using NesCore.Inspect;
using NesCore.Media;
using NesCore.Systems;

/// <summary>
/// inspecttest on the newer cores' viewer interfaces (the Virtual Boy, Pokemon mini, Game &amp; Watch, MSX / MSX2, C64 / VIC-20,
/// the Atari 2600, 5200, 7800, 8-bit computers, Lynx and Jaguar, the 32X, the Sega CD and the FM Towns): the games the checks of
/// InspectTest.Systems.cs run on, and the checks that the viewers show what the core drew. A game's <see cref="Draws"/> says which
/// of them apply: a layer whose view, at its scroll and its place in the frame, is the frame (exactly, as a function of the
/// layer's colours where the frame shades them, or lit where the frame is lit); the sprites' pixels on the frame where they are
/// drawn; every frame colour in a palette; the frame's 8 x 8 cells among a tile sheet's tiles (their pattern of colours).
/// </summary>
static partial class InspectTest
{
    /// <summary>How a layer's view is compared with the frame.</summary>
    enum FrameMatch { None, Exact, Function, Lit }

    /// <summary>The "shows what the core drew" checks of one game: the layer and how it matches (with the share of pixels that
    /// must), whether its sprites' pixels are checked on the frame (the share, and how many sprites at least must be on it),
    /// whether every frame colour is in a palette, and a tile sheet whose tiles the frame's cells are (-1: none; the share).</summary>
    sealed record Draws(int Layer = -1, FrameMatch Mode = FrameMatch.None, double LayerShare = 0.9, double SpriteShare = -1, int MinSprites = 1,
        bool Palette = false, int Sheet = -1, double TileShare = 0.8, bool Painter = false);

    static readonly Dictionary<string, Draws> _draws = new(StringComparer.Ordinal);
    static readonly uint[] _spriteBuffer = new uint[1 << 20];

    /// <summary>--only text: only the system games whose name has it (the other phases still run).</summary>
    static string? _only;

    /// <summary>The object that has the viewer interfaces: the core, or a plugin platform's own core inside it.</summary>
    static object V(IConsoleCore core) => InspectTarget.Of(core)!;

    static readonly string Scratch = Path.Combine(Path.GetTempPath(), "beamracer-inspect-" + Environment.ProcessId);

    static void AddNewerGames(List<ViewerGame> games)
    {
        CoreTest.AtariEntry(AtariCore.Atari2600Platform.Id); // the Atari consoles are a built-in plugin: registered as the apps do
        string fx = Path.Combine(_root, "tools", "NesTest", "fixtures", "atari");
        string roms = RomSets, console = @"X:\Emulators\Console";

        // BeamRacer's own test programs (always here)
        AddPlugin(games, "2600 bars", Path.Combine(fx, "bars2600.a26"), 60, 0xBC39386Du, new Draws(0, FrameMatch.Exact, 0.99, 0.99, 1, Palette: true));
        AddPlugin(games, "5200 box", Path.Combine(fx, "box5200.a52"), 60, 0xCAD5886Cu, new Draws(0, FrameMatch.Exact, 0.98, Palette: true));
        AddPlugin(games, "7800 box", Path.Combine(fx, "box7800.a78"), 60, 0xFB96886Bu, new Draws(0, FrameMatch.Exact, 0.99, 0.95, 1)); // its DLI's background colour is not in the registers at the frame's end
        AddPlugin(games, "lynx box", Path.Combine(fx, "box_lynx.lnx"), 60, 0x4F847183u, new Draws(0, FrameMatch.Exact, 0.99, 0.95, 1, Palette: true));
        AddPlugin(games, "jaguar box", Path.Combine(fx, "box_jaguar.abs"), 60, 0xF7F7D6EFu, new Draws(SpriteShare: 0.9, MinSprites: 1, Palette: false));
        AddSegaCdDisc(games);
        AddTowns(games);
        AddPs1(games); // InspectTest.Ps1.cs

        // games from the ROM sets (read-only; a set's zip is read in place, its game unpacked to a temporary folder)
        AddAny(games, "vb Wario Land", Path.Combine(roms, "Nintendo - Virtual Boy", "Virtual Boy Wario Land (Japan, USA) (En).zip"), 600, 0x60D1FD09u, new Draws(0, FrameMatch.Lit, 0.995));
        AddAny(games, "pokemini Party Mini", Path.Combine(roms, "Nintendo - Pokemon Mini", "Pokemon Party Mini (USA).zip"), 600, 0x26BA1BC5u, new Draws(1, FrameMatch.Function, 0.98));
        AddAny(games, "gw Chef", Path.Combine(roms, "Nintendo - Game & Watch", "Chef (World).zip"), 200, 0xA38FA7D3u, new Draws());
        AddAny(games, "msx Frogger", SetFile(roms, "Microsoft - MSX", "Frogger (Japan).zip"), 600, 0x8DB03478u, new Draws(0, FrameMatch.Exact, 0.98, 0.9, 1, true, 0, 0.9));
        // Vampire Killer splits the screen (a line interrupt changes the page and the scroll for the status bar), which the layer,
        // drawn from the registers as they are, does not repeat: it runs only the reading checks; Metal Gear's title is one screen
        AddAny(games, "msx2 Vampire Killer", SetFile(roms, "Microsoft - MSX2", "Vampire Killer (Japan, Europe) (En).zip"), 1500, 0x39D6A750u, new Draws());
        AddAny(games, "msx2 Metal Gear", SetFile(roms, "Microsoft - MSX2", "Metal Gear (Europe).zip"), 900, 0xB5A77391u, new Draws(0, FrameMatch.Exact, 0.9, Palette: true));
        AddAny(games, "c64 Pac-Man", SetFile(roms, "Commodore - Commodore 64", "Pac-Man (USA, Europe).zip"), 900, 0x1D8E0460u, new Draws(0, FrameMatch.Exact, 0.98, Palette: true, Sheet: 0, TileShare: 0.9));
        AddAny(games, "c64 Donkey Kong", SetFile(roms, "Commodore - Commodore 64", "Donkey Kong (USA, Europe).zip"), 1500, 0x41A8796Fu, new Draws(0, FrameMatch.Exact, 0.9, 0.8, 1, true));
        AddAny(games, "vic-20 Pac-Man", SetFile(roms, "Commodore - VIC-20", "Pac-Man (World).zip"), 900, 0x270CEE4Cu, new Draws(0, FrameMatch.Exact, 0.98, Palette: true, Sheet: 0, TileShare: 0.9));
        AddAny(games, "2600 Pitfall", Path.Combine(roms, "Atari - 2600", "Pitfall! - Pitfall Harry's Jungle Adventure (USA).zip"), 300, 0x7BB7E86Eu, new Draws(0, FrameMatch.Exact, 0.99, 0.85, 2, true)); // objects drawn over others (the vines, the ladder holes) lose pixels
        AddAny(games, "7800 Joust", Path.Combine(roms, "Atari - 7800", "Joust (USA).zip"), 600, 0x542AF65Au, new Draws(0, FrameMatch.Exact, 0.98, 0.9, 1, true));
        AddAny(games, "a8 Centipede", SetFile(roms, "Atari - 8-bit Family", "Centipede (Europe).zip"), 600, 0x2EE1F8C8u, new Draws(0, FrameMatch.Exact, 0.98, Palette: true));
        AddAny(games, "lynx California Games", Path.Combine(roms, "Atari - Lynx (LYX)", "California Games (World).zip"), 1800, 0x313FE328u, new Draws(0, FrameMatch.Exact, 0.9, 0.85, 1, true, Painter: true)); // one buffer: the game draws into the shown one as it is scanned
        AddAny(games, "jaguar Tempest 2000", Path.Combine(roms, "Atari - Jaguar (J64)", "Tempest 2000 (World).zip"), 600, 0xFDF1F9F2u, new Draws(SpriteShare: 0.95, Painter: true));
        AddAny(games, "5200 game", FirstFile(Path.Combine(console, "Atari - 5200")), 600, 0x700C6D65u, new Draws(0, FrameMatch.Exact, 0.95, Palette: true));
        AddAny(games, "32x Space Harrier", Path.Combine(roms, "Sega - 32X", "Space Harrier (Japan, USA) (En).zip"), 900, 0x301BB936u, new Draws(3, FrameMatch.Exact, 0.9));
    }

    /// <summary>The first game file of a folder, or "" when there is none.</summary>
    static string FirstFile(string dir) =>
        Directory.Exists(dir) ? Directory.EnumerateFiles(dir).Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault() ?? "" : "";

    /// <summary>A game of a ROM set kept as one zip of zips: unpacked to the scratch folder (never into the repository); "" when
    /// the set or the game is not here.</summary>
    static string SetFile(string roms, string set, string entry)
    {
        string dir = Path.Combine(roms, set);
        if (Directory.Exists(dir)) return Path.Combine(dir, entry);
        string zip = Path.Combine(roms, set + ".zip");
        if (!File.Exists(zip)) return "";
        using var z = ZipFile.OpenRead(zip);
        var e = z.Entries.FirstOrDefault(x => x.Name.Equals(entry, StringComparison.OrdinalIgnoreCase));
        if (e == null) return "";
        string folder = Path.Combine(Scratch, set); // the set's name kept in the path: it tells an MSX2 game from an MSX one
        Directory.CreateDirectory(folder);
        string to = Path.Combine(folder, e.Name);
        e.ExtractToFile(to, true);
        return to;
    }

    static void AddAny(List<ViewerGame> games, string name, string path, int frames, uint hash, Draws draws)
    {
        if (path.Length == 0 || !File.Exists(path)) { Console.WriteLine($"SKIP  {name}: {(path.Length == 0 ? "the game" : path)} is not here"); return; }
        games.Add(new ViewerGame(name, () => OpenGame(path), frames, hash));
        _draws[name] = draws;
    }

    static IConsoleCore OpenGame(string path)
    {
        if (path.Contains("Game & Watch", StringComparison.Ordinal))
        {
            var g = new GwCore.Gw { SampleRate = 48000 };
            g.Load(GwTest.ReadRom(path));
            return g;
        }
        return TasAllTest.Open(path, out string why) ?? throw new InvalidDataException(why);
    }

    static void AddPlugin(List<ViewerGame> games, string name, string path, int frames, uint hash, Draws draws)
    {
        if (!File.Exists(path)) { Console.WriteLine($"SKIP  {name}: {path} is not here"); return; }
        games.Add(new ViewerGame(name, () => OpenGame(path), frames, hash));
        _draws[name] = draws;
    }

    /// <summary>BeamRacer's Sega CD test disc on the built-in BIOS.</summary>
    static void AddSegaCdDisc(List<ViewerGame> games)
    {
        string dir = Path.Combine(Scratch, "segacd");
        Directory.CreateDirectory(dir);
        SegaCdTestDisc.WriteDisc(dir);
        string cue = Path.Combine(dir, "BRTEST.cue");
        games.Add(new ViewerGame("segacd test disc", () =>
        {
            var md = new Md { SampleRate = 48000, McdBiosOverride = McdBios.BuiltIn };
            md.LoadDiscs([CdImage.Open(cue)], [("Disc 1", "BRTEST.cue")], 0, cue);
            return md;
        }, 300, 0x8DEA47B9u));
        _draws["segacd test disc"] = new Draws(0, FrameMatch.Exact, 0.95, Palette: true);
    }

    /// <summary>An FM Towns on a stand-in boot ROM that only loops, with a picture the test puts in VRAM itself (640 x 480, 256
    /// colours): BeamRacer has no FM Towns firmware of its own, and the original ROMs are the user's.</summary>
    static void AddTowns(List<ViewerGame> games)
    {
        string dir = Path.Combine(Scratch, "towns");
        Directory.CreateDirectory(dir);
        string floppy = Path.Combine(dir, "boot.hdm");
        File.WriteAllBytes(floppy, FmTownsTest.BootFloppy());
        games.Add(new ViewerGame("fmtowns stand-in", () => TownsScene(floppy), 30, 0xE8F2FFE8u));
        _draws["fmtowns stand-in"] = new Draws(0, FrameMatch.Exact, 0.99, Palette: true);
    }

    static FmTowns TownsScene(string floppy)
    {
        var sys = new byte[TownsRoms.SystemSize];
        sys[0x3FFF0] = 0xEB; sys[0x3FFF1] = 0xFE; // the reset vector: jmp $
        var t = new FmTowns { SampleRate = 48000 };
        t.SetOriginals(new TownsRoms(sys, new byte[TownsRoms.DosSize], new byte[TownsRoms.FontSize]));
        t.Load(floppy);
        var m = t.Machine;
        m.Out8(0x440, 0x1C); m.Out8(0x443, 0x80); // the display on (CRTC register 1Ch bit 15)
        for (int i = 0; i < 256; i++)
        {
            m.Out8(0xFD90, (byte)i);
            m.Out8(0xFD92, (byte)(i * 7)); m.Out8(0xFD94, (byte)(i * 13)); m.Out8(0xFD96, (byte)(255 - i));
        }
        for (int y = 0; y < 480; y++)
            for (int x = 0; x < 640; x++) m.Vram[y * 1024 + x] = (byte)((x / 8 + y / 8 * 3) & 0xFF);
        return t;
    }

    // ---------------------------------------------------------------- the checks

    /// <summary>The "shows what the core drew" checks for a game that has them.</summary>
    static void DrawsWhatTheCoreDrew(IConsoleCore core, ViewerGame g)
    {
        if (!_draws.TryGetValue(g.Name, out var d)) return;
        // the cores that note what they draw only once asked (2600, Lynx, Jaguar): ask, then two frames
        var sp = (ISpriteInspector)V(core);
        _ = sp.SpriteCount;
        var li = (ILayerInspector)V(core);
        li.GetLayer(0, out _);
        core.RunFrame(); core.RunFrame();
        // a game between scenes (its display off, or no sprite out): up to 10 seconds more, until the layer is on and a sprite shows
        for (int f = 0; f < 600; f++)
        {
            bool layerOn = true;
            if (d.Layer >= 0) { li.GetLayer(d.Layer, out var info); layerOn = info.Enabled; }
            bool spritesOut = d.SpriteShare < 0 || d.MinSprites == 0 || SpritesOnFrame(core, d.Painter).OnFrame >= d.MinSprites;
            if (layerOn && spritesOut) break;
            core.RunFrame();
        }
        if (d.Layer >= 0) LayerIsTheFrame(core, g.Name, d.Layer, d.Mode, d.LayerShare);
        if (d.SpriteShare >= 0) SpritesAreOnTheFrame(core, g.Name, d.SpriteShare, d.MinSprites, d.Painter);
        if (d.Palette) PalettesHoldTheFrame(core, g.Name);
        if (d.Sheet >= 0) TilesAreTheFrame(core, g.Name, d.Layer, d.Sheet, d.TileShare);
    }

    /// <summary>The frame the layer is compared with: a Virtual Boy's left eye, else the core's picture.</summary>
    static (uint[] Px, int W, int H) Frame(IConsoleCore core)
    {
        if (core is IStereoCore { EyeWidth: > 0 } st && core.System == ConsoleSystem.VirtualBoy)
            return (st.EyePicture(StereoEye.Left).ToArray(), st.EyeWidth, st.EyeHeight);
        return ((uint[])core.FrameBuffer.Clone(), core.FrameWidth, core.FrameHeight);
    }

    /// <summary>The layer's view, at its scroll (wrapping) and its place in the frame, against the frame.</summary>
    static void LayerIsTheFrame(IConsoleCore core, string name, int layer, FrameMatch mode, double share)
    {
        var l = (ILayerInspector)V(core);
        l.GetLayer(layer, out var info);
        var map = new uint[info.MapWidth * info.MapHeight];
        l.RenderLayer(layer, map);
        var (frame, fw, fh) = Frame(core);
        long total = 0, same = 0;
        var pairs = new Dictionary<uint, Dictionary<uint, int>>();
        for (int vy = 0; vy < info.ViewHeight; vy++)
            for (int vx = 0; vx < info.ViewWidth; vx++)
            {
                int fx = info.FrameX + vx, fy = info.FrameY + vy;
                if ((uint)fx >= fw || (uint)fy >= fh) continue;
                uint a = map[(info.ScrollY + vy) % info.MapHeight * info.MapWidth + (info.ScrollX + vx) % info.MapWidth] & 0xFFFFFF;
                uint b = frame[fy * fw + fx] & 0xFFFFFF;
                total++;
                switch (mode)
                {
                    case FrameMatch.Exact: if (a == b) same++; break;
                    case FrameMatch.Lit: if ((a != 0) == (b != 0)) same++; break;
                    default:
                        if (!pairs.TryGetValue(a, out var to)) pairs[a] = to = [];
                        to[b] = to.GetValueOrDefault(b) + 1;
                        break;
                }
            }
        if (mode == FrameMatch.Function) same = pairs.Values.Sum(t => (long)t.Values.Max());
        double got = total == 0 ? 0 : (double)same / total;
        Check(total > 1000 && got >= share, $"{name}: layer {layer} \"{info.Name}\" at its scroll is the frame ({mode}: {got:P1} of {total} pixels, at least {share:P0})");
    }

    /// <summary>Each sprite's drawn pixels on the frame where the viewer places it: the share that are the frame's colour, and
    /// how many sprites have pixels on the frame.</summary>
    static void SpritesAreOnTheFrame(IConsoleCore core, string name, double share, int minSprites, bool painter)
    {
        var (onFrame, n, total, same) = SpritesOnFrame(core, painter);
        double got = total == 0 ? 0 : (double)same / total;
        Check(onFrame >= minSprites && got >= share,
            $"{name}: {onFrame} of {n} sprites are on the frame where the viewer puts them, {got:P1} of their {total} pixels the frame's (at least {share:P0}, {minSprites} sprites)");
    }

    /// <summary>The sprites with drawn pixels on the frame, the sprite count, those pixels and how many are the frame's colour.
    /// <paramref name="painter"/>: the sprites are drawn in list order, each over the ones before (the Lynx, the Jaguar), so a
    /// pixel a later sprite drew is not counted for an earlier one.</summary>
    static (int OnFrame, int Count, long Pixels, long Same) SpritesOnFrame(IConsoleCore core, bool painter)
    {
        var sp = (ISpriteInspector)V(core);
        var (frame, fw, fh) = Frame(core);
        long total = 0, same = 0;
        int onFrame = 0, n = sp.SpriteCount;
        var buf = _spriteBuffer;
        var covered = painter ? new bool[fw * fh] : null;
        for (int j = 0; j < n; j++)
        {
            int i = painter ? n - 1 - j : j;
            sp.GetSprite(i, out var s);
            if (s.Width * s.Height > buf.Length || s.BehindBackground) continue;
            sp.RenderSprite(i, buf.AsSpan(0, s.Width * s.Height));
            int mine = 0, match = 0;
            for (int y = 0; y < s.Height; y++)
                for (int x = 0; x < s.Width; x++)
                {
                    uint v = buf[y * s.Width + x];
                    int fx = s.X + x, fy = s.Y + y;
                    if (v >> 24 == 0 || (uint)fx >= fw || (uint)fy >= fh) continue;
                    if (covered != null)
                    {
                        if (covered[fy * fw + fx]) continue;
                        covered[fy * fw + fx] = true;
                    }
                    mine++;
                    if ((v & 0xFFFFFF) == (frame[fy * fw + fx] & 0xFFFFFF)) match++;
                }
            if (mine == 0) continue;
            onFrame++;
            total += mine;
            same += match;
        }
        return (onFrame, n, total, same);
    }

    /// <summary>Every colour of the frame is a colour of one of the palettes the viewer shows.</summary>
    static void PalettesHoldTheFrame(IConsoleCore core, string name)
    {
        var p = (IPaletteInspector)V(core);
        var colours = new HashSet<uint>();
        for (int i = 0; i < p.PaletteCount; i++)
            for (int c = 0; c < p.ColorsPerPalette; c++) colours.Add(p.PaletteColor(i, c) & 0xFFFFFF);
        var (frame, fw, fh) = Frame(core);
        int missing = 0, kinds = 0;
        var seen = new HashSet<uint>();
        for (int i = 0; i < fw * fh; i++)
        {
            uint c = frame[i] & 0xFFFFFF;
            if (!seen.Add(c)) continue;
            kinds++;
            if (!colours.Contains(c)) missing++;
        }
        Check(missing == 0 && kinds > 1, $"{name}: each of the frame's {kinds} colours is in a palette of the viewer ({missing} missing)");
    }

    /// <summary>The frame's 8 x 8 cells on the layer's character grid, each as its pattern of colours (the colours numbered in
    /// order of first use), found among the sheet's tiles (drawn with palette 0, in the same numbering); cells of one colour are
    /// left out.</summary>
    static void TilesAreTheFrame(IConsoleCore core, string name, int layer, int sheet, double share)
    {
        var t = (ITileInspector)V(core);
        t.GetTileSheet(sheet, out var si);
        int sw = si.Columns * 8, sh = si.Rows * 8;
        var px = new uint[sw * sh];
        t.RenderTileSheet(sheet, 0, px);
        var known = new HashSet<string>(StringComparer.Ordinal);
        Span<uint> cell = stackalloc uint[64];
        for (int ty = 0; ty < si.Rows; ty++)
            for (int tx = 0; tx < si.Columns; tx++)
            {
                for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++) cell[y * 8 + x] = px[(ty * 8 + y) * sw + tx * 8 + x];
                if (Canonical(cell) is { } k) known.Add(k);
            }
        ((ILayerInspector)V(core)).GetLayer(layer, out var li);
        var (frame, fw, fh) = Frame(core);
        int ox = li.FrameX + (8 - li.ScrollX % 8) % 8, oy = li.FrameY + (8 - li.ScrollY % 8) % 8;
        int cells = 0, found = 0;
        for (int other = 0; other < t.TileSheetCount; other++) // the frame's cells may come from any of the sheets (the MSX's three parts)
        {
            if (other == sheet) continue;
            t.GetTileSheet(other, out var oi);
            int ow = oi.Columns * 8, oh = oi.Rows * 8;
            if (ow * oh > 1 << 20) continue;
            var op = new uint[ow * oh];
            t.RenderTileSheet(other, 0, op);
            for (int ty = 0; ty < oi.Rows; ty++)
                for (int tx = 0; tx < oi.Columns; tx++)
                {
                    for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++) cell[y * 8 + x] = op[(ty * 8 + y) * ow + tx * 8 + x];
                    if (Canonical(cell) is { } k) known.Add(k);
                }
        }
        for (int cy = oy; cy + 8 <= Math.Min(fh, li.FrameY + li.ViewHeight); cy += 8)
            for (int cx = ox; cx + 8 <= Math.Min(fw, li.FrameX + li.ViewWidth); cx += 8)
            {
                if (cx < 0 || cy < 0) continue;
                for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++) cell[y * 8 + x] = frame[(cy + y) * fw + cx + x];
                if (Canonical(cell) is not { } k) continue;
                cells++;
                if (known.Contains(k)) found++;
            }
        double got = cells == 0 ? 0 : (double)found / cells;
        Check(cells >= 20 && got >= share, $"{name}: {got:P1} of the frame's {cells} patterned cells are tiles of sheet {sheet} \"{si.Name}\" (at least {share:P0})");
    }

    /// <summary>An 8 x 8 cell as its pattern of colours, each row numbered on its own (a TMS9918 graphics II row has its own two
    /// colours), or null for a cell of one colour.</summary>
    static string? Canonical(ReadOnlySpan<uint> cell)
    {
        Span<char> s = stackalloc char[64];
        Span<uint> order = stackalloc uint[8];
        bool patterned = false;
        for (int row = 0; row < 8; row++)
        {
            int kinds = 0;
            for (int x = 0; x < 8; x++)
            {
                uint c = cell[row * 8 + x] & 0xFFFFFF;
                int k = order[..kinds].IndexOf(c);
                if (k < 0) { k = kinds; order[kinds++] = c; }
                s[row * 8 + x] = (char)('a' + k);
            }
            patterned |= kinds > 1;
        }
        return patterned ? new string(s) : null;
    }

    static void CleanScratch()
    {
        try { if (Directory.Exists(Scratch)) Directory.Delete(Scratch, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
