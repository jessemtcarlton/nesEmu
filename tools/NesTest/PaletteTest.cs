using System.IO.Compression;
using System.Text;
using NesCore;

/// <summary>
/// "palettetest [outDir]": dumps every built-in palette as a PNG swatch (64 colours x 8 emphasis rows) and checks .pal
/// loading (192 and 1536 bytes), the generated NTSC palette's structure, and the RGB palette tables.
/// "pc10test": synthetic PlayChoice-10 / Vs. System images: header parsing, RGB palette selection, emphasis on RGB PPUs.
/// </summary>
static class PaletteTest
{
    static int _fail, _pass;
    static void Check(bool ok, string what) { if (ok) _pass++; else { _fail++; Console.WriteLine("FAIL: " + what); } }
    static int R(uint c) => (int)(c >> 16) & 255;
    static int G(uint c) => (int)(c >> 8) & 255;
    static int B(uint c) => (int)c & 255;
    static double Luma(uint c) => 0.299 * R(c) + 0.587 * G(c) + 0.114 * B(c);

    public static int Run(string[] a)
    {
        string? outDir = a.Length > 1 ? a[1] : null;
        if (outDir != null) Directory.CreateDirectory(outDir);
        for (int id = 0; id < Palettes.Custom; id++)
        {
            var t = Palettes.Build(id, NtscParams.Default);
            Check(t.Length == 512, $"{Palettes.Names[id]}: 512 entries");
            Check(t.All(c => (c >> 24) == 0xFF), $"{Palettes.Names[id]}: opaque");
            if (outDir != null) SwatchPng(t, Path.Combine(outDir, $"palette{id}_{Slug(Palettes.Names[id])}.png"));
        }

        // default palette is unchanged
        var def = Palettes.Build(Palettes.Default, NtscParams.Default);
        Check(def[0] == 0xFF666666 && def[0x30] == 0xFFFFFEFF && def[0x16] == 0xFFB53120, "default colours");
        Check(Palettes.ActiveId == Palettes.Default && Ppu.SystemPalette[0x16] == 0xFFB53120, "default active at start");

        // generated NTSC palette: structure
        var n = Palettes.Build(Palettes.Ntsc, NtscParams.Default);
        if (Environment.GetEnvironmentVariable("PALDUMP") != null)
            for (int i = 0; i < 16; i++) Console.WriteLine($"${0x10 + i:X2} ntsc {n[0x10 + i]:X8}  default {def[0x10 + i]:X8}");
        Check(Luma(n[0x0D]) <= Luma(n[0x00]) && Luma(n[0x00]) < Luma(n[0x10]) && Luma(n[0x10]) < Luma(n[0x20]) && Luma(n[0x20]) <= Luma(n[0x30]), "ntsc: luma rows ascend");
        Check(n[0x30] >> 8 == 0xFFFFFF || (R(n[0x30]) > 235 && G(n[0x30]) > 235 && B(n[0x30]) > 235), "ntsc: $30 near white");
        Check(R(n[0x0F]) < 12 && G(n[0x0F]) < 12 && B(n[0x0F]) < 12, "ntsc: $0F black");
        Check(Math.Abs(R(n[0x10]) - B(n[0x10])) < 4 && Math.Abs(R(n[0x10]) - G(n[0x10])) < 4, "ntsc: greys are grey");
        Check(B(n[0x12]) > R(n[0x12]) && B(n[0x12]) > G(n[0x12]), "ntsc: $12 blue");
        Check(R(n[0x16]) > G(n[0x16]) + 40 && R(n[0x16]) > B(n[0x16]) + 40, "ntsc: $16 red");
        Check(G(n[0x1A]) > R(n[0x1A]) + 30 && G(n[0x1A]) > B(n[0x1A]) + 30, "ntsc: $1A green");
        Check(G(n[0x1C]) > R(n[0x1C]) + 30 && B(n[0x1C]) > R(n[0x1C]) + 30, "ntsc: $1C cyan");
        Check(R(n[0x18]) > B(n[0x18]) + 30 && G(n[0x18]) > B(n[0x18]) + 30, "ntsc: $18 olive/yellow");
        // emphasis: red emphasis on a grey pushes red up relative to the others, etc.
        for (int e = 1; e <= 4; e *= 2)
        {
            uint c = n[(e << 6) | 0x20], g0 = n[0x20];
            int ch = e == 1 ? R(c) - R(g0) : e == 2 ? G(c) - G(g0) : B(c) - B(g0);
            int o1 = e == 1 ? G(c) - G(g0) : e == 2 ? R(c) - R(g0) : R(c) - R(g0);
            int o2 = e == 1 ? B(c) - B(g0) : e == 2 ? B(c) - B(g0) : G(c) - G(g0);
            Check(ch > o1 && ch > o2 && o1 < 0 && o2 < 0, $"ntsc: emphasis bit {e} shifts grey toward its channel ({ch},{o1},{o2})");
        }
        var n2 = Palettes.BuildNtsc(new NtscParams { Hue = 0, Saturation = 0, Brightness = 0, Contrast = 1, Gamma = 1 });
        Check(Math.Abs(R(n2[0x16]) - G(n2[0x16])) < 4 && Math.Abs(G(n2[0x16]) - B(n2[0x16])) < 4, "ntsc: saturation 0 is grey");
        var n3 = Palettes.BuildNtsc(new NtscParams { Hue = 30, Saturation = 1, Brightness = 0, Contrast = 1, Gamma = 1 });
        Check(n3[0x16] != n[0x16], "ntsc: hue changes colours");

        // RGB palettes
        var rgb = Palettes.Build(Palettes.Rgb2C03, NtscParams.Default);
        Check(rgb[0x00] == 0xFF6D6D6D, "2C03 $00 = 333 -> 109");           // 3*255/7 = 109 = 0x6D
        Check(rgb[0x30] == 0xFFFFFFFF, "2C03 $30 white");
        Check(rgb[0x16] == 0xFFFF0000 || R(rgb[0x16]) == 255, "2C03 $16 = 700 -> R 255");
        Check(rgb[0x0F] == 0xFF000000, "2C03 $0F black");
        Check(rgb[(1 << 6) | 0x0F] == 0xFFFF0000 && rgb[(2 << 6) | 0x0F] == 0xFF00FF00 && rgb[(4 << 6) | 0x0F] == 0xFF0000FF, "RGB emphasis sets channel full");
        Check(rgb[(7 << 6) | 0x00] == 0xFFFFFFFF, "RGB all emphasis -> white");
        var r4 = Palettes.Build(Palettes.Rgb2C04_1, NtscParams.Default);
        Check(r4[0x00] == Pack(7, 5, 5) && r4[0x08] == 0xFFFFFFFF, "2C04-0001 $00=755 $08=777");
        var r4b = Palettes.Build(Palettes.Rgb2C04_4, NtscParams.Default);
        Check(r4b[0x00] == Pack(4, 3, 0) && r4b[0x3F] == Pack(1, 2, 0), "2C04-0004 $00=430 $3F=120");

        // .pal loading
        var p192 = new byte[192];
        for (int i = 0; i < 64; i++) { p192[i * 3] = (byte)i; p192[i * 3 + 1] = (byte)(255 - i); p192[i * 3 + 2] = 0x80; }
        Palettes.LoadPal(p192);
        Palettes.Select(Palettes.Custom);
        Check(Palettes.ActiveId == Palettes.Custom && Ppu.SystemPalette[5] == 0xFF05FA80, "192-byte .pal -> 64 colours");
        var t192 = Palettes.ParsePal(p192);
        Check(t192[5] == 0xFF05FA80 && t192[(1 << 6) | 5] != t192[5], "192-byte .pal gets approximate emphasis");
        var p1536 = new byte[1536];
        for (int i = 0; i < 512; i++) { p1536[i * 3] = (byte)(i & 255); p1536[i * 3 + 1] = (byte)(i >> 8); p1536[i * 3 + 2] = (byte)(i * 7); }
        Palettes.LoadPal(p1536);
        Palettes.Select(Palettes.Custom);
        var t1536 = Palettes.Build(Palettes.Custom, NtscParams.Default);
        Check(t1536[300] == (0xFF000000u | (300 & 255) << 16 | 1 << 8 | unchecked((byte)(300 * 7))) && t1536[511] == (0xFF000000u | 255u << 16 | 1u << 8 | unchecked((byte)(511 * 7))), "1536-byte .pal exact 512 entries");
        Check(Palettes.ActiveTable[300] == t1536[300], "custom palette applied to the PPU table");
        bool threw = false;
        try { Palettes.LoadPal(new byte[100]); } catch (InvalidDataException) { threw = true; }
        Check(threw, "bad .pal size rejected");
        Check(Palettes.ToPal(t1536).AsSpan().SequenceEqual(p1536), "ToPal round trip");
        Palettes.Select(Palettes.Default);
        Check(Palettes.ActiveTable[0x16] == 0xFFB53120 && Ppu.SystemPalette[0x16] == 0xFFB53120, "back to default");

        Console.WriteLine($"palettetest: {_pass} passed, {_fail} failed" + (outDir != null ? $" (swatches in {outDir})" : ""));
        return _fail == 0 ? 0 : 1;
    }

