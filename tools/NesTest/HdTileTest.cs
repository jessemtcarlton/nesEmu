using System.Globalization;
using GbCore;
using NesCore.Display;
using NesCore.HdPacks;
using NesCore.Systems;
using SnesCore;

/// <summary>
/// HD packs on the tile-based systems (NesCore/HdPacks/HdTileCapture.cs): per system, from a test ROM
///   1. the capture changes nothing the console does (pictures with and without it are the same);
///   2. Record HD pack writes a pack whose tiles are the console's own pixels, so the full recorded pack composes the original
///      picture exactly at its scale (keys, palettes, columns, rows and flips round-trip);
///   3. a pack with one recorded tile replaced by a picture whose every pixel is different draws that picture (flipped as the
///      tile is) exactly where the capture says the tile is drawn, and every other output pixel is the console's own.
/// hdtiletest [--testroms dir] [--keep dir]
/// </summary>
static class HdTileTest
{
    /// <summary>The game sets (read-only) the real-game cases read, as inspecttest's.</summary>
    const string RomSets = @"X:\Emulators\Roms";

    static int _fail, _checks;

    static void Check(bool ok, string what)
    {
        _checks++;
        if (!ok) { _fail++; Console.WriteLine("  FAIL: " + what); }
    }

    /// <summary>A test program; <paramref name="NotTiles"/>: its picture is not made of tiles (a bitmap mode), so nothing may be
    /// captured; <paramref name="Tiles"/>: how its tiles' bytes hold their pixels; <paramref name="Aligned"/>: every tile is drawn
    /// unscrolled on the 8 x 8 grid, so a pixel's place in its cell tells its column, row and flips.</summary>
    sealed record Case(string Name, string Rom, int Frames, Func<byte[], IConsoleCore> Make, bool NotTiles = false, Layout? Tiles = null, bool Aligned = false);

    /// <summary>A tile's colour index at (column, row) from its bytes, as the system's documentation lays tiles out (Pan Docs
    /// "VRAM Tile Data", fullsnes "SNES PPU Video Memory", GBATEK "LCD VRAM Character Data", the Sega VDP documentation's
    /// pattern layout).</summary>
    delegate int Layout(byte[] d, int col, int row);

    /// <summary>Game Boy and Super NES 2 / 4 / 8 bpp: two bit planes per 16 bytes, one row per two bytes.</summary>
    static int Planar(byte[] d, int c, int r)
    {
        int v = 0;
        for (int k = 0; k * 16 < d.Length; k++)
            v |= (d[k * 16 + r * 2] >> (7 - c) & 1) << (2 * k) | (d[k * 16 + r * 2 + 1] >> (7 - c) & 1) << (2 * k + 1);
        return v;
    }

    /// <summary>Super NES mode 7: one byte per pixel, rows of 8.</summary>
    static int Linear8(byte[] d, int c, int r) => d[r * 8 + c];

    /// <summary>Master System / Game Gear mode 4: four bytes per row, one per bit plane.</summary>
    static int Sega4(byte[] d, int c, int r)
    {
        int v = 0;
        for (int p = 0; p < 4; p++) v |= (d[r * 4 + p] >> (7 - c) & 1) << p;
        return v;
    }

    /// <summary>Mega Drive: four bytes per row, a nibble per pixel, the left pixel in the high nibble.</summary>
    static int Sega4Nibble(byte[] d, int c, int r) => d[r * 4 + c / 2] >> ((c & 1) == 0 ? 4 : 0) & 0xF;

    /// <summary>Game Boy Advance: 16 colours, two pixels per byte (low nibble left); 256 colours, a byte per pixel.</summary>
    static int Gba(byte[] d, int c, int r) => d.Length == 32 ? d[r * 4 + c / 2] >> (c & 1) * 4 & 0xF : d[r * 8 + c];

    /// <summary>The recorded pack's pictures against the tiles' own bytes: every recorded pixel of a tile with the same colour
    /// index has the same colour (a pixel recorded at the wrong column or row of its tile, or from another tile, breaks this).
    /// Returns the number of conflicting pixels and counts the pixels compared.</summary>
    static int CheckLayout(string dir, Layout layout, out int compared)
    {
        compared = 0;
        int conflicts = 0;
        var pack = HdPack.Load(dir);
        var lines = File.ReadAllLines(Path.Combine(dir, "hires.txt")).Where(l => l.StartsWith("<tile>", StringComparison.Ordinal));
        foreach (var l in lines)
        {
            var f = l[6..].Split(',');
            var data = Convert.FromHexString(f[1]);
            var img = pack.Images[int.Parse(f[0], CultureInfo.InvariantCulture)];
            int x0 = int.Parse(f[3], CultureInfo.InvariantCulture), y0 = int.Parse(f[4], CultureInfo.InvariantCulture), s = pack.Scale;
            var colour = new Dictionary<int, uint>();
            for (int r = 0; r < 8; r++)
                for (int c = 0; c < 8; c++)
                {
                    uint px = img.Px[(y0 + r * s) * img.W + x0 + c * s];
                    if (px >> 24 == 0) continue;
                    compared++;
                    int idx = layout(data, c, r);
                    if (colour.TryGetValue(idx, out uint seen)) { if (seen != px) conflicts++; }
                    else colour[idx] = px;
                }
        }
        pack.Dispose();
        return conflicts;
    }

    static IConsoleCore Gba(byte[] rom)
    {
        var g = new GbaCore.Gba();
        g.Load(rom, null);
        return g;
    }

