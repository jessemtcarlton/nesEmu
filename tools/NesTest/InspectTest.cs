using GbCore;
using NesCore;
using NesCore.Inspect;
using NesCore.Systems;

/// <summary>
/// inspecttest: the viewer interfaces of NesCore.Inspect on the real Game Boy cores. Reads leave the state and the picture alone
/// (the full save state and the picture are compared before and after); the two fixed scenes (fixtures/gb/inspect-scene*.s, built
/// by AsmSm83 with constant scroll, a window, one sprite and, for the Color, colour RAM, both VRAM banks and map attributes) match
/// their background, window and sprite images pixel for pixel; dmg-acid2 and cgb-acid2 sprites decode as their OAM and VRAM bytes
/// say; hand-made tiles and palettes draw their exact colours; a muted sound channel leaves the mix; and a frame with no viewer
/// open allocates nothing. Run from the repository root (or with <c>--root</c> for the folder holding testroms/).
/// </summary>
static partial class InspectTest
{
    static int _fail;
    static string _root = ".";

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what);
        if (!ok) _fail++;
    }

    /// <summary>A scene fixture under --root when the root has it (the test ROMs live there), else in the current folder.</summary>
    static string Fixture(string name)
    {
        string inRoot = Path.Combine(_root, "tools", "NesTest", "fixtures", "gb", name);
        return File.Exists(inRoot) ? inRoot : Path.Combine("tools", "NesTest", "fixtures", "gb", name);
    }

    public static int Run(string[] a)
    {
        for (int i = 0; i < a.Length; i++)
            if (a[i] == "--root" && i + 1 < a.Length) _root = a[++i];
            else if (a[i] == "--dump" && i + 1 < a.Length) _dump = a[++i];
            else if (a[i] == "--only" && i + 1 < a.Length) _only = a[++i];
        string acid = Path.Combine(_root, "testroms", "gb", "acid2");
        string dmgAcid = Path.Combine(acid, "dmg-acid2.gb"), cgbAcid = Path.Combine(acid, "cgb-acid2.gbc");
        string sceneDmg = Fixture("inspect-scene.s");
        string sceneCgb = Fixture("inspect-scene-cgb.s");
        if (!File.Exists(dmgAcid) || !File.Exists(cgbAcid))
        {
            Console.WriteLine($"FAIL  missing acid2 test ROMs under {acid} (scripts/fetch-gb-testroms.sh)");
            return 1;
        }
        if (!File.Exists(sceneDmg) || !File.Exists(sceneCgb))
        {
            Console.WriteLine("FAIL  missing the scene fixtures (run from the repository root)");
            return 1;
        }

        var dmg = Boot(dmgAcid, GbModel.Dmg);
        var cgb = Boot(cgbAcid, GbModel.Cgb);
        Check(dmg is ISpriteInspector && dmg is ITileInspector && dmg is ILayerInspector && dmg is IPaletteInspector && dmg is ISoundInspector,
            "game boy: implements every viewer interface");
        Check(((IConsoleCore)dmg).System == ConsoleSystem.GameBoy && ((IConsoleCore)cgb).System == ConsoleSystem.GameBoyColor,
            "game boy: the DMG and Color test ROMs run on their own systems");
        for (int f = 0; f < 120; f++) { dmg.RunFrame(); cgb.RunFrame(); }

        PeekHasNoEffects(dmg, "dmg-acid2");
        PeekHasNoEffects(cgb, "cgb-acid2");
        SpritesMatchOam(dmg, "dmg-acid2 (DMG)");
        SpritesMatchOam(cgb, "cgb-acid2 (CGB)");

        var sceneDmgGb = Scene(sceneDmg, GbModel.Dmg);
        var sceneCgbGb = Scene(sceneCgb, GbModel.Cgb);
        PeekHasNoEffects(sceneDmgGb, "scene (DMG)");
        PeekHasNoEffects(sceneCgbGb, "scene (CGB)");
        NesViewersMatchMain();
        ScenePictureMatches(sceneDmgGb, "scene (DMG)");
        ScenePictureMatches(sceneCgbGb, "scene (CGB)");

        SyntheticSpriteAndTile(dmgAcid);
        SyntheticPalettes(cgb);
        SoundMute(dmg);
        ZeroAllocationWithoutViewers(dmg);
        NesSoundMute();
        NesZeroAllocationWithoutViewers();
        HardcoreAndNetplayMutes(dmg, "game boy");
        HardcoreAndNetplayMutes(new Nes(), "nes");
        MuteRequestRefusals();

        RefusesBadIndexes(dmg, "game boy");
        RefusesBadIndexes(LoadedNes(), "nes");
        SpriteSizeSwitchGb(dmgAcid);
        SpriteSizeSwitchNes();
        NesPaletteSpaceBase();
        SystemViewers();
        Console.WriteLine(_fail == 0 ? "inspecttest: all checks passed" : $"inspecttest: {_fail} check(s) FAILED");
        return _fail == 0 ? 0 : 1;
    }

    static GameBoy Boot(string rom, GbModel model)
    {
        var gb = new GameBoy { RequestedModel = model };
        gb.Apu.DiscardOutput = true;
        gb.Load(File.ReadAllBytes(rom), null);
        return gb;
    }

    /// <summary>Assembles a scene fixture into a 32 KB ROM (the header checksum is set after assembling) and runs it to a steady picture.</summary>
    static GameBoy Scene(string source, GbModel model)
    {
        byte[] rom = new AsmSm83().Assemble(source, 0, 0x8000);
        int sum = 0;
        for (int i = 0x134; i <= 0x14C; i++) sum = (sum - rom[i] - 1) & 0xFF;
        rom[0x14D] = (byte)sum;
        var gb = new GameBoy { RequestedModel = model };
        gb.Apu.DiscardOutput = true;
        gb.Load(rom, null);
        for (int f = 0; f < 10; f++) gb.RunFrame();
        return gb;
    }

    /// <summary>Every memory space and every viewer read of the core, one at a time: the save state and the picture are compared
    /// before and after each one. (A toggle that runs an even number of times in a loop would cancel out, so each read is alone.)</summary>
    static void PeekHasNoEffects(IConsoleCore core, string name)
    {
        var sink = new byte[0x10000];
        var sprite = new uint[1024 * 1024]; // the largest: a Jaguar object of 1024 x 1024 (the 2600's objects are 320 wide)
        var sheet = new uint[512 * 512]; // the largest: the FM Towns' 1024 sprite patterns
        var map = new uint[1024 * 1024]; // the largest: a Super NES mode 7 plane, a 64x64 map of 16x16 tiles
        var reads = new List<(string What, Action Read)>();
        foreach (var space in core.Memory) { var m = space; reads.Add(($"memory {m.Name}", () => m.PeekBlock(0, sink))); }
        if (V(core) is ISpriteInspector s)
            for (int i = 0; i < s.SpriteCount; i++)
            {
                int k = i;
                reads.Add(($"sprite {k}", () => { s.GetSprite(k, out var info); s.RenderSprite(k, sprite.AsSpan(0, info.Width * info.Height)); }));
            }
        if (V(core) is ITileInspector t && V(core) is IPaletteInspector pc)
            for (int i = 0; i < t.TileSheetCount; i++)
                for (int pal = 0; pal < pc.PaletteCount; pal++)
                {
                    int sh = i, pa = pal;
                    reads.Add(($"tile sheet {sh} palette {pa}", () => { t.GetTileSheet(sh, out var info); t.RenderTileSheet(sh, pa, sheet.AsSpan(0, info.Columns * 8 * info.Rows * 8)); }));
                }
        if (V(core) is ILayerInspector l)
            for (int i = 0; i < l.LayerCount; i++)
            {
                int k = i;
                reads.Add(($"layer {k}", () => { l.GetLayer(k, out var li); l.RenderLayer(k, map.AsSpan(0, li.MapWidth * li.MapHeight)); _ = l.DescribeMapPosition(k, 8, 8); }));
            }
        if (V(core) is IPaletteInspector p)
            for (int i = 0; i < p.PaletteCount; i++)
                for (int k = 0; k < p.ColorsPerPalette; k++)
                {
                    int pa = i, ci = k;
                    reads.Add(($"palette {pa} entry {ci}", () => { _ = p.PaletteColor(pa, ci); _ = p.PaletteRawValue(pa, ci); }));
                }
        if (V(core) is ISoundInspector c)
            for (int i = 0; i < c.SoundChannelCount; i++)
            {
                int k = i;
                reads.Add(($"channel {k}", () => { _ = c.SoundChannelName(k); _ = c.SoundChannelState(k); _ = c.SoundChannelLevel(k); _ = c.SoundChannelMuted(k); }));
            }

        int changed = 0;
        string first = "";
        foreach (var (what, read) in reads)
        {
            byte[] stateBefore = core.SaveState();
            var pictureBefore = (uint[])core.FrameBuffer.Clone();
            read();
            if (!core.SaveState().AsSpan().SequenceEqual(stateBefore) || !core.FrameBuffer.AsSpan().SequenceEqual(pictureBefore))
            {
                if (changed++ == 0) first = what;
            }
        }
        Check(changed == 0 && reads.Count > 0,
            $"{name}: each of {reads.Count} reads of the memory spaces and viewers leaves the save state and the picture unchanged"
            + (changed == 0 ? "" : $" ({changed} changed their state, first: {first})"));
    }

    /// <summary>The fixed scene's picture: the background map where no window or sprite is drawn, the window where it is, and the
    /// sprite's non-transparent pixels, all exact.</summary>
    static void ScenePictureMatches(GameBoy gb, string name)
    {
        ILayerInspector lay = gb;
        ISpriteInspector spr = gb;
        lay.GetLayer(0, out var bg);
        lay.GetLayer(1, out var win);
        var bgMap = new uint[256 * 256];
        var winMap = new uint[256 * 256];
        lay.RenderLayer(0, bgMap);
        lay.RenderLayer(1, winMap);
        spr.GetSprite(0, out var s);
        var sp = new uint[64];
        spr.RenderSprite(0, sp);
        bool setup = bg.ScrollX == 3 && bg.ScrollY == 5 && win.WindowEnabled && win.WindowX == 43 && win.WindowY == 60
            && s.X == 100 && s.Y == 100 && s.Width == 8 && s.Height == 8;
        int bgCount = 0, winCount = 0, spriteCount = 0, bad = 0;
        var fb = gb.FrameBuffer;
        for (int y = 0; y < 144; y++)
            for (int x = 0; x < 160; x++)
            {
                uint got = fb[y * 160 + x];
                if (x >= s.X && x < s.X + s.Width && y >= s.Y && y < s.Y + s.Height && sp[(y - s.Y) * 8 + (x - s.X)] != 0)
                {
                    spriteCount++;
                    if (got != sp[(y - s.Y) * 8 + (x - s.X)]) bad++;
                    continue;
                }
                if (x >= win.WindowX && y >= win.WindowY)
                {
                    winCount++;
                    if (got != winMap[(y - win.WindowY) * 256 + (x - win.WindowX)]) bad++;
                }
                else
                {
                    bgCount++;
                    if (got != bgMap[((y + bg.ScrollY) & 255) * 256 + ((x + bg.ScrollX) & 255)]) bad++;
                }
            }
        Check(setup && bad == 0 && bgCount > 0 && winCount > 0 && spriteCount > 0,
            $"{name}: background ({bgCount}), window ({winCount}) and sprite ({spriteCount}) pixels equal the picture ({bad} differ)");
    }

    /// <summary>Each entry's fields and rendered pixels agree with an independent decode of the OAM and VRAM bytes.</summary>
    static void SpritesMatchOam(GameBoy gb, string name)
    {
        ISpriteInspector s = gb;
        int bad = 0;
        var px = new uint[128];
        for (int i = 0; i < 40; i++)
        {
            byte[] oam = gb.Ppu.Oam;
            int y = oam[i * 4], x = oam[i * 4 + 1], tile = oam[i * 4 + 2], attr = oam[i * 4 + 3];
            int h = (gb.Ppu.Lcdc & 4) != 0 ? 16 : 8;
            s.GetSprite(i, out var info);
            bool fieldsOk = info.X == x - 8 && info.Y == y - 16 && info.Width == 8 && info.Height == h && info.Tile == tile
                && info.BehindBackground == ((attr & 0x80) != 0) && info.FlipX == ((attr & 0x20) != 0) && info.FlipY == ((attr & 0x40) != 0)
                && info.Bank == (gb.CgbMode ? attr >> 3 & 1 : 0);
            if (!fieldsOk) { bad++; continue; }
            s.RenderSprite(i, px.AsSpan(0, 8 * h));
            bool pixelsOk = true;
            for (int r = 0; r < h && pixelsOk; r++)
            {
                int src = (attr & 0x40) != 0 ? h - 1 - r : r;
                int t = (h == 16 ? tile & 0xFE : tile) + (src >> 3);
                int at = info.Bank * 0x2000 + t * 16 + (src & 7) * 2;
                for (int c = 0; c < 8; c++)
                {
                    int bit = (attr & 0x20) != 0 ? c : 7 - c;
                    int color = (gb.Ppu.Vram[at + 1] >> bit & 1) << 1 | (gb.Ppu.Vram[at] >> bit & 1);
                    if (color == 0 ? px[r * 8 + c] != 0 : px[r * 8 + c] == 0) { pixelsOk = false; break; }
                }
            }
            if (!pixelsOk) bad++;
        }
        Check(bad == 0, $"{name}: all 40 sprite entries decode as their OAM and VRAM bytes say ({bad} differ)");
    }

    /// <summary>A hand-made tile, sprite and map with exact expected pixels: colour 1 in column 0 of tile 1, BGP 0xE4 (identity),
    /// OBP0 0x1B (colour 1 becomes shade 2).</summary>
    static void SyntheticSpriteAndTile(string acidRom)
    {
        var gb = Boot(acidRom, GbModel.Dmg);
        for (int f = 0; f < 2; f++) gb.RunFrame();
        var vram = gb.Ppu.Vram;
        Array.Clear(vram, 0, 0x1800);
        for (int r = 0; r < 8; r++) { vram[16 + r * 2] = 0x80; vram[16 + r * 2 + 1] = 0; }
        gb.Ppu.Bgp = 0xE4; gb.Ppu.Obp0 = 0x1B;
        gb.Ppu.Lcdc = 0x93; // LCD on, OBJ on, BG on, tile data at $8000, map at $9800
        // sprite 0: X 28, Y 26 (screen 20,10), tile 1, X-flip, OBP0
        gb.Ppu.Oam[0] = 26; gb.Ppu.Oam[1] = 28; gb.Ppu.Oam[2] = 1; gb.Ppu.Oam[3] = 0x20;
        ISpriteInspector s = gb;
        s.GetSprite(0, out var info);
        Check(info.X == 20 && info.Y == 10 && info.Width == 8 && info.Height == 8 && info.Tile == 1 && info.Palette == 1 && info.FlipX && !info.FlipY,
            "game boy: sprite 0 decodes X 20, Y 10, 8x8, tile 1, palette OBP0, X-flip");
        var px = new uint[64];
        s.RenderSprite(0, px);
        Check(px[0] == 0 && px[7] == GbPpu.Greyscale[2], "game boy: a flipped sprite row draws colour 1 through OBP0 at the mirrored column");
        var sheet = new uint[128 * 256];
        ((ITileInspector)gb).RenderTileSheet(0, 0, sheet);
        // tile 1 is at column 1 of row 0 on the sheet: pixels 8..15 of row 0; BGP 0xE4 maps colour 1 to shade 1
        Check(sheet[8] == GbPpu.Greyscale[1] && sheet[9] == GbPpu.Greyscale[0] && sheet[15] == GbPpu.Greyscale[0],
            "game boy: tile sheet draws tile 1 with the palette's colours (BGP 0xE4)");
        vram[0x1800] = 1; // map entry 0 at $9800 is tile 1
        var map = new uint[256 * 256];
        ((ILayerInspector)gb).RenderLayer(0, map);
        Check(map[0] == GbPpu.Greyscale[1] && map[1] == GbPpu.Greyscale[0] && map[7] == GbPpu.Greyscale[0],
            "game boy: background map draws tile 1 at the top-left corner");
        var pal = (IPaletteInspector)gb;
        Check(pal.PaletteCount == 3 && pal.PaletteName(1) == "OBP0" && pal.PaletteRawValue(1, 1) == 0x1B
            && pal.PaletteColor(0, 1) == GbPpu.Greyscale[1] && pal.PaletteColor(1, 1) == GbPpu.Greyscale[2],
            "game boy: DMG palettes list BGP, OBP0, OBP1 with the register's shades");
        try { s.GetSprite(40, out _); Check(false, "game boy: sprite index 40 is refused"); }
        catch (ArgumentOutOfRangeException) { Check(true, "game boy: sprite index 40 is refused"); }
    }

    /// <summary>Colour RAM: a 15-bit colour is widened the way the picture widens it (5 bits to 8 by repeating the top bits).</summary>
    static void SyntheticPalettes(GameBoy cgb)
    {
        var pal = (IPaletteInspector)cgb;
        // background palette 3, colour 2 = red 31, green 0, blue 16
        int raw = 31 | 16 << 10;
        cgb.Ppu.BgPalette[3 * 8 + 2 * 2] = (byte)(raw & 0xFF);
        cgb.Ppu.BgPalette[3 * 8 + 2 * 2 + 1] = (byte)(raw >> 8);
        // red 31 widens to 0xFF, green 0 to 0, blue 16 to 0x84
        uint want = 0xFFFF0084u;
        Check(pal.PaletteCount == 16 && pal.PaletteName(3) == "Background 3" && pal.PaletteName(8) == "Object 0"
            && pal.PaletteRawValue(3, 2) == raw && pal.PaletteColor(3, 2) == want,
            "game boy color: colour RAM palettes list 8 background and 8 object palettes, the raw word and the widened colour");
    }

    /// <summary>Muting the only sounding channel silences the host's samples and leaves the channel's state and output alone; the
    /// mute is not part of the save state.</summary>
    static void SoundMute(GameBoy gb)
    {
        ISoundInspector snd = gb;
        var bus = gb.Memory.First(m => m.Name == "cpu");
        void Write(int addr, byte v) => bus.Write(addr, v);
        Write(0xFF26, 0x80); Write(0xFF24, 0x77); Write(0xFF25, 0x11); Write(0xFF12, 0xF0); Write(0xFF11, 0x80);
        Write(0xFF13, 0x00); Write(0xFF14, 0x87); // pulse 1: 50% duty, full volume, about 512 Hz, both sides
        gb.Apu.DiscardOutput = false;
        var buf = new float[2 * 4096];
        double Rms(int frames)
        {
            double sum = 0; int n = 0;
            for (int f = 0; f < frames; f++)
            {
                gb.RunFrame();
                int got = ((IConsoleCore)gb).ReadSamples(buf);
                for (int i = 0; i < got; i++) { sum += buf[i] * buf[i]; n++; }
            }
            return n == 0 ? 0 : Math.Sqrt(sum / n);
        }
        snd.SetSoundHistory(true);
        Rms(10);
        double loud = Rms(20);
        bool playing = snd.SoundChannelLevel(0) > 0 && snd.SoundChannelState(0).StartsWith("on,", StringComparison.Ordinal);
        var hist = new float[2048];
        int histCount = snd.SoundChannelHistory(0, hist);
        float histPeak = hist.Max(Math.Abs);
        snd.SetSoundHistory(false);
        bool histOffEmpty = snd.SoundChannelHistory(0, hist) == 0;
        snd.SetSoundHistory(true);
        Check(histCount == 2048 && histPeak > 0.5f && histOffEmpty,
            $"game boy: pulse 1 history holds {histCount} signed values (peak {histPeak:F2}), empty once the history is off");
        byte[] stateOn = gb.SaveState();
        snd.SetSoundChannelMuted(0, true);
        byte[] stateMuted = gb.SaveState();
        Rms(60); // the high-pass filter drains the loud part first
        double silent = Rms(20);
        Check(playing && loud > 0.01, $"game boy: pulse 1 sounds ({loud:F3} RMS) and its state reads \"on\"");
        Check(snd.SoundChannelMuted(0) && silent < loud / 100, $"game boy: muting pulse 1 silences the host's samples ({silent:E1} RMS against {loud:F3})");
        Check(stateOn.AsSpan().SequenceEqual(stateMuted), "game boy: the mute is not part of the save state");
        snd.SetSoundChannelMuted(0, false);
        snd.SetSoundHistory(false);
        gb.Apu.DiscardOutput = true;
    }

    /// <summary>A frame with no viewer open runs with no allocation: the viewer code adds nothing to the frame path.</summary>
    static void ZeroAllocationWithoutViewers(GameBoy gb)
    {
        for (int f = 0; f < 30; f++) gb.RunFrame();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int f = 0; f < 300; f++) gb.RunFrame();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(bytes == 0, $"game boy: 300 frames with no viewer open allocate nothing ({bytes} bytes)");
    }

    /// <summary>S7: an index below zero or past the end is refused (ArgumentOutOfRangeException) by every index argument.</summary>
    static void RefusesBadIndexes(IConsoleCore core, string name)
    {
        if (V(core) is ISpriteInspector sp)
        {
            Refuses($"{name}: sprite -1", () => sp.GetSprite(-1, out _));
            Refuses($"{name}: sprite -1 render", () => sp.RenderSprite(-1, new uint[64]));
        }
        if (V(core) is ITileInspector ti)
        {
            Refuses($"{name}: tile sheet -1", () => ti.GetTileSheet(-1, out _));
            Refuses($"{name}: tile sheet -1 render", () => ti.RenderTileSheet(-1, 0, new uint[64]));
        }
        if (V(core) is ILayerInspector li)
        {
            Refuses($"{name}: layer -1", () => li.GetLayer(-1, out _));
            Refuses($"{name}: layer -1 render", () => li.RenderLayer(-1, new uint[64]));
        }
        if (V(core) is IPaletteInspector pi)
        {
            Refuses($"{name}: palette -1", () => pi.PaletteName(-1));
            Refuses($"{name}: colour -1", () => pi.PaletteColor(0, -1));
            Refuses($"{name}: raw colour of palette -1", () => pi.PaletteRawValue(-1, 0));
        }
        if (V(core) is ISoundInspector si)
        {
            Refuses($"{name}: channel -1 mute", () => si.SoundChannelMuted(-1));
            Refuses($"{name}: channel -1 name", () => si.SoundChannelName(-1));
            Refuses($"{name}: channel -1 history", () => si.SoundChannelHistory(-1, new float[16]));
        }
    }

    /// <summary>True when the call returns false (refused) rather than doing the work or throwing.</summary>
    static bool Refuses(Func<bool> call)
    {
        try { return !call(); }
        catch (Exception) { return false; }
    }

    static void Refuses(string what, Action act)
    {
        try { act(); Check(false, $"{what} is refused"); }
        catch (ArgumentOutOfRangeException) { Check(true, $"{what} is refused"); }
        catch (Exception e) { Check(false, $"{what} is refused ({e.GetType().Name})"); }
    }

    static Nes LoadedNes()
    {
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, Path.Combine(_root, "testroms", "other", "nestest.nes")));
        return nes;
    }

    /// <summary>S7/M2: the sprite is sized 8x8 by GetSprite, the LCD's sprite size then changes to 8x16 (dmg-acid2 runs both), and
    /// RenderSprite into the 8x8 span the viewer sized from the first call draws what fits and throws nothing.</summary>
    static void SpriteSizeSwitchGb(string acidRom)
    {
        var gb = Boot(acidRom, GbModel.Dmg);
        for (int f = 0; f < 2; f++) gb.RunFrame();
        gb.Ppu.Oam[0] = 26; gb.Ppu.Oam[1] = 28; gb.Ppu.Oam[2] = 1; gb.Ppu.Oam[3] = 0;
        gb.Ppu.Lcdc = 0x93; // 8x8 sprites
        ISpriteInspector s = gb;
        s.GetSprite(0, out var info);
        Check(info.Height == 8, "game boy: sprite 0 is 8 rows tall at the first call");
        gb.Ppu.Lcdc = 0x97; // 8x16 sprites now
        SpriteSizeSwitchRender(s, "game boy");
    }

    static void SpriteSizeSwitchNes()
    {
        var nes = LoadedNes();
        nes.RunFrame();
        var mem = ((IConsoleCore)nes).Memory;
        var oam = mem.First(m => m.Name == "oam");
        oam.Poke(0, 20); oam.Poke(1, 1); oam.Poke(2, 0); oam.Poke(3, 30); // sprite 0: y 20, tile 1, x 30
        nes.Ppu.WriteRegister(0x2000, 0x00); // PPUCTRL: 8x8 sprites (the CPU poke path leaves $2000-$5FFF alone)
        ISpriteInspector s = nes;
        s.GetSprite(0, out var info);
        Check(info.Height == 8, "nes: sprite 0 is 8 rows tall at the first call");
        nes.Ppu.WriteRegister(0x2000, 0x20); // 8x16 sprites now
        SpriteSizeSwitchRender(s, "nes");
    }

    /// <summary>S4: the NES palette space is addressed as the PPU addresses it ($3F00), so the viewers' address labels are right.</summary>
    static void NesPaletteSpaceBase()
    {
        var pal = ((IConsoleCore)LoadedNes()).Memory.First(m => m.Name == "palette");
        Check(pal.BaseAddress == 0x3F00, $"nes: the palette space starts at $3F00 (it starts at ${pal.BaseAddress:X4})");
    }

    static void SpriteSizeSwitchRender(ISpriteInspector s, string name)
    {
        var px = new uint[64]; // the 8x8 span
        try { s.RenderSprite(0, px); Check(true, $"{name}: a sprite that grew to 8x16 after GetSprite renders into the 8x8 span"); }
        catch (Exception e) { Check(false, $"{name}: a sprite that grew to 8x16 after GetSprite renders into the 8x8 span ({e.GetType().Name})"); }
    }

    /// <summary>FNV-1a over the bytes of each pixel, the same hash the probe on main printed for the reference values.</summary>
    static uint Hash(ReadOnlySpan<uint> px)
    {
        uint h = 2166136261;
        foreach (uint v in px)
        {
            h = (h ^ (v & 0xFF)) * 16777619;
            h = (h ^ (v >> 8 & 0xFF)) * 16777619;
            h = (h ^ (v >> 16 & 0xFF)) * 16777619;
            h = (h ^ (v >> 24)) * 16777619;
        }
        return h;
    }

    /// <summary>The NES viewer images, read through the interfaces, hash the same as the viewers' own code on main (the hashes were
    /// printed by that code, copied verbatim, after 600 frames of each ROM). The NES must stay exactly as capable.</summary>
    static void NesViewersMatchMain()
    {
        // BladeBuster.nes and Duelito.nes in testroms/other; main's values: pattern tables (palette 0 and 4), sprite layer,
        // background, palette strip.
        var expected = new (string Rom, uint Pt0Pal0, uint Pt1Pal0, uint Pt0Pal4, uint Pt1Pal4, uint Sprites, uint Background, uint Palette)[]
        {
            ("BladeBuster.nes", 0x90B30A6B, 0x0B181DAB, 0xBDD44D43, 0x7BAD66AB, 0xFF4DC384, 0xEA8EDD15, 0x64278D6A),
            ("Duelito.nes",     0xEE8D83BD, 0x68DF1DC5, 0x896B7D08, 0x68DF1DC5, 0x327785FD, 0xE3D8D9B1, 0x42CE3D10),
        };
        foreach (var e in expected)
        {
            var nes = new Nes();
            nes.LoadCartridge(Cartridge.Load(nes, Path.Combine(_root, "testroms", "other", e.Rom)));
            for (int f = 0; f < 600; f++) nes.RunFrame();
            PeekHasNoEffects(nes, "nes " + e.Rom);

            ITileInspector t = nes;
            ISpriteInspector s = nes;
            ILayerInspector l = nes;
            IPaletteInspector p = nes;
            var pt = new uint[128 * 128];
            t.RenderTileSheet(0, 0, pt); uint pt0p0 = Hash(pt);
            t.RenderTileSheet(1, 0, pt); uint pt1p0 = Hash(pt);
            t.RenderTileSheet(0, 4, pt); uint pt0p4 = Hash(pt);
            t.RenderTileSheet(1, 4, pt); uint pt1p4 = Hash(pt);

            // sprite layer over the checker, drawn from the last sprite to the first
            var layer = new uint[256 * 240];
            for (int y = 0; y < 240; y++)
                for (int x = 0; x < 256; x++)
                    layer[y * 256 + x] = ((x >> 3) + (y >> 3) & 1) == 0 ? 0xFF303038u : 0xFF282830u;
            var sprite = new uint[8 * 16];
            for (int i = 63; i >= 0; i--)
            {
                s.GetSprite(i, out var info);
                s.RenderSprite(i, sprite.AsSpan(0, info.Width * info.Height));
                for (int row = 0; row < info.Height; row++)
                    for (int c = 0; c < info.Width; c++)
                    {
                        int px = info.X + c, py = info.Y + row;
                        uint v = sprite[row * info.Width + c];
                        if (v != 0 && px >= 0 && px < 256 && py >= 0 && py < 240) layer[py * 256 + px] = v;
                    }
            }
            uint sprites = Hash(layer);

            var map = new uint[512 * 480];
            l.GetLayer(0, out _);
            l.RenderLayer(0, map);
            uint background = Hash(map);

            var strip = new uint[32];
            for (int i = 0; i < 32; i++) strip[i] = p.PaletteColor(i / 4, i % 4);
            uint palette = Hash(strip);

            bool same = pt0p0 == e.Pt0Pal0 && pt1p0 == e.Pt1Pal0 && pt0p4 == e.Pt0Pal4 && pt1p4 == e.Pt1Pal4
                && sprites == e.Sprites && background == e.Background && palette == e.Palette;
            Check(same,
                $"nes {e.Rom}: viewer images match main (pattern tables {pt0p0:X8} {pt1p0:X8} {pt0p4:X8} {pt1p4:X8}, sprites {sprites:X8}, background {background:X8}, palette {palette:X8})");
        }
    }

    /// <summary>The NES mute: pulse 1 is written over the CPU bus of nestest.nes (which plays no sound of its own), heard, then muted.</summary>
    static void NesSoundMute()
    {
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, Path.Combine(_root, "testroms", "other", "nestest.nes")));
        for (int f = 0; f < 30; f++) nes.RunFrame();
        ISoundInspector snd = nes;
        var bus = ((IConsoleCore)nes).Memory.First(m => m.Name == "cpu");
        bus.Write(0x4015, 0x01); bus.Write(0x4000, 0xBF); bus.Write(0x4002, 0xFD); bus.Write(0x4003, 0x00);
        var buf = new float[4096];
        double Rms(int frames)
        {
            double sum = 0; int n = 0;
            for (int f = 0; f < frames; f++)
            {
                nes.RunFrame();
                int got = ((IConsoleCore)nes).ReadSamples(buf);
                for (int i = 0; i < got; i++) { sum += buf[i] * buf[i]; n++; }
            }
            return n == 0 ? 0 : Math.Sqrt(sum / n);
        }
        snd.SetSoundHistory(true);
        Rms(10);
        double loud = Rms(20);
        bool playing = snd.SoundChannelLevel(0) > 0 && snd.SoundChannelState(0).StartsWith("on,", StringComparison.Ordinal);
        var hist = new float[2048];
        int histCount = snd.SoundChannelHistory(0, hist);
        float histPeak = hist.Max(Math.Abs);
        int masterCount = snd.SoundChannelHistory(snd.SoundChannelCount, hist);
        snd.SetSoundHistory(false);
        bool histOffEmpty = snd.SoundChannelHistory(0, hist) == 0;
        snd.SetSoundHistory(true);
        Check(histCount == 2048 && histPeak > 0.1f && masterCount == 2048 && histOffEmpty,
            $"nes: pulse 1 history holds {histCount} signed values (peak {histPeak:F2}), the master mix too, empty once the history is off");
        byte[] stateOn = nes.SaveState();
        snd.SetSoundChannelMuted(0, true);
        byte[] stateMuted = nes.SaveState();
        Rms(60);
        double silent = Rms(20);
        Check(playing && loud > 0.01, $"nes: pulse 1 sounds ({loud:F3} RMS) and its state reads \"on\"");
        Check(snd.SoundChannelMuted(0) && silent < loud / 100, $"nes: muting pulse 1 silences the host's samples ({silent:E1} RMS against {loud:F3})");
        Check(stateOn.AsSpan().SequenceEqual(stateMuted), "nes: the mute is not part of the save state");
        snd.SetSoundChannelMuted(0, false);
        snd.SetSoundHistory(false);
    }

    /// <summary>The NES frame with no viewer open allocates nothing either.</summary>
    static void NesZeroAllocationWithoutViewers()
    {
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, Path.Combine(_root, "testroms", "other", "nestest.nes")));
        for (int f = 0; f < 30; f++) nes.RunFrame();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int f = 0; f < 300; f++) nes.RunFrame();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(bytes == 0, $"nes: 300 frames with no viewer open allocate nothing ({bytes} bytes)");
    }

    /// <summary>The Android panel's request rule: a refused tap clears the boxes, the notice comes once per restricted period, and lifting the restriction applies nothing left over.</summary>
    static void MuteRequestRefusals()
    {
        var r = new DebugMuteRequest();
        r.Mute = 0x01;
        int a = r.Applied(restricted: false, out bool n1);
        Check(a == 0x01 && !n1 && r.Mute == 0x01, "an allowed mute is applied and is kept");
        int b = r.Applied(restricted: true, out bool n2);
        Check(b == 0 && n2 && r.Mute == 0 && r.Solo == 0, "a refused mute applies nothing, clears the boxes, and gives the notice");
        r.Mute = 0x02;
        int c = r.Applied(restricted: true, out bool n3);
        Check(c == 0 && !n3 && r.Mute == 0, "a second refused tap in the same period clears again and gives no second notice");
        Check(r.Applied(restricted: false, out _) == 0, "lifting the restriction after refused taps applies mask 0");
        r.Solo = 0x04;
        r.Applied(restricted: true, out bool n4);
        Check(n4 && r.Solo == 0, "after the restriction lifted, a new refusal notices again");
    }

    /// <summary>A debug mute is refused in hardcore mode and during netplay, both clear the mutes that are set, and unmuting always
    /// works (the host's rules, run on the real core).</summary>
    static void HardcoreAndNetplayMutes(IConsoleCore core, string name)
    {
        var snd = (ISoundInspector)V(core);
        if (core is Nes nes) nes.LoadCartridge(Cartridge.Load(nes, Path.Combine(_root, "testroms", "other", "nestest.nes")));
        int count = ((ISoundInspector)V(core)).SoundChannelCount;
        Check(Refuses(() => DebugMutes.TrySetMuted(core, count, true, hardcore: false, netplay: false)) && Refuses(() => DebugMutes.TrySetMuted(core, -1, true, hardcore: false, netplay: false)),
            $"{name}: a channel the core does not have ({count} channels) is refused, and a negative one");
        bool plain = DebugMutes.TrySetMuted(core, 0, true, hardcore: false, netplay: false);
        Check(plain && snd.SoundChannelMuted(0), $"{name}: a channel can be muted with neither hardcore mode nor netplay");
        int cleared = DebugMutes.ClearIfRestricted(core, hardcore: true, netplay: false);
        Check(cleared == 1 && !snd.SoundChannelMuted(0), $"{name}: hardcore mode clears the mutes that are set ({cleared} cleared)");

        int second = Math.Min(1, count - 1); // the Pokemon mini has one channel: then the same one
        if (second > 0)
        {
            DebugMutes.TrySetMuted(core, second, true, hardcore: false, netplay: false);
            bool refusedHardcore = !DebugMutes.TrySetMuted(core, 0, true, hardcore: true, netplay: false);
            Check(refusedHardcore && !snd.SoundChannelMuted(0) && snd.SoundChannelMuted(second), $"{name}: a mute is refused in hardcore mode");
        }
        else
        {
            DebugMutes.TrySetMuted(core, 0, false, hardcore: false, netplay: false);
            bool refusedHardcore = !DebugMutes.TrySetMuted(core, 0, true, hardcore: true, netplay: false);
            Check(refusedHardcore && !snd.SoundChannelMuted(0), $"{name}: a mute is refused in hardcore mode");
            DebugMutes.TrySetMuted(core, 0, true, hardcore: false, netplay: false);
        }
        bool unmuteInHardcore = DebugMutes.TrySetMuted(core, second, false, hardcore: true, netplay: false);
        Check(unmuteInHardcore && !snd.SoundChannelMuted(second), $"{name}: unmuting still works in hardcore mode");

        int last = Math.Min(2, count - 1); // a channel other than 0 (the 2600, the Jaguar and a 7800 without POKEY have two)
        DebugMutes.TrySetMuted(core, last, true, hardcore: false, netplay: false);
        int netCleared = DebugMutes.ClearIfRestricted(core, hardcore: false, netplay: true);
        bool refusedNetplay = !DebugMutes.TrySetMuted(core, 0, true, hardcore: false, netplay: true);
        Check(netCleared == 1 && !snd.SoundChannelMuted(last) && refusedNetplay && !snd.SoundChannelMuted(0),
            $"{name}: a netplay session clears the mutes and refuses new ones");
        Check(DebugMutes.ClearIfRestricted(core, hardcore: false, netplay: false) == 0, $"{name}: with neither applying nothing is cleared");
    }
}
