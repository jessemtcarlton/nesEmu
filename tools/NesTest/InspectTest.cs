using GbCore;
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
static class InspectTest
{
    static int _fail;
    static string _root = ".";

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what);
        if (!ok) _fail++;
    }

    public static int Run(string[] a)
    {
        for (int i = 0; i < a.Length; i++)
            if (a[i] == "--root" && i + 1 < a.Length) _root = a[++i];
        string acid = Path.Combine(_root, "testroms", "gb", "acid2");
        string dmgAcid = Path.Combine(acid, "dmg-acid2.gb"), cgbAcid = Path.Combine(acid, "cgb-acid2.gbc");
        string sceneDmg = Path.Combine("tools", "NesTest", "fixtures", "gb", "inspect-scene.s");
        string sceneCgb = Path.Combine("tools", "NesTest", "fixtures", "gb", "inspect-scene-cgb.s");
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
        ScenePictureMatches(sceneDmgGb, "scene (DMG)");
        ScenePictureMatches(sceneCgbGb, "scene (CGB)");

        SyntheticSpriteAndTile(dmgAcid);
        SyntheticPalettes(cgb);
        SoundMute(dmg);
        ZeroAllocationWithoutViewers(dmg);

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

    /// <summary>Every memory space and every viewer read, one at a time: the save state and the picture are compared before and
    /// after each one. (A single toggle that happens an even number of times in a loop would cancel out, so each read is checked alone.)</summary>
    static void PeekHasNoEffects(GameBoy gb, string name)
    {
        ISpriteInspector s = gb; ITileInspector t = gb; ILayerInspector l = gb; IPaletteInspector p = gb; ISoundInspector c = gb;
        var sink = new byte[0x10000];
        var sprite = new uint[128];
        var sheet = new uint[128 * 192];
        var map = new uint[256 * 256];
        var reads = new List<(string What, Action Read)>();
        foreach (var space in gb.Memory) { var m = space; reads.Add(($"memory {m.Name}", () => m.PeekBlock(0, sink))); }
        for (int i = 0; i < s.SpriteCount; i++)
        {
            int k = i;
            reads.Add(($"sprite {k}", () => { s.GetSprite(k, out var info); s.RenderSprite(k, sprite.AsSpan(0, info.Width * info.Height)); }));
        }
        for (int i = 0; i < t.TileSheetCount; i++)
            for (int pal = 0; pal < p.PaletteCount; pal++)
            {
                int sh = i, pa = pal;
                reads.Add(($"tile sheet {sh} palette {pa}", () => { t.GetTileSheet(sh, out var info); t.RenderTileSheet(sh, pa, sheet.AsSpan(0, info.Columns * 8 * info.Rows * 8)); }));
            }
        for (int i = 0; i < l.LayerCount; i++)
        {
            int k = i;
            reads.Add(($"layer {k}", () => { l.GetLayer(k, out _); l.RenderLayer(k, map); }));
        }
        for (int i = 0; i < p.PaletteCount; i++)
            for (int k = 0; k < p.ColorsPerPalette; k++)
            {
                int pa = i, ci = k;
                reads.Add(($"palette {pa} entry {ci}", () => { _ = p.PaletteColor(pa, ci); _ = p.PaletteRawValue(pa, ci); }));
            }
        for (int i = 0; i < c.SoundChannelCount; i++)
        {
            int k = i;
            reads.Add(($"channel {k}", () => { _ = c.SoundChannelName(k); _ = c.SoundChannelState(k); _ = c.SoundChannelLevel(k); _ = c.SoundChannelMuted(k); }));
        }

        int changed = 0;
        string first = "";
        foreach (var (what, read) in reads)
        {
            byte[] stateBefore = gb.SaveState();
            var pictureBefore = (uint[])gb.FrameBuffer.Clone();
            read();
            if (!gb.SaveState().AsSpan().SequenceEqual(stateBefore) || !gb.FrameBuffer.AsSpan().SequenceEqual(pictureBefore))
            {
                if (changed++ == 0) first = what;
            }
        }
        Check(changed == 0,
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
        var sheet = new uint[128 * 192];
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
        Rms(10);
        double loud = Rms(20);
        bool playing = snd.SoundChannelLevel(0) > 0 && snd.SoundChannelState(0).StartsWith("on,", StringComparison.Ordinal);
        byte[] stateOn = gb.SaveState();
        snd.SetSoundChannelMuted(0, true);
        byte[] stateMuted = gb.SaveState();
        Rms(60); // the high-pass filter drains the loud part first
        double silent = Rms(20);
        Check(playing && loud > 0.01, $"game boy: pulse 1 sounds ({loud:F3} RMS) and its state reads \"on\"");
        Check(snd.SoundChannelMuted(0) && silent < loud / 100, $"game boy: muting pulse 1 silences the host's samples ({silent:E1} RMS against {loud:F3})");
        Check(stateOn.AsSpan().SequenceEqual(stateMuted), "game boy: the mute is not part of the save state");
        snd.SetSoundChannelMuted(0, false);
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
}