    /// <summary>
    /// A LoROM program that shows one 8x8 sprite tile three times on the backdrop: plain, flipped horizontally and flipped
    /// vertically (OAM 0-2), the other 125 sprites below the picture. Tile data at $9000, colours at $9020, OAM at $9040.
    /// </summary>
    static byte[] SpriteRom()
    {
        var a = new List<byte>();
        void B(params byte[] b) => a.AddRange(b);
        void Loop(int start) { int rel = start - (a.Count + 2); B(0xD0, (byte)(sbyte)rel); } // BNE start
        B(0x78);                                     // SEI
        B(0xA9, 0x80, 0x8D, 0x00, 0x21);             // forced blank
        B(0x9C, 0x01, 0x21);                         // OBSEL: 8x8 / 16x16, names at 0
        B(0xA9, 0x80, 0x8D, 0x15, 0x21, 0x9C, 0x16, 0x21, 0x9C, 0x17, 0x21);
        B(0xA2, 0x00); int l1 = a.Count;             // tile: 16 words to VRAM 0
        B(0xBD, 0x00, 0x90, 0x8D, 0x18, 0x21, 0xE8, 0xBD, 0x00, 0x90, 0x8D, 0x19, 0x21, 0xE8, 0xE0, 0x20); Loop(l1);
        B(0xA9, 0x80, 0x8D, 0x21, 0x21);             // CGRAM 128: sprite palette 0
        B(0xA2, 0x00); int l2 = a.Count;
        B(0xBD, 0x20, 0x90, 0x8D, 0x22, 0x21, 0xE8, 0xE0, 0x20); Loop(l2);
        B(0x9C, 0x02, 0x21, 0x9C, 0x03, 0x21);       // OAM 0
        B(0xA2, 0x00); int l3 = a.Count;
        B(0xBD, 0x40, 0x90, 0x8D, 0x04, 0x21, 0xE8, 0xE0, 0x0C); Loop(l3);
        B(0xA0, 0x7D); int l4 = a.Count;             // 125 sprites at Y 240
        B(0x9C, 0x04, 0x21, 0xA9, 0xF0, 0x8D, 0x04, 0x21, 0x9C, 0x04, 0x21, 0x9C, 0x04, 0x21, 0x88); Loop(l4);
        B(0xA0, 0x20); int l5 = a.Count;             // the high table: small, X below 256
        B(0x9C, 0x04, 0x21, 0x88); Loop(l5);
        B(0xA9, 0x10, 0x8D, 0x2C, 0x21);             // TM: OBJ
        B(0xA9, 0x0F, 0x8D, 0x00, 0x21);             // full brightness
        B(0x80, 0xFE);                               // BRA *
        var rom = SnesMsuTest.MakeRom([.. a]);
        for (int r = 0; r < 8; r++)
        {
            rom[0x1000 + r * 2] = (byte)(0xF0 >> (r / 2));
            rom[0x1001 + r * 2] = (byte)(0x81 | r << 1);
            rom[0x1010 + r * 2] = (byte)(r < 4 ? 0x3C : 0x00);
            rom[0x1011 + r * 2] = (byte)(r == 0 ? 0xFF : 0x01);
        }
        for (int k = 0; k < 16; k++)
        {
            int c = (k * 2) | (31 - k * 2) << 5 | k << 10;
            rom[0x1020 + k * 2] = (byte)c; rom[0x1021 + k * 2] = (byte)(c >> 8);
        }
        byte[] oam = [96, 80, 0, 0x30, 136, 80, 0, 0x70, 176, 80, 0, 0xB0]; // OAM Y 80: picture line 80 (the first line shown is line 1)
        oam.CopyTo(rom, 0x1040);
        return rom;
    }

    /// <summary>Row r of a test tile's bit plane p: no row or column repeats its mirror image.</summary>
    static byte TestPlane(int p, int r, int salt) => (byte)(p switch
    {
        0 => (0xF0 >> (r / 2)) | (r == 0 ? 0x0F : 0),
        1 => 0x81 | r << 1,
        2 => r < 4 ? 0x3C ^ salt : 0x01,
        _ => r == 7 ? 0xE0 : salt,
    });

    /// <summary>
    /// A Master System / Game Gear mode 4 picture set up through the VDP's ports on a program that only spins (DI; JR $): one
    /// test tile drawn plain, flipped horizontally, vertically and both, and in background palette 1, and one sprite of another
    /// tile, all inside the Game Gear's window.
    /// </summary>
    static IConsoleCore SmsScene(SmsCore.SmsModel model)
    {
        var rom = new byte[0x8000];
        rom[0] = 0xF3; rom[1] = 0x18; rom[2] = 0xFE;
        var m = new SmsCore.Sms { DiscardOutput = true };
        bool gg = model == SmsCore.SmsModel.GameGear;
        m.Load(rom, model, gg ? "scene.gg" : "scene.sms");
        var v = m.Vdp;
        void Reg(int r, int val) { v.WriteControl((byte)val); v.WriteControl((byte)(0x80 | r)); }
        void Addr(int a, int code) { v.WriteControl((byte)a); v.WriteControl((byte)(code << 6 | (a >> 8 & 0x3F))); }
        Reg(0, 0x04); Reg(1, 0x40); Reg(2, 0xFF); Reg(5, 0xFF); Reg(6, 0xFB); Reg(7, 0); Reg(8, 0); Reg(9, 0); Reg(10, 0xFF);
        Addr(0, 1);
        for (int i = 0; i < 0x4000; i++) v.WriteData(0);
        Addr(0x20, 1); // tiles 1 (background) and 2 (sprite)
        for (int t = 0; t < 2; t++)
            for (int r = 0; r < 8; r++)
                for (int p = 0; p < 4; p++) v.WriteData(TestPlane(p, r, t * 0x5A));
        foreach (var (row, col, word) in new[] { (10, 10, 1), (10, 12, 0x201), (10, 14, 0x401), (10, 16, 0x601), (12, 10, 0x801) })
        {
            Addr(0x3800 + (row * 32 + col) * 2, 1);
            v.WriteData((byte)word); v.WriteData((byte)(word >> 8));
        }
        Addr(0x3F00, 1); v.WriteData(111); v.WriteData(0xD0); // shown from line 112
        Addr(0x3F80, 1); v.WriteData(152); v.WriteData(2);
        Addr(0, 3);
        for (int k = 0; k < (gg ? 64 : 32); k++) v.WriteData((byte)(gg ? (k * 37 + 11) : (k * 13 + 5) & 0x3F));
        return m;
    }