    static uint Pack(int r, int g, int b) => 0xFF000000u | (uint)(((255 * r + 3) / 7) << 16) | (uint)(((255 * g + 3) / 7) << 8) | (uint)((255 * b + 3) / 7);

    static string Slug(string s) => new string(s.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray()).Trim('_');

    // ---------------- pc10test ----------------

    static byte[] MakeRom(byte f7, byte b13, int prg16, int chr8, int mapper, bool pc10Trailer, bool nes2)
    {
        int trailer = pc10Trailer ? 8192 + 32 : 0;
        var d = new byte[16 + prg16 * 0x4000 + chr8 * 0x2000 + trailer];
        d[0] = (byte)'N'; d[1] = (byte)'E'; d[2] = (byte)'S'; d[3] = 0x1A;
        d[4] = (byte)prg16; d[5] = (byte)chr8;
        d[6] = (byte)((mapper & 0xF) << 4);
        d[7] = (byte)((mapper & 0xF0) | f7 | (nes2 ? 0x08 : 0));
        d[13] = b13;
        int o = 16;
        for (int i = 0; i < prg16 * 0x4000; i++) d[o + i] = 0xEA;  // NOP fill
        o += prg16 * 0x4000;
        for (int i = 0; i < chr8 * 0x2000; i++) d[o + i] = (byte)(0x11 + (i & 0x0F));
        o += chr8 * 0x2000;
        if (pc10Trailer)
        {
            for (int i = 0; i < 8192; i++) d[o + i] = 0xC0;
            for (int i = 0; i < 32; i++) d[o + 8192 + i] = (byte)(0xA0 + i);
        }
        return d;
    }