    /// <summary>
    /// A Game Boy Advance mode 0 picture set up through the bus on a program that only spins (B .): BG0 with one 16-colour test
    /// tile drawn plain, flipped horizontally, vertically and both, and in palette 1, and three sprites of another tile (plain,
    /// flipped horizontally, flipped both ways).
    /// </summary>
    static IConsoleCore GbaScene()
    {
        var rom = new byte[0x200];
        BitConverter.GetBytes(0xEAFFFFFEu).CopyTo(rom, 0);
        var g = new GbaCore.Gba();
        g.Load(rom, null);
        void W(uint a, int val) => g.Write16(a, (ushort)val, false);
        for (int t = 0; t < 2; t++) // 4 bpp: a nibble per pixel, low nibble on the left
            for (int r = 0; r < 8; r++)
                for (int c = 0; c < 8; c += 4)
                {
                    int word = 0;
                    for (int k = 0; k < 4; k++)
                    {
                        int px = 0;
                        for (int p = 0; p < 4; p++) px |= (TestPlane(p, r, t * 0x5A) >> (7 - c - k) & 1) << p;
                        word |= px << (k * 4);
                    }
                    W((uint)(0x06000020 + t * 32 + r * 4 + c / 2), word);
                    W((uint)(0x06010020 + t * 32 + r * 4 + c / 2), word);
                }
        foreach (var (row, col, entry) in new[] { (8, 8, 1), (8, 10, 0x401), (8, 12, 0x801), (8, 14, 0xC01), (10, 8, 0x1001) })
            W((uint)(0x06004000 + (row * 32 + col) * 2), entry);
        for (int k = 0; k < 32; k++) { W((uint)(0x05000000 + k * 2), k * 1057 + 3 & 0x7FFF); W((uint)(0x05000200 + k * 2), k * 2113 + 7 & 0x7FFF); }
        W(0x07000000, 96); W(0x07000002, 64); W(0x07000004, 2);                  // sprite 0: tile 2, plain
        W(0x07000008, 96); W(0x0700000A, 80 | 0x1000); W(0x0700000C, 2);        // sprite 1: flipped horizontally
        W(0x07000010, 96); W(0x07000012, 96 | 0x3000); W(0x07000014, 2);        // sprite 2: flipped both ways
        W(0x04000008, 8 << 8);                                            // BG0: characters at 0, map at 0x4000
        W(0x04000000, 0x1000 | 0x0100 | 0x0040);                          // mode 0, BG0, sprites, 1D sprite tiles
        return g;
    }

    /// <summary>
    /// A Mega Drive H40 picture set up through the VDP's ports on a program that only spins (BRA *): plane A with one test tile
    /// drawn plain, flipped horizontally, vertically and both, and in palette line 1; plane B with the tile in palette line 2; and
    /// three sprites of another tile (plain, flipped horizontally, flipped both ways); the tile once more with its priority bit
    /// set. Sega's pattern layout: 4 bytes a row, a nibble a pixel, the left pixel in the high nibble. <paramref name="shadow"/>:
    /// shadow / highlight on (the low-priority tiles are drawn shadowed).
    /// </summary>
    static IConsoleCore MdScene(bool shadow = false)
    {
        var rom = new byte[0x400];
        rom[1] = 0xFF; rom[2] = 0xFE;           // SP 00FFFE00h
        rom[6] = 0x02;                          // PC 00000200h
        rom[0x200] = 0x60; rom[0x201] = 0xFE;   // BRA *
        var m = new MdCore.Md();
        m.Load(rom, "scene.md");
        var v = m.Vdp;
        void Reg(int r, int val) => v.WriteControl((ushort)(0x8000 | r << 8 | val), 0);
        void Addr(int a, int code) { v.WriteControl((ushort)((code & 3) << 14 | (a & 0x3FFF)), 0); v.WriteControl((ushort)((code >> 2) << 4 | (a >> 14 & 3)), 0); }
        void Data(int w) => v.WriteData((ushort)w, 0);
        Reg(0, 0x04); Reg(1, 0x44); Reg(2, 0x30); Reg(3, 0); Reg(4, 0x07); Reg(5, 0x7C); Reg(7, 0); Reg(11, 0); Reg(12, shadow ? 0x89 : 0x81);
        Reg(13, 0x3F); Reg(15, 2); Reg(16, 0); Reg(17, 0); Reg(18, 0);
        Addr(0, 1);
        for (int i = 0; i < 0x8000; i++) Data(0);
        Addr(0x20, 1); // tiles 1 (planes) and 2 (sprites)
        for (int t = 0; t < 2; t++)
            for (int r = 0; r < 8; r++)
                for (int c = 0; c < 8; c += 4)
                {
                    int word = 0;
                    for (int k = 0; k < 4; k++)
                    {
                        int px = 0;
                        for (int p = 0; p < 4; p++) px |= (TestPlane(p, r, t * 0x5A) >> (7 - c - k) & 1) << p;
                        word |= px << (12 - k * 4);
                    }
                    Data(word);
                }
        foreach (var (nt, row, col, entry) in new[] { (0xC000, 10, 10, 1), (0xC000, 10, 12, 0x801), (0xC000, 10, 14, 0x1001), (0xC000, 10, 16, 0x1801),
                     (0xC000, 12, 10, 0x2001), (0xE000, 14, 10, 0x4001), (0xC000, 10, 18, 0x8001) })
        {
            Addr(nt + (row * 32 + col) * 2, 1);
            Data(entry);
        }
        Addr(0xF800, 1); // sprites 0-2: Y, size / link, attributes, X (128 = the picture's left / top)
        foreach (var (x, link, attr) in new[] { (200, 1, 2), (216, 2, 0x802), (232, 0, 0x1802) })
        {
            Data(128 + 80); Data(link); Data(attr); Data(128 + x);
        }
        Addr(0, 3);
        for (int k = 0; k < 64; k++) Data((k * 0x2A6 + 0x24) & 0xEEE);
        return m;
    }

    /// <summary>
    /// A PC Engine (or SuperGrafx) picture set up through the VDC and VCE ports on a program that only spins (SEI; BRA *), in the
    /// power-on 256-dot layout (its display starts on the 8th row shown and at the window's left edge, so the grid lines up): one
    /// test character in palettes 0 and 1, and a 16x16 sprite cell of four test quarters drawn plain, flipped horizontally and
    /// flipped both ways, and as a 32-wide sprite flipped horizontally (the cell's top left quarter is the character's bytes, in
    /// a sprite palette). On the SuperGrafx VDC 2 draws the character in palette 2
    /// beside them, both VDCs shown.
    /// </summary>
    static IConsoleCore PceScene(bool superGrafx)
    {
        var rom = new byte[0x8000];
        rom[0] = 0x78; rom[1] = 0x80; rom[2] = 0xFE; // SEI; BRA *
        rom[0x1FFE] = 0x00; rom[0x1FFF] = 0xE0;      // reset vector E000h
        var p = new PceCore.Pce { DiscardOutput = true };
        p.Load(rom, superGrafx, "scene.pce");
        void Vdc(int vdc, int reg, int val)
        {
            int port = 0x1FE000 + (vdc == 2 ? 0x10 : 0);
            p.Write(port, (byte)reg); p.Write(port + 2, (byte)val); p.Write(port + 3, (byte)(val >> 8));
        }
        void Vram(int vdc, int addr, ReadOnlySpan<int> words)
        {
            Vdc(vdc, 0, addr);
            int port = 0x1FE000 + (vdc == 2 ? 0x10 : 0);
            p.Write(port, 2);
            foreach (int w in words) { p.Write(port + 2, (byte)w); p.Write(port + 3, (byte)(w >> 8)); }
        }
        // a character: rows of planes 0 / 1 (low / high byte), then rows of planes 2 / 3
        var chr = new int[16];
        for (int r = 0; r < 8; r++) { chr[r] = TestPlane(0, r, 0) | TestPlane(1, r, 0) << 8; chr[8 + r] = TestPlane(2, r, 0) | TestPlane(3, r, 0) << 8; }
        // a sprite cell: 16 rows of each plane, bit 15 the left pixel; each quarter its own test tile, the top left one the
        // character's (the same key: only the palette, a sprite palette, tells them apart)
        var cell = new int[64];
        for (int pl = 0; pl < 4; pl++)
            for (int r = 0; r < 16; r++)
                cell[pl * 16 + r] = TestPlane(pl, r & 7, (r >> 3) * 0x33) << 8 | TestPlane(pl, r & 7, (r >> 3) * 0x33 + 0x66);
        foreach (int vdc in superGrafx ? new[] { 1, 2 } : new[] { 1 })
        {
            Vram(vdc, 0, new int[0x8000]);
            Vram(vdc, 0x1000, chr);   // character 100h
            Vram(vdc, 0x1400, cell);  // sprite cell 50h
            Vram(vdc, 0x1440, cell);  // cell 51h, the right half of the wide sprite
        }
        foreach (var (row, col, entry) in new[] { (10, 10, 0x0100), (10, 12, 0x1100), (12, 10, 0x0100) })
            Vram(1, row * 32 + col, [entry]);
        // sprites (Y 64 = the display's first line, X 32 = its left edge): cell 50h, palette 0 / 1, in front
        int[] sat =
        [
            64 + 72, 32 + 160, 0x50 << 1, 0x80, 64 + 72, 32 + 176, 0x50 << 1, 0x881, 64 + 72, 32 + 192, 0x50 << 1, 0x8880,
            64 + 96, 32 + 160, 0x50 << 1, 0x981,
        ];
        var table = new int[256];
        sat.CopyTo(table, 0);
        for (int n = sat.Length / 4; n < 64; n++) table[n * 4] = 0x3F0; // the rest below the picture
        Vram(1, 0x7F00, table);
        Vdc(1, 0x13, 0x7F00); // DVSSR: the table is copied at the next vertical blank
        Vdc(1, 5, 0xC0);      // CR: background and sprites
        if (superGrafx)
        {
            Vram(2, 14 * 32 + 10, [0x2100]);
            Vdc(2, 5, 0x80);
            for (int r = 0; r < 2; r++) p.Write(0x1FE008 + r, 0x33); // VPC: both VDCs shown, VDC 1 in front
        }
        p.Write(0x1FE402, 0); p.Write(0x1FE403, 0); // VCE colour 0 on
        for (int k = 0; k < 512; k++) { int c = (k * 0x4B + 0x31) & 0x1FF; p.Write(0x1FE404, (byte)c); p.Write(0x1FE405, (byte)(c >> 8)); }
        return p;
    }

    static IConsoleCore LoadRom(byte[] data, string name, ConsoleSystem system)
    {
        var image = RomImage.Read(data, name, RomFiles.Extensions(system));
        if (system == ConsoleSystem.MegaDrive)
        {
            var m = new MdCore.Md();
            m.Load(image.Image, image.Name);
            return m;
        }
        var p = new PceCore.Pce { DiscardOutput = true };
        p.Load(image.Image, system == ConsoleSystem.SuperGrafx, image.Name);
        return p;
    }

    static IConsoleCore Snes(byte[] rom)
    {
        var s = new Snes();
        s.Load(rom);
        return s;
    }