    public static int RunPc10()
    {
        _pass = _fail = 0;
        // --- PlayChoice-10, iNES 1.0 (flag 7 bit 1), NROM 32K PRG + 8K CHR + INST-ROM + PROM
        {
            var nes = new Nes();
            var c = Cartridge.FromBytes(nes, MakeRom(0x02, 0, 2, 1, 0, true, false));
            Check(c.Console == ConsoleType.PlayChoice10, "pc10: console type");
            Check(c.Prg.Length == 0x8000 && c.Chr.Length == 0x2000 && !c.ChrIsRam, "pc10: PRG/CHR sizes exclude trailer");
            Check(c.MapperNumber == 0, "pc10: mapper");
            Check(c.InstRom != null && c.InstRom.Length == 8192 && c.InstRom[0] == 0xC0 && c.InstRom[8191] == 0xC0, "pc10: INST-ROM parsed");
            Check(c.PRom != null && c.PRom[0] == 0xA0 && c.PRom[31] == 0xBF, "pc10: PROM parsed");
            Check(c.Chr[0] == 0x11 && c.Chr[0x1FFF] == (byte)(0x11 + 15), "pc10: CHR intact");
            Check(c.Prg[0] == 0xEA && c.Prg[0x7FFF] == 0xEA, "pc10: PRG intact");
            nes.LoadCartridge(c);
            nes.RunFrame(); // pixel 0 is drawn during the power-on reset sequence
            Check(nes.Ppu.IsRgb, "pc10: RGB PPU selected");
            Check(nes.Mapper.CpuRead(0x8000) == 0xEA && nes.Mapper.ChrRead(0x0001) == 0x12, "pc10: mapper sees PRG/CHR only");
            // palette: user selection must not affect an RGB PPU
            Palettes.Select(Palettes.Ntsc);
            nes.Ppu.PaletteRam[0] = 0x00;
            Check(nes.Ppu.Colorize(0x00) == 0xFF6D6D6D && nes.Ppu.Colorize(0x30) == 0xFFFFFFFF, "pc10: 2C03 colours, user palette ignored");
            // emphasis through the real register path -> frame buffer
            nes.Ppu.WriteRegister(0x2001, 0x00);
            nes.Ppu.PaletteRam[0] = 0x0F;
            nes.Ppu.WriteRegister(0x2001, 0x20);  // red emphasis, rendering off
            nes.RunFrame();
            Check(nes.Ppu.FrameBuffer[0] == 0xFFFF0000, $"pc10: red emphasis on black -> pure red (got {nes.Ppu.FrameBuffer[0]:X8})");
            nes.Ppu.WriteRegister(0x2001, 0xC0);  // green + blue emphasis
            nes.RunFrame();
            Check(nes.Ppu.FrameBuffer[0] == 0xFF00FFFF, $"pc10: green+blue emphasis -> cyan (got {nes.Ppu.FrameBuffer[0]:X8})");
            nes.Ppu.PaletteRam[0] = 0x16;
            nes.Ppu.WriteRegister(0x2001, 0x40); // PAL-style swap does not apply (NTSC): bit 6 = green
            nes.RunFrame();
            Check(nes.Ppu.FrameBuffer[0] == 0xFFFFFF00, $"pc10: green emphasis on 700 -> yellow (got {nes.Ppu.FrameBuffer[0]:X8})");
            Palettes.Select(Palettes.Default);
            // regular PPU still dims on emphasis
            var nes2 = new Nes();
            nes2.LoadCartridge(Cartridge.FromBytes(nes2, MakeRom(0, 0, 2, 1, 0, false, false)));
            Check(!nes2.Ppu.IsRgb, "plain NES: composite PPU");
            nes2.RunFrame();
            nes2.Ppu.PaletteRam[0] = 0x30; nes2.Ppu.WriteRegister(0x2001, 0x20); nes2.RunFrame();
            Check(nes2.Ppu.FrameBuffer[0] != 0xFFFFFEFF && R(nes2.Ppu.FrameBuffer[0]) > G(nes2.Ppu.FrameBuffer[0]), "plain NES: emphasis dims the other channels");
        }
        // --- PlayChoice-10, NES 2.0 (console type 2) with CHR RAM-less trailer; and file without PROM
        {
            var nes = new Nes();
            var c = Cartridge.FromBytes(nes, MakeRom(0x02, 0, 1, 1, 0, true, true));
            Check(c.IsNes20 && c.Console == ConsoleType.PlayChoice10 && c.Prg.Length == 0x4000 && c.Chr.Length == 0x2000 && c.InstRom != null, "pc10 nes2.0 header");
            var d = MakeRom(0x02, 0, 1, 1, 0, false, false);
            var c2 = Cartridge.FromBytes(nes, d);
            Check(c2.Console == ConsoleType.PlayChoice10 && c2.InstRom == null && c2.PRom == null, "pc10 without INST-ROM tolerated");
            // a PC10 ROM with mapper 1 (MMC1) still gets the right mapper
            var c3 = Cartridge.FromBytes(nes, MakeRom(0x02, 0, 4, 2, 1, true, false));
            Check(c3.MapperNumber == 1 && c3.Prg.Length == 0x10000 && c3.Chr.Length == 0x4000 && c3.InstRom![5] == 0xC0, "pc10 MMC1 sizes");
        }
        // --- Vs. System
        {
            var nes = new Nes();
            // NES 2.0, console type 1, PPU type 3 = RP2C04-0002 ($00 = 000 black, $01 = 750)
            var c = Cartridge.FromBytes(nes, MakeRom(0x01, 0x03, 2, 1, 0, false, true));
            Check(c.Console == ConsoleType.VsSystem && c.VsPpuType == 3, "vs: console + ppu type");
            nes.LoadCartridge(c);
            Check(nes.Ppu.IsRgb && nes.Ppu.Colorize(0x01) == Pack(7, 5, 0) && nes.Ppu.Colorize(0x00) == 0xFF000000, "vs: 2C04-0002 palette");
            Check(nes.Vs != null, "vs: front panel present");
            nes.Vs!.Dip = 0xA5;
            nes.Vs.SetCoin(0, true);
            nes.Vs.Service = true;
            // read through the CPU bus
            byte r16 = ReadBus(nes, 0x4016), r17 = ReadBus(nes, 0x4017);
            Check((r16 & 0x04) != 0 && ((r16 >> 3) & 3) == (0xA5 & 3) && (r16 & 0x20) != 0 && (r16 & 0x40) == 0, $"vs: $4016 coin/service/dip bits ({r16:X2})");
            Check((r17 & 0xFC) == (0xA5 & 0xFC), $"vs: $4017 dip bits ({r17:X2})");
            nes.Vs.SetCoin(0, false);
            r16 = ReadBus(nes, 0x4016);
            Check((r16 & 0x20) == 0, "vs: coin released");
            // 2C05 (type 8): swaps $2000/$2001
            var c5 = Cartridge.FromBytes(nes, MakeRom(0x01, 0x08, 2, 1, 0, false, true));
            nes.LoadCartridge(c5);
            nes.Ppu.WriteRegister(0x2001, 0x90);
            Check(nes.Ppu.Ctrl == 0x90, "vs: 2C05 swaps $2000/$2001");
            // iNES 1.0 Vs. falls back to the 2C03 table
            var c6 = Cartridge.FromBytes(nes, MakeRom(0x01, 0, 2, 1, 0, false, false));
            nes.LoadCartridge(c6);
            Check(c6.Console == ConsoleType.VsSystem && nes.Ppu.Colorize(0x00) == 0xFF6D6D6D, "vs: iNES 1.0 -> 2C03 fallback");
            // mapper 99: 40K PRG, 16K CHR, $4016 bit 2 switches
            var d99 = MakeRom(0x01, 0x00, 3, 2, 99, false, false);
            Array.Clear(d99, 16, 0xC000);
            d99[16] = 1; d99[16 + 0x8000] = 2;
            d99[16 + 0xC000] = 0x31; d99[16 + 0xC000 + 0x2000] = 0x32;
            var c99 = Cartridge.FromBytes(nes, d99);
            nes.LoadCartridge(c99);
            Check(nes.Mapper.Name == "Vs. System", "vs: mapper 99 present");
            Check(nes.Mapper.CpuRead(0x8000) == 1, "mapper99: PRG page 0");
            Check(nes.Mapper.ChrRead(0) == 0x31, "mapper99: CHR bank 0");
            nes.Mapper.Write4016(4);
            Check(nes.Mapper.CpuRead(0x8000) == 2 && nes.Mapper.ChrRead(0) == 0x32, "mapper99: bit 2 selects PRG page 4 and CHR bank 1");
        }
        Console.WriteLine($"pc10test: {_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }

    static byte ReadBus(Nes nes, ushort addr)
    {
        var m = typeof(Nes).GetMethod("ReadBus", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        return (byte)m.Invoke(nes, new object[] { addr })!;
    }

    // ---------------- PNG ----------------

    static void SwatchPng(uint[] t, string path)
    {
        const int cell = 16, w = 64 * cell, h = 8 * cell;
        var px = new uint[w * h];
        for (int e = 0; e < 8; e++)
            for (int i = 0; i < 64; i++)
                for (int y = 0; y < cell; y++)
                    for (int x = 0; x < cell; x++) px[(e * cell + y) * w + i * cell + x] = t[(e << 6) | i];
        WritePng(px, w, h, path);
    }

    public static void WritePng(uint[] argb, int w, int h, string path)
    {
        var raw = new byte[h * (w * 3 + 1)];
        int o = 0;
        for (int y = 0; y < h; y++)
        {
            raw[o++] = 0;
            for (int x = 0; x < w; x++) { uint c = argb[y * w + x]; raw[o++] = (byte)(c >> 16); raw[o++] = (byte)(c >> 8); raw[o++] = (byte)c; }
        }
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, true)) z.Write(raw);
        using var fs = File.Create(path);
        fs.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        var ihdr = new byte[13];
        BE(ihdr, 0, (uint)w); BE(ihdr, 4, (uint)h); ihdr[8] = 8; ihdr[9] = 2;
        Chunk(fs, "IHDR", ihdr); Chunk(fs, "IDAT", ms.ToArray()); Chunk(fs, "IEND", Array.Empty<byte>());
    }

    static void BE(byte[] b, int i, uint v) { b[i] = (byte)(v >> 24); b[i + 1] = (byte)(v >> 16); b[i + 2] = (byte)(v >> 8); b[i + 3] = (byte)v; }

    static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; BE(len, 0, (uint)data.Length); s.Write(len);
        var td = new byte[4 + data.Length]; Encoding.ASCII.GetBytes(type).CopyTo(td, 0); data.CopyTo(td, 4);
        s.Write(td);
        uint crc = 0xFFFFFFFF;
        foreach (byte x in td) { crc ^= x; for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1; }
        var cb = new byte[4]; BE(cb, 0, ~crc); s.Write(cb);
    }
}