    public static int Run(string[] args)
    {
        string roms = "testroms";
        string? keep = null;
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--testroms") roms = args[i + 1];
            if (args[i] == "--keep") keep = args[i + 1];
        }
        Case[] cases =
        [
            new("Super NES text (2 / 4 bpp)", "snes/gilyon/cputest/cputest-basic.sfc", 180, Snes, Tiles: Planar),
            new("Super NES 2 bpp map", "snes/peterlemon/PPU/BGMAP/8x8/2BPP/8x8BG1Map2BPP32x328PAL/8x8BG1Map2BPP32x328PAL.sfc", 60, Snes, Tiles: Planar),
            new("Super NES 8 bpp flipped tiles", "snes/peterlemon/PPU/BGMAP/8x8/8BPP/TileFlip/8x8BGMapTileFlip.sfc", 60, Snes, Tiles: Planar),
            new("Super NES mode 7", "snes/peterlemon/PPU/Mode7/RotZoom/RotZoom.sfc", 90, Snes, Tiles: Linear8),
            new("Super NES rings", "snes/peterlemon/PPU/Rings/Rings.sfc", 120, Snes, Tiles: Planar),
            new("Super NES sprites (built here)", "", 10, _ => Snes(SpriteRom()), Tiles: Planar, Aligned: true),
            new("Game Boy Advance hello (bitmap mode)", "gba/jsmolka/ppu/hello.gba", 120, Gba, NotTiles: true),
            new("Game Boy Advance flips and sprites (built here)", "", 10, _ => GbaScene(), Tiles: Gba, Aligned: true),
            new("Game Boy Advance stripes", "gba/jsmolka/ppu/stripes.gba", 120, Gba, Tiles: Gba),
            new("Game Boy Advance shades", "gba/jsmolka/ppu/shades.gba", 120, Gba, Tiles: Gba),
            new("Master System flips and sprites (built here)", "", 10, _ => SmsScene(SmsCore.SmsModel.MasterSystem), Tiles: Sega4, Aligned: true),
            new("Game Gear flips and sprites (built here)", "", 10, _ => SmsScene(SmsCore.SmsModel.GameGear), Tiles: Sega4, Aligned: true),
            new("Master System", "sms/vdptest/VDPTEST.sms", 120, rom => { var m = new SmsCore.Sms { DiscardOutput = true }; m.Load(rom, SmsCore.SmsModel.MasterSystem, "vdptest.sms"); return m; }, Tiles: Sega4),
            new("Game Gear", "sms/vdptest/VDPTEST.sms", 120, rom => { var m = new SmsCore.Sms { DiscardOutput = true }; m.Load(rom, SmsCore.SmsModel.GameGear, "vdptest.gg"); return m; }, Tiles: Sega4),
            new("Game Boy", "gb/acid2/dmg-acid2.gb", 60, rom => { var g = new GameBoy(); g.Load(rom, null); return g; }, Tiles: Planar),
            new("Game Boy Color", "gb/acid2/cgb-acid2.gbc", 60, rom => { var g = new GameBoy(); g.Load(rom, null); return g; }, Tiles: Planar),
            new("Mega Drive flips, planes and sprites (built here)", "", 10, _ => MdScene(), Tiles: Sega4Nibble, Aligned: true),
            new("Mega Drive 240p suite", "md/240p/240pSuite-1.21.bin", 240, rom => LoadRom(rom, "240pSuite-1.21.bin", ConsoleSystem.MegaDrive), Tiles: Sega4Nibble),
            new("Mega Drive Sonic", Path.Combine(RomSets, "Sega - Mega Drive - Genesis", "Sonic The Hedgehog (Japan, Europe, Korea) (En).zip"), 900,
                rom => LoadRom(rom, "Sonic The Hedgehog (Japan, Europe, Korea) (En).zip", ConsoleSystem.MegaDrive), Tiles: Sega4Nibble),
            new("PC Engine characters and sprites (built here)", "", 10, _ => PceScene(false), Tiles: Planar, Aligned: true),
            new("SuperGrafx two VDCs (built here)", "", 10, _ => PceScene(true), Tiles: Planar, Aligned: true),
            new("PC Engine Bonk", Path.Combine(RomSets, "NEC - PC Engine - TurboGrafx-16", "Bonk's Adventure (USA).zip"), 900,
                rom => LoadRom(rom, "Bonk's Adventure (USA).zip", ConsoleSystem.PcEngine), Tiles: Planar),
            new("SuperGrafx Daimakaimura", Path.Combine(RomSets, "NEC - PC Engine SuperGrafx", "Daimakaimura (Japan).zip"), 1200,
                rom => LoadRom(rom, "Daimakaimura (Japan).zip", ConsoleSystem.SuperGrafx), Tiles: Planar),
        ];
        string tmp = keep ?? Path.Combine(Path.GetTempPath(), "beamracer-hdtiletest-" + Environment.ProcessId);
        try
        {
            foreach (var (name, rom, frames) in new[] { ("NES spritecans", "spritecans-2011/spritecans.nes", 90), ("NES nestest", "other/nestest.nes", 30) })
            {
                string path = Path.Combine(roms, rom);
                if (!File.Exists(path)) { Console.WriteLine($"{name}: SKIP ({path} not found)"); continue; }
                int before = _fail;
                RunNes(name, path, frames, Path.Combine(tmp, string.Concat(name.Where(char.IsLetterOrDigit))));
                Console.WriteLine($"{name}: {(_fail == before ? "ok" : "FAILED")}");
            }
            foreach (var c in cases)
            {
                string path = Path.Combine(roms, c.Rom);
                if (c.Rom.Length > 0 && !File.Exists(path)) { Console.WriteLine($"{c.Name}: SKIP ({path} not found)"); continue; }
                int before = _fail;
                RunCase(c, c.Rom.Length > 0 ? File.ReadAllBytes(path) : [], Path.Combine(tmp, string.Concat(c.Name.Where(char.IsLetterOrDigit))));
                Console.WriteLine($"{c.Name}: {(_fail == before ? "ok" : "FAILED")}");
            }
            SystemsTell(tmp);
            SgxBothVdcs();
            MdShadow();
        }
        finally
        {
            if (keep == null && Directory.Exists(tmp)) Directory.Delete(tmp, true);
        }
        Console.WriteLine($"hdtiletest: {_checks - _fail}/{_checks} checks passed");
        return _fail == 0 ? 0 : 1;
    }

    /// <summary>Each core names its own system in a pack, and a pack made for another system is refused (the Mega Drive's and the
    /// PC Engine's tiles are both 32 bytes, so a pack of one would otherwise match the other's tiles).</summary>
    static void SystemsTell(string tmp)
    {
        int before = _fail;
        var md = (IHdTileCore)MdScene();
        var pce = (IHdTileCore)PceScene(false);
        var sgx = (IHdTileCore)PceScene(true);
        Check(md.HdPackSystem == "md" && pce.HdPackSystem == "pce" && sgx.HdPackSystem == "pce", $"system names: {md.HdPackSystem}, {pce.HdPackSystem}, {sgx.HdPackSystem}");
        foreach (var (core, other) in new[] { (md, "pce"), (pce, "md"), (sgx, "snes") })
        {
            string dir = Path.Combine(tmp, "other-" + other + "-" + core.HdPackSystem);
            Directory.CreateDirectory(dir);
            using (var f = File.Create(Path.Combine(dir, "t.png"))) PngWriter.WriteRgba(f, new uint[64], 8, 8);
            File.WriteAllText(Path.Combine(dir, "hires.txt"), $"<ver>108\n<scale>1\n<system>{other}\n<img>t.png\n<tile>0,{new string('0', 64)},00000000,0,0,1,Y\n");
            var pack = HdPack.Load(dir);
            bool refused = false;
            try { new HdTileSession(core, pack).Dispose(); }
            catch (InvalidDataException) { refused = true; pack.Dispose(); }
            Check(refused && core.HdTiles == null, $"a {other} pack is refused on the {core.HdPackSystem} core");
        }
        Console.WriteLine($"Packs of other systems refused: {(_fail == before ? "ok" : "FAILED")}");
    }

    /// <summary>Mega Drive shadow / highlight: a low-priority tile is drawn shadowed and records no tile (the console's colour is
    /// shown), the high-priority one is drawn at normal intensity and records its tile; the picture is the same with the capture on.</summary>
    static void MdShadow()
    {
        int before = _fail;
        var plain = Run(MdScene(shadow: true), 10, null);
        var core = MdScene(shadow: true);
        using var session = new HdTileSession((IHdTileCore)core, null);
        var shown = Run(core, 10, session);
        var c = session.Capture;
        int Block(int x0, int y0)
        {
            int n = 0;
            for (int y = y0; y < y0 + 8; y++) for (int x = x0; x < x0 + 8; x++) if (c.Tile[y * HdTileCapture.MaxW + x] >= 0) n++;
            return n;
        }
        int low = Block(80, 80), high = Block(144, 80);
        Check(plain.AsSpan().SequenceEqual(shown), "Mega Drive shadow / highlight: the picture is the same with the capture on");
        Check(c.Valid && low == 0 && high >= 32, $"Mega Drive shadow / highlight: the shadowed tile records {low} pixels, the high-priority one {high}");
        Console.WriteLine($"Mega Drive shadow / highlight: {(_fail == before ? "ok" : "FAILED")}");
    }

    /// <summary>On the SuperGrafx scene both VDCs' characters are captured where each is shown: VDC 1's at row 10, VDC 2's at row
    /// 14 (the display starts on the 8th row shown), each an 8 x 8 block of which the opaque pixels name a tile.</summary>
    static void SgxBothVdcs()
    {
        int before = _fail;
        var core = PceScene(true);
        using var session = new HdTileSession((IHdTileCore)core, null);
        Run(core, 10, session);
        var c = session.Capture;
        int Block(int x0, int y0)
        {
            int n = 0;
            for (int y = y0; y < y0 + 8; y++) for (int x = x0; x < x0 + 8; x++) if (c.Tile[y * HdTileCapture.MaxW + x] >= 0) n++;
            return n;
        }
        int vdc1 = Block(80, 88), vdc2 = Block(80, 120);
        Check(c.Valid && vdc1 >= 32 && vdc2 >= 32, $"SuperGrafx: VDC 1's character captured at {vdc1} of 64 pixels, VDC 2's at {vdc2}");
        int t1 = c.Tile[88 * HdTileCapture.MaxW + 80], t2 = c.Tile[120 * HdTileCapture.MaxW + 80];
        Check(t1 >= 0 && t2 >= 0 && c.Tiles[t1].Key == c.Tiles[t2].Key && c.Tiles[t1].Palette != c.Tiles[t2].Palette,
            "SuperGrafx: the same character on both VDCs has one key and each its own palette");
        Console.WriteLine($"SuperGrafx both VDCs: {(_fail == before ? "ok" : "FAILED")}");
    }

    static uint[] Run(IConsoleCore core, int frames, HdTileSession? session)
    {
        for (int f = 0; f < frames; f++)
        {
            core.RunFrame();
            session?.AfterFrame(core.FrameBuffer, core.FrameWidth);
        }
        return core.FrameBuffer.AsSpan(0, core.FrameWidth * core.FrameHeight).ToArray();
    }

    static void RunCase(Case c, byte[] rom, string dir)
    {
        // 1. no change to the console
        var plainCore = c.Make(rom);
        var plain = Run(plainCore, c.Frames, null);
        int w = plainCore.FrameWidth, h = plainCore.FrameHeight;
        var core = c.Make(rom);
        var rec = new HdTileSession((IHdTileCore)core, null);
        rec.StartRecording(2);
        var withCapture = Run(core, c.Frames, rec);
        Check(plain.AsSpan().SequenceEqual(withCapture), $"{c.Name}: the picture is the same with the capture on");
        if (c.NotTiles)
        {
            Check(!rec.Capture.Valid && !rec.Render(core.FrameBuffer, w, h, new uint[HdTileCapture.MaxW * 240], HdTileCapture.MaxW), $"{c.Name}: a bitmap frame is not captured");
            Check(rec.StopRecording()!.Count == 0, $"{c.Name}: nothing recorded from a bitmap frame");
            rec.Dispose();
            return;
        }
        Check(rec.Capture.Valid && rec.Capture.W == w && rec.Capture.H == h, $"{c.Name}: a {w}x{h} frame was captured");
        if (!rec.Capture.Valid) return;
        int captured = 0;
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) if (rec.Capture.Tile[y * HdTileCapture.MaxW + x] >= 0) captured++;
        Check(captured >= 128, $"{c.Name}: tiles recorded at {captured} of {w * h} pixels");
        if (c.Aligned)
        {
            int bad = 0, hFlipped = 0, vFlipped = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * HdTileCapture.MaxW + x, ofs = rec.Capture.Ofs[i];
                    if (rec.Capture.Tile[i] < 0) continue;
                    bool hf = (ofs & 0x40) != 0, vf = (ofs & 0x80) != 0;
                    if (hf) hFlipped++;
                    if (vf) vFlipped++;
                    if ((hf ? 7 - (ofs & 7) : ofs & 7) != (x & 7) || (vf ? 7 - (ofs >> 3 & 7) : ofs >> 3 & 7) != (y & 7)) bad++;
                }
            Check(bad == 0 && hFlipped > 0 && vFlipped > 0,
                $"{c.Name}: each pixel's column, row and flips agree with its place on the grid ({bad} differ; {hFlipped} / {vFlipped} flipped)");
        }

        // 2. the recorded pack composes the original picture
        string full = Path.Combine(dir, "full");
        if (Directory.Exists(full)) Directory.Delete(full, true);
        int count = rec.StopRecording()!.Save(full);
        Check(count > 0, $"{c.Name}: {count} tiles recorded");
        var target = PickTile(rec.Capture);
        rec.Dispose();
        Check(((IHdTileCore)core).HdTiles == null, $"{c.Name}: the capture is off after the session");
        var (pack, outFull, cap) = Compose(c, rom, full);
        Check(pack.SystemName == ((IHdTileCore)core).HdPackSystem && pack.Scale == 2, $"{c.Name}: hires.txt names the system and scale");
        Check(outFull != null && SameAsUpscaled(outFull, plain, w, h, 2, cap) == 0, $"{c.Name}: the recorded pack draws the original picture");
        if (c.Tiles != null)
        {
            int conflicts = CheckLayout(full, c.Tiles, out int compared);
            Check(compared > 0 && conflicts == 0, $"{c.Name}: recorded pixels match their tiles' bytes ({conflicts} of {compared} differ)");
        }

        // 3. one tile replaced
        Check(target.Count > 0, $"{c.Name}: a tile to replace ({target.Count} pixels, {target.Hex[..Math.Min(16, target.Hex.Length)]}...)");
        if (target.Count == 0) return;
        string one = Path.Combine(dir, "one");
        Directory.CreateDirectory(one);
        const int S = 3;
        var marker = new uint[8 * S * 8 * S];
        for (int y = 0; y < 8 * S; y++) for (int x = 0; x < 8 * S; x++) marker[y * 8 * S + x] = Marker(x, y);
        using (var f = File.Create(Path.Combine(one, "marker.png"))) PngWriter.WriteRgba(f, marker, 8 * S, 8 * S);
        File.WriteAllText(Path.Combine(one, "hires.txt"),
            $"<ver>108\n<scale>{S}\n<system>{pack.SystemName}\n<img>marker.png\n<tile>0,{target.Hex},{target.Palette:X8},0,0,1,N\n");
        var (_, outOne, cap1) = Compose(c, rom, one);
        if (outOne == null) { Check(false, $"{c.Name}: the one-tile pack composed"); return; }
        int replaced = 0, wrong = 0, other = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int t = cap1.Tile[y * HdTileCapture.MaxW + x];
                bool isTarget = t >= 0 && cap1.Tiles[t].Key == target.Key && cap1.Tiles[t].Palette == target.Palette;
                int ofs = cap1.Ofs[y * HdTileCapture.MaxW + x];
                for (int sy = 0; sy < S; sy++)
                    for (int sx = 0; sx < S; sx++)
                    {
                        uint got = outOne[(y * S + sy) * Stride(w) * S + x * S + sx];
                        if (isTarget)
                        {
                            int ix = (ofs & 7) * S + ((ofs & 0x40) != 0 ? S - 1 - sx : sx), iy = (ofs >> 3 & 7) * S + ((ofs & 0x80) != 0 ? S - 1 - sy : sy);
                            if (got != Marker(ix, iy)) wrong++;
                        }
                        else if (got != plain[y * w + x]) other++;
                    }
                if (isTarget) replaced++;
            }
        Check(replaced > 0 && replaced == target.Count, $"{c.Name}: the replacement is drawn at {replaced} pixels (the tile is at {target.Count})");
        Check(wrong == 0, $"{c.Name}: the replacement's pixels are exact ({wrong} wrong)");
        Check(other == 0, $"{c.Name}: nothing else changed ({other} other pixels differ)");
    }

    // ------------------------------------------------------------------ the NES: Record HD pack on the PPU's own capture

    static NesCore.Nes BootNes(string path)
    {
        var nes = new NesCore.Nes();
        nes.LoadCartridge(NesCore.Cartridge.Load(nes, path));
        return nes;
    }

    static void RunNes(string name, string path, int frames, string dir)
    {
        var plainNes = BootNes(path);
        for (int f = 0; f < frames; f++) plainNes.RunFrame();
        var plain = (uint[])plainNes.Ppu.FrameBuffer.Clone();
        var nes = BootNes(path);
        var cap = new HdFrameInfo();
        nes.Ppu.HdCapture = cap;
        var rec = new HdPackRecorder("nes", 2);
        for (int f = 0; f < frames; f++) { nes.RunFrame(); rec.FeedNes(cap, nes.Ppu.FrameBuffer); }
        Check(plain.AsSpan().SequenceEqual(nes.Ppu.FrameBuffer), $"{name}: the picture is the same with the capture on");
        string full = Path.Combine(dir, "full");
        if (Directory.Exists(full)) Directory.Delete(full, true);
        int count = rec.Save(full);
        Check(count > 0, $"{name}: {count} tiles recorded");
        Check(!File.ReadAllText(Path.Combine(full, "hires.txt")).Contains("<system>", StringComparison.Ordinal), $"{name}: a NES recording is a plain Mesen pack");
        // the background tile drawn at the most pixels under a tenth of the picture
        var counts = new Dictionary<(HdTileKey, uint), (int N, int T)>();
        for (int p = 0; p < 256 * 240; p++)
        {
            int t = HdPackRecorder.NesTileAt(cap, p, out _);
            if (t < 0 || cap.Tiles[t].Sprite) continue;
            var k = (cap.Tiles[t].Key, cap.Tiles[t].Palette);
            counts[k] = counts.TryGetValue(k, out var v) ? (v.N + 1, v.T) : (1, t);
        }
        var best = counts.Where(kv => kv.Value.N >= 24 && kv.Value.N < 256 * 240 / 10).OrderByDescending(kv => kv.Value.N).FirstOrDefault();
        var outFull = ComposeNes(path, frames, full, out _);
        Check(outFull != null && SameAsUpscaled(outFull, plain, 256, 240, 2, null) == 0, $"{name}: the recorded pack draws the original picture");
        Check(best.Value.N > 0, $"{name}: a background tile to replace");
        if (best.Value.N == 0) return;
        var (key, pal) = best.Key;
        string one = Path.Combine(dir, "one");
        Directory.CreateDirectory(one);
        const int S = 3;
        var marker = new uint[8 * S * 8 * S];
        for (int y = 0; y < 8 * S; y++) for (int x = 0; x < 8 * S; x++) marker[y * 8 * S + x] = Marker(x, y);
        using (var f = File.Create(Path.Combine(one, "marker.png"))) PngWriter.WriteRgba(f, marker, 8 * S, 8 * S);
        File.WriteAllText(Path.Combine(one, "hires.txt"), $"<ver>108\n<scale>{S}\n<img>marker.png\n<tile>0,{key},{pal:X8},0,0,1,N\n");
        var outOne = ComposeNes(path, frames, one, out var c1);
        if (outOne == null) { Check(false, $"{name}: the one-tile pack composed"); return; }
        // the NES compositor replaces a background tile's whole 8 x 8 (its transparent pixels too), under the sprites in front
        int replaced = 0, wrong = 0, other = 0;
        for (int y = 0; y < 240; y++)
            for (int x = 0; x < 256; x++)
            {
                int p = y * 256 + x, bg = c1.BgTile[p];
                int shown = HdPackRecorder.NesTileAt(c1, p, out _);
                bool front = shown >= 0 && c1.Tiles[shown].Sprite;
                bool isTarget = bg >= 0 && c1.Tiles[bg].Key == key && c1.Tiles[bg].Palette == pal && !front;
                int ofs = c1.BgOfs[p];
                for (int sy = 0; sy < S; sy++)
                    for (int sx = 0; sx < S; sx++)
                    {
                        uint got = outOne[(y * S + sy) * 256 * S + x * S + sx];
                        if (isTarget) { if (got != Marker((ofs & 7) * S + sx, (ofs >> 3 & 7) * S + sy)) wrong++; }
                        else if (got != plain[p]) other++;
                    }
                if (isTarget) replaced++;
            }
        Check(replaced > 0, $"{name}: the replacement is drawn at {replaced} pixels");
        Check(wrong == 0, $"{name}: the replacement's pixels are exact ({wrong} wrong)");
        Check(other == 0, $"{name}: nothing else changed ({other} other pixels differ)");
    }

    static uint[]? ComposeNes(string path, int frames, string dir, out HdFrameInfo cap)
    {
        var pack = HdPack.Load(dir);
        Check(pack.Warnings.Count == 0, $"NES {Path.GetFileName(dir)} pack loads without warnings ({string.Join("; ", pack.Warnings.Take(2))})");
        var nes = BootNes(path);
        var session = new HdPackSession(nes, pack);
        for (int f = 0; f < frames; f++) nes.RunFrame();
        var output = new uint[session.OutW * session.OutH];
        bool ok = session.Render(output);
        cap = session.Capture;
        session.Dispose();
        return ok ? output : null;
    }

    static uint Marker(int x, int y) => 0xFF000000u | (uint)(x * 10 + 5) << 16 | (uint)(y * 10 + 5) << 8 | 0xA5;

    sealed record Target(HdTileKey Key, uint Palette, string Hex, int Count);

    /// <summary>A tile drawn at a few dozen pixels or more but under a tenth of the picture (a letter, not the blank tile).</summary>
    static Target PickTile(HdTileCapture c)
    {
        var counts = new Dictionary<(HdTileKey, uint), (int N, int T)>();
        for (int y = 0; y < c.H; y++)
            for (int x = 0; x < c.W; x++)
            {
                int t = c.Tile[y * HdTileCapture.MaxW + x];
                if (t < 0) continue;
                var k = (c.Tiles[t].Key, c.Tiles[t].Palette);
                counts[k] = counts.TryGetValue(k, out var v) ? (v.N + 1, v.T) : (1, t);
            }
        var best = counts.Where(kv => kv.Value.N >= 24 && kv.Value.N < c.W * c.H / 10).OrderByDescending(kv => kv.Value.N).FirstOrDefault();
        if (best.Value.N == 0) best = counts.Where(kv => kv.Value.N < c.W * c.H * 9 / 10).OrderByDescending(kv => kv.Value.N).FirstOrDefault();
        if (best.Value.N == 0) return new Target(default, 0, "", 0);
        ref var r = ref c.Tiles[best.Value.T];
        return new Target(r.Key, r.Palette, Convert.ToHexString(c.Data, r.DataOfs, r.DataLen), best.Value.N);
    }

    /// <summary>Output columns per scale step for a picture <paramref name="w"/> wide: 256, or the picture's width when wider (as the hosts compose).</summary>
    static int Stride(int w) => Math.Max(256, w);

    /// <summary>Runs the case with the pack in <paramref name="dir"/> and composes its last frame (rows of <see cref="Stride"/> x scale).</summary>
    static (HdPack Pack, uint[]? Out, HdTileCapture Cap) Compose(Case c, byte[] rom, string dir)
    {
        var pack = HdPack.Load(dir);
        Check(pack.Warnings.Count == 0, $"{c.Name}: {Path.GetFileName(dir)} pack loads without warnings ({string.Join("; ", pack.Warnings.Take(2))})");
        var core = c.Make(rom);
        using var session = new HdTileSession((IHdTileCore)core, pack);
        Run(core, c.Frames, session);
        int s = session.Scale, stride = Stride(core.FrameWidth) * s;
        var output = new uint[stride * 240 * s];
        bool ok = session.Render(core.FrameBuffer, core.FrameWidth, core.FrameHeight, output, stride);
        return (pack, ok ? output : null, session.Capture);
    }

    /// <summary>Output pixels that differ from the console picture scaled up.</summary>
    static int SameAsUpscaled(uint[] output, uint[] frame, int w, int h, int s, HdTileCapture? cap)
    {
        int diff = 0;
        for (int y = 0; y < h * s; y++)
            for (int x = 0; x < w * s; x++)
                if (output[y * Stride(w) * s + x] != frame[y / s * w + x / s]) diff++;
        if (diff > 0) Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {diff} pixels differ ({cap?.TileCount} instances)"));
        return diff;
    }
}
