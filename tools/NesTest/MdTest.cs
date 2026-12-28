using System.Diagnostics;
using MdCore;
using NesCore.Systems;

// mdtest [--root <dir containing testroms/>] [--part units|roms|state|audio] [--sets <ROM-set root>] [--shots dir] [--verbose]
//   The Mega Drive core: bus-level checks of the cartridge, region, I/O, VDP and EEPROM code on a tiny built-in program; the
//   public 240p test suite (testroms/md) boots to its menu in both picture widths; save state round trips, determinism and
//   damaged-state refusal; with the ROM sets, Sonic the Hedgehog's "SEGA" voice plays through the YM2612's DAC.
// mdshot <rom|zip> <frames> <out.png> [--idle] [--press f:hex ...] [--three]
//   Runs a game headless with the compat script's input (or none) and saves the last picture.
// mdbench <rom|zip>... [--frames N]
//   Emulation time per frame (picture and sound on, no host), after a 300-frame warm-up.
static class MdTest
{
    const string SonicSet = "Sega - Mega Drive - Genesis/Sonic The Hedgehog (Japan, Europe, Korea) (En).zip";

    /// <summary>A game file or the game inside a zip, with the name the region rules read.</summary>
    public static (byte[] Data, string Name) ReadRom(string path)
    {
        byte[] file = File.ReadAllBytes(path);
        if (!RomFiles.IsZip(file)) return (MdCartridge.Normalize(file), Path.GetFileName(path));
        var (data, name, _, _) = RomFiles.ExtractRom(file, Path.GetFileName(path), [.. RomFiles.Extensions(ConsoleSystem.MegaDrive), .. RomFiles.Sega32XExtensions]);
        return (MdCartridge.Normalize(data), Path.GetFileNameWithoutExtension(path) + Path.GetExtension(name));
    }

    public static Md Boot(string path, bool discard = true)
    {
        var (data, name) = ReadRom(path);
        var md = new Md { DiscardOutput = discard, SampleRate = 48000 };
        md.Load(data, name);
        return md;
    }

    public static int Run(string[] a)
    {
        string root = "testroms", sets = @"X:\Emulators\Roms";
        string? part = null, shots = null;
        bool verbose = false;
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--root": root = Path.Combine(a[++i], "testroms"); break;
                case "--part": part = a[++i]; break;
                case "--sets": sets = a[++i]; break;
                case "--shots": shots = a[++i]; break;
                case "--verbose": verbose = true; break;
            }
        }
        string dir = Path.Combine(root, "md");
        int failed = 0;
        var sw = Stopwatch.StartNew();
        if (part is null or "units") failed += Units();
        if (part is null or "roms") failed += RunRoms(dir, shots, verbose);
        if (part is null or "state") failed += RunStateChecks(dir);
        if (part is null or "audio") failed += Audio(Path.Combine(sets, SonicSet));
        Console.WriteLine($"mdtest: {failed} failed, {sw.Elapsed.TotalSeconds:F0} s");
        return failed == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- bus-level checks

    /// <summary>A 64 KB image with a valid header whose program idles (BRA to itself) with interrupts masked.</summary>
    internal static byte[] TinyRom(string regions = "JUE", string? saveDescriptor = null)
    {
        var r = new byte[0x10000];
        void Be32(int at, uint v) { r[at] = (byte)(v >> 24); r[at + 1] = (byte)(v >> 16); r[at + 2] = (byte)(v >> 8); r[at + 3] = (byte)v; }
        void Text(int at, string s) { for (int i = 0; i < s.Length; i++) r[at + i] = (byte)s[i]; }
        Be32(0, 0x00FFFE00); Be32(4, 0x200);
        for (int v = 2; v < 64; v++) Be32(v * 4, 0x210); // every exception to an RTE
        Text(0x100, "SEGA MEGA DRIVE ");
        Text(0x150, "TINY TEST");
        Text(0x180, "GM 00000000-00");
        Text(0x190, "J6");
        Text(0x1F0, regions.PadRight(3));
        if (saveDescriptor == "sram") { Text(0x1B0, "RA"); r[0x1B2] = 0xF8; r[0x1B3] = 0x20; Be32(0x1B4, 0x200001); Be32(0x1B8, 0x203FFF); }
        if (saveDescriptor == "eeprom") { Text(0x1B0, "RA"); r[0x1B2] = 0xE8; r[0x1B3] = 0x40; Be32(0x1B4, 0x200001); Be32(0x1B8, 0x200001); }
        // 200h: move #$2700,sr; bra.s *      210h: rte
        r[0x200] = 0x46; r[0x201] = 0xFC; r[0x202] = 0x27; r[0x203] = 0x00; r[0x204] = 0x60; r[0x205] = 0xFE;
        r[0x210] = 0x4E; r[0x211] = 0x73;
        return r;
    }

    /// <summary>A control-port write that enables a vertical interrupt already pending: the 68000 runs the next instruction
    /// before it takes it (Sesame Street: Counting Cafe needs that instruction run; docs/cleanroom/MDCORE.md).</summary>
    static int LateInterrupt()
    {
        int failed = 0;
        var r = TinyRom();
        void Words(int at, params ushort[] w) { for (int i = 0; i < w.Length; i++) { r[at + 2 * i] = (byte)(w[i] >> 8); r[at + 2 * i + 1] = (byte)w[i]; } }
        // 300h: move #$2000,sr; move.w #$8164,$C00004; moveq #1,d1; bra.s *
        Words(0x300, 0x46FC, 0x2000, 0x33FC, 0x8164, 0x00C0, 0x0004, 0x7201, 0x60FE);
        // the vertical interrupt (vector 30, 78h) at 320h: move.w d1,$FF0000; rte
        r[0x78] = 0; r[0x79] = 0; r[0x7A] = 0x03; r[0x7B] = 0x20;
        Words(0x320, 0x33C1, 0x00FF, 0x0000, 0x4E73);
        var md = new Md { DiscardOutput = true };
        md.Load(r, "late (USA).md");
        md.RunFrame(); // the vertical interrupt is pending, disabled in register 1
        bool pending = md.Vdp.VintPending && !md.Vdp.VintEnabled;
        md.Cpu.D[1] = 0;
        md.Cpu.PC = 0x300; md.Cpu.Refill();
        for (int i = 0; i < 6; i++) md.Cpu.Step();
        int seen = md.Read16(0xFF0000);
        Report($"an interrupt enabled with one pending is taken after the next instruction (the handler saw d1 = {seen})", pending && seen == 1, ref failed);
        return failed;
    }

    static int Units()
    {
        int failed = 0;
        // .smd: 512-byte header, 16 KB blocks of odd bytes then even bytes
        var rom = TinyRom();
        var smd = new byte[512 + rom.Length];
        smd[8] = 0xAA; smd[9] = 0xBB;
        for (int b = 0; b < rom.Length; b += 0x4000)
            for (int i = 0; i < 0x2000; i++) { smd[512 + b + i] = rom[b + 2 * i + 1]; smd[512 + b + 0x2000 + i] = rom[b + 2 * i]; }
        Report(".smd de-interleaved to the plain image", MdCartridge.Normalize(smd).AsSpan().SequenceEqual(rom) && MdCartridge.LooksLikeMegaDrive(smd), ref failed);
        var copier = new byte[512 + rom.Length];
        rom.CopyTo(copier, 512);
        Report("copier header removed", MdCartridge.Normalize(copier).AsSpan().SequenceEqual(rom), ref failed);
        var notMd = new byte[0x8000];
        Report("a non-Mega Drive .bin is refused", !MdCartridge.LooksLikeMegaDrive(notMd), ref failed);

        var cart = MdCartridge.Parse(rom);
        Report($"header: title '{cart.Title}', serial '{cart.Serial}', six-button flag, regions {cart.RegionBits}",
            cart.Title == "TINY TEST" && cart.Serial.StartsWith("GM", StringComparison.Ordinal) && cart.SixButton
            && cart.RegionBits == (MdCartridge.RegionJapan | MdCartridge.RegionAmericas | MdCartridge.RegionEurope) && cart.Save == MdSaveKind.None, ref failed);
        var sram = MdCartridge.Parse(TinyRom("U", "sram"));
        Report($"save RAM descriptor: odd bytes 200001-203FFF = {sram.SaveSize} bytes", sram.Save == MdSaveKind.OddBytes && sram.SaveSize == 0x2000 && sram.SaveStart == 0x200000, ref failed);
        var ee = MdCartridge.Parse(TinyRom("U", "eeprom"));
        Report("serial EEPROM descriptor", ee.Save == MdSaveKind.Eeprom && ee.SaveSize == 128, ref failed);
        Report("regions: a USA-only game gets the American console", MdRegions.Pick(MdCartridge.RegionAmericas, "Game (Europe).md") == MdRegion.Usa, ref failed);
        Report("regions: a world release named (Europe) gets the PAL console", MdRegions.Pick(13, "Game (Europe).md") == MdRegion.Europe, ref failed);
        Report("regions: new-style hex digit 1 = Japan only", MdRegions.Pick(MdCartridge.Parse(TinyRom("1")).RegionBits, "x.md") == MdRegion.Japan, ref failed);

        // the console: version register, pads, Z80 bus
        var md = new Md { DiscardOutput = true };
        md.Load(rom, "tiny (USA).md");
        md.RunFrame();
        Report($"version register {md.Read8(0xA10001):X2} (overseas NTSC, no TMSS)", md.Read8(0xA10001) == 0xA0, ref failed);
        md.SetButtons(0, Md.ButtonA | Md.ButtonStart | Md.ButtonUp | Md.ButtonC | Md.ButtonX | Md.ButtonMode);
        md.SixButton[0] = false;
        md.Write8(0xA10009, 0x40); // TH an output
        md.Write8(0xA10003, 0x40);
        byte hi = md.Read8(0xA10003);
        md.Write8(0xA10003, 0x00);
        byte lo = md.Read8(0xA10003);
        Report($"three-button pad: TH high {hi:X2} (C, Up pressed), TH low {lo:X2} (Start, A, Up pressed)",
            (hi & 0x3F) == 0x1E && (lo & 0x33) == 0x02 && (lo & 0x0C) == 0, ref failed);
        md.SixButton[0] = true;
        md.Write8(0xA10003, 0x40);
        md.RunFrame(); // TH unchanged for a frame: the six-button count starts again
        var seq = new List<byte>();
        for (int i = 0; i < 4; i++)
        {
            md.Write8(0xA10003, 0x00); seq.Add(md.Read8(0xA10003));
            md.Write8(0xA10003, 0x40); seq.Add(md.Read8(0xA10003));
        }
        // the third TH-low read: low nibble 0; the next TH-high read: Mode X Y Z (X, Mode pressed = 0); the fourth TH-low: 1111
        Report($"six-button pad sequence {string.Join(' ', seq.Select(v => v.ToString("X2")))}",
            (seq[4] & 0x0F) == 0 && (seq[5] & 0x0F) == 0x03 && (seq[6] & 0x0F) == 0x0F && (seq[1] & 0x0F) == 0x0E, ref failed);

        md.Write16(0xA11200, 0x100); // Z80 out of reset
        md.Write16(0xA11100, 0x100); // request the bus
        bool granted = (md.Read8(0xA11100) & 1) == 0;
        md.Write8(0xA00123, 0x5A);
        bool zram = md.Read8(0xA00123) == 0x5A && md.Read8(0xA02123) == 0x5A;
        md.Write16(0xA11100, 0);
        Report("Z80 bus request granted; Z80 RAM at A00000h (8 KB, mirrored)", granted && zram, ref failed);

        // the VDP: registers, VRAM / CRAM / VSRAM writes, auto-increment, read-back, DMA fill and copy
        var v = md.Vdp;
        md.Write16(0xC00004, 0x8F02); // auto-increment 2
        md.Write16(0xC00004, 0x8174); // display, VINT, DMA, mode 5
        md.Write16(0xC00004, 0x4000); md.Write16(0xC00004, 0x0000); // VRAM write 0000h
        md.Write16(0xC00000, 0x1234); md.Write16(0xC00000, 0xABCD);
        md.Write16(0xC00004, 0x0000); md.Write16(0xC00004, 0x0000); // VRAM read 0000h
        ushort r0 = md.Read16(0xC00000), r1 = md.Read16(0xC00000);
        Report($"VRAM write / read back ({r0:X4} {r1:X4})", v.Vram[0] == 0x12 && v.Vram[1] == 0x34 && v.Vram[3] == 0xCD && r0 == 0x1234 && r1 == 0xABCD, ref failed);
        md.Write16(0xC00004, 0xC002); md.Write16(0xC00004, 0x0000); // CRAM write 0002h = colour 1
        md.Write16(0xC00000, 0x0EEE);
        md.Write16(0xC00004, 0x4000); md.Write16(0xC00004, 0x0010); // VSRAM write 0000h
        md.Write16(0xC00000, 0x0123);
        Report("CRAM and VSRAM writes", v.Cram[1] == 0x0EEE && v.Vsram[0] == 0x0123, ref failed);
        // fill 64 bytes at 1000h with 77h: R19/20 length, R23 = 80h (fill), then the data write starts it
        md.Write16(0xC00004, 0x8F01);
        md.Write16(0xC00004, 0x9340); md.Write16(0xC00004, 0x9400); md.Write16(0xC00004, 0x9780);
        md.Write16(0xC00004, 0x5000); md.Write16(0xC00004, 0x0080);
        md.Write16(0xC00000, 0x7777);
        for (int f = 0; f < 2; f++) md.RunFrame();
        bool fill = v.Vram.AsSpan(0x1000, 0x40).ToArray().All(b => b == 0x77) && v.Vram[0x1050] != 0x77; // the first write, then 64 bytes
        Report("DMA fill of 64 bytes", fill, ref failed);
        // copy those 64 bytes to 2000h: R21/22 source, R23 = C0h
        md.Write16(0xC00004, 0x9340); md.Write16(0xC00004, 0x9400);
        md.Write16(0xC00004, 0x9500); md.Write16(0xC00004, 0x9610); md.Write16(0xC00004, 0x97C0);
        md.Write16(0xC00004, 0x2000); md.Write16(0xC00004, 0x00C0);
        for (int f = 0; f < 2; f++) md.RunFrame();
        Report("DMA copy of 64 bytes", v.Vram.AsSpan(0x2001, 0x3F).ToArray().All(b => b == 0x77), ref failed);
        // 68000 to VRAM: the image's first 32 bytes (the vectors) to 3000h
        md.Write16(0xC00004, 0x8F02);
        md.Write16(0xC00004, 0x9310); md.Write16(0xC00004, 0x9400);
        md.Write16(0xC00004, 0x9500); md.Write16(0xC00004, 0x9600); md.Write16(0xC00004, 0x9700);
        md.Write16(0xC00004, 0x7000); md.Write16(0xC00004, 0x0080);
        for (int f = 0; f < 2; f++) md.RunFrame();
        Report("DMA from the 68000's bus to VRAM", v.Vram.AsSpan(0x3000, 32).SequenceEqual(rom.AsSpan(0, 32)), ref failed);
        failed += LateInterrupt();
        // status and HV counter: vblank flag set in blanking, V counter moves line by line
        md.Write16(0xC00004, 0x8C81); // H40
        int hStart = v.HCounterAt(v.LineStart), hEnd = v.HCounterAt(v.LineStart + 3419), hMid = v.HCounterAt(v.LineStart + 3420 * 100 / 210);
        md.Write16(0xC00004, 0x8C00); // H32
        int h32 = v.HCounterAt(v.LineStart);
        Report($"HV counter: H40 line starts at {hStart:X2}, ends at {hEnd:X2}, mid-line {hMid:X2}; H32 starts at {h32:X2}; NTSC V counter EAh -> {v.VCounter(0xEB):X3}; status {md.Read16(0xC00004):X4}",
            hStart == 0xA5 && hEnd == 0xA4 && h32 == 0x85 && v.VCounter(0xEA) == 0xEA && v.VCounter(0xEB) == 0x1E5 && (md.Read16(0xC00004) & 0x3400) == 0x3400, ref failed);

        // during the picture a VRAM word takes two access slots (the VRAM is written a byte at a time), a CRAM word one: twelve
        // words written at once leave the CPU waiting until the eighth has gone, twice as long for VRAM (Paperboy's menu, which
        // polls the pad every tenth frame, keeps its pace only so)
        long start = v.LineStart + 10_000_000;
        long FifoWait(ushort code, ushort second = 0x0000)
        {
            long at = (start += 1_000_000); // the FIFO long empty
            v.WriteControl(0x8144, at); v.WriteControl(0x8C81, at); v.WriteControl(0x8F02, at); // display on, mode 5, H40, +2
            v.Line = 100; v.LineStart = at - 10;
            v.WriteControl(code, at); v.WriteControl(second, at);
            long resume = 0;
            for (int i = 0; i < 12; i++) resume = Math.Max(resume, v.WriteData(0x1111, at));
            return resume - at;
        }
        long vramWait = FifoWait(0x4000), cramWait = FifoWait(0xC000), vsramWait = FifoWait(0x4000, 0x0010);
        Report($"FIFO during the picture: a VRAM word takes two slots, a CRAM or VSRAM word one (CPU waits {vramWait} / {cramWait} / {vsramWait} clocks)",
            cramWait > 0 && vramWait == 2 * cramWait && vsramWait == cramWait, ref failed);
        // the same during a 68000 transfer: a line of H40 (18 slots of 190 clocks) moves nine words to VRAM and eighteen to CRAM.
        // In the blank (the vertical blank, or the display off) the table's 205 slots a line apply, and a VRAM word takes two of
        // them too (unverified: the table read as bytes gives 205 bytes = 102.5 words). Clocks are whole: a VRAM word (two slots)
        // costs 2 x 3420 / 205 = 33.4 clocks, cut to 33, and a CRAM word 3420 / 205 = 16.7, cut to 16, so a blank line moves
        // 103 and 213 words
        int DmaLine(ushort code, int line, ushort display)
        {
            long at = (start += 1_000_000);
            v.WriteControl(display, at); v.WriteControl(0x8C81, at); v.WriteControl(0x8F02, at); // display, DMA enable, mode 5, H40, +2
            v.WriteControl(0x9300, at); v.WriteControl(0x9402, at); // 512 words: longer than any line moves
            v.WriteControl(0x9500, at); v.WriteControl(0x9600, at); v.WriteControl(0x9700, at); // from 0000h, transfer from the bus
            v.Line = line; v.LineStart = at;
            v.WriteControl(code, at); v.WriteControl(0x0080, at);
            v.RunDma(at + MdVdp.LineClocks);
            return 512 - (v.Regs[19] | v.Regs[20] << 8);
        }
        int dmaVram = DmaLine(0x4000, 100, 0x8174), dmaCram = DmaLine(0xC000, 100, 0x8174);
        Report($"68000 DMA during the picture: a VRAM word takes two slots, a CRAM word one (a line moves {dmaVram} / {dmaCram} words)",
            dmaCram == 18 && dmaVram == 9, ref failed);
        int blankVram = DmaLine(0x4000, v.PictureLines + 5, 0x8174), blankCram = DmaLine(0xC000, v.PictureLines + 5, 0x8174);
        Report($"68000 DMA in the vertical blank: the 205 slots, a VRAM word two of them ({blankVram} / {blankCram} words)",
            blankCram == 213 && blankVram == 103, ref failed);
        int offVram = DmaLine(0x4000, 100, 0x8134), offCram = DmaLine(0xC000, 100, 0x8134);
        Report($"68000 DMA with the display off: the blank's slots apply ({offVram} / {offCram} words)",
            offCram == 213 && offVram == 103, ref failed);

        // EEPROM: write 3 bytes at 05h, read them back
        var e = new MdEeprom();
        void Bit(bool b) { e.Write(false, b); e.Write(true, b); e.Write(false, b); }
        void Start() { e.Write(true, true); e.Write(true, false); e.Write(false, false); }
        void Stop() { e.Write(false, false); e.Write(true, false); e.Write(true, true); }
        void Byte(int b) { for (int i = 7; i >= 0; i--) Bit((b >> i & 1) != 0); Bit(true); /* the acknowledge clock */ }
        Start(); Byte(5 << 1); Byte(0x11); Byte(0x22); Byte(0x33); Stop();
        Start(); Byte(5 << 1 | 1);
        int Read()
        {
            int b = 0;
            for (int i = 0; i < 8; i++) { e.Write(false, true); e.Write(true, true); b = b << 1 | e.Read(); }
            e.Write(false, true);
            return b;
        }
        int x0 = Read(); Bit(false); int x1 = Read(); Bit(true); Stop();
        Report($"serial EEPROM write / read ({x0:X2} {x1:X2})", e.Data[5] == 0x11 && e.Data[6] == 0x22 && e.Data[7] == 0x33 && x0 == 0x11 && x1 == 0x22, ref failed);
        // a 24C16 (mode 2): device byte with the block bits, word address, data; a random read (dummy write, repeated start)
        e.Configure(2048, 2);
        Start(); Byte(0xA0 | 5 << 1); Byte(0x10); Byte(0x5A); Byte(0xA5); Stop();
        Start(); Byte(0xA0 | 5 << 1); Byte(0x10); Start(); Byte(0xA1 | 5 << 1);
        int y0 = Read(); Bit(false); int y1 = Read(); Bit(true); Stop();
        Report($"24C16 write / random read at 510h ({y0:X2} {y1:X2})", e.Data[0x510] == 0x5A && e.Data[0x511] == 0xA5 && y0 == 0x5A && y1 == 0xA5, ref failed);
        // a 24C64 (mode 3): two address bytes
        e.Configure(8192, 3);
        Start(); Byte(0xA0); Byte(0x12); Byte(0x34); Byte(0x77); Stop();
        Start(); Byte(0xA0); Byte(0x12); Byte(0x34); Start(); Byte(0xA1);
        int z0 = Read(); Bit(true); Stop();
        Report($"24C64 write / random read at 1234h ({z0:X2})", e.Data[0x1234] == 0x77 && z0 == 0x77, ref failed);
        // the per-game wiring by product code (header without an EEPROM descriptor)
        var acclaim = TinyRom("U");
        foreach (var (at, ch) in "GM T-081276 -00".Select((c, i) => (0x180 + i, c))) acclaim[at] = (byte)ch;
        var qbc = MdCartridge.Parse(acclaim);
        Report($"EEPROM by product code: NFL Quarterback Club's 24C02, SCL on 200000h D0 ({qbc.Save}, {qbc.EepromWiring.Size} bytes)",
            qbc.Save == MdSaveKind.Eeprom && qbc.EepromWiring.Size == 256 && qbc.EepromWiring.Scl == 0x200000 && qbc.SaveStart == 0x200000 && qbc.SaveEnd == 0x200001, ref failed);
        return failed;
    }

    // ---------------------------------------------------------------- test ROMs

    /// <summary>The 240p test suite (Artemio Urbina, GPL): after its intro it shows its menu (many colours, H40 320 wide); Start
    /// opens a test. The picture changes and the program keeps reading the pad.</summary>
    static int RunRoms(string dir, string? shots, bool verbose)
    {
        string rom = Path.Combine(dir, "240p", "240pSuite-1.21.bin");
        if (!File.Exists(rom)) { Console.WriteLine($"missing {rom}: run scripts/fetch-md-testroms.sh"); return 1; }
        int failed = 0;
        var md = Boot(rom);
        int[] presses = [400, 800];
        var colours = new int[3];
        for (int f = 0; f < 1200; f++)
        {
            ushort b = presses.Any(p => f >= p && f < p + 6) ? (ushort)(f < 600 ? Md.ButtonStart : Md.ButtonDown) : (ushort)0;
            md.SetButtons(0, b);
            md.RunFrame();
            if (f + 1 is 399 or 799 or 1200)
            {
                int k = f + 1 == 399 ? 0 : f + 1 == 799 ? 1 : 2;
                colours[k] = md.FrameBuffer.AsSpan(0, md.FrameWidth * md.FrameHeight).ToArray().Distinct().Count();
                if (shots != null)
                {
                    Directory.CreateDirectory(shots);
                    CompatTest.Png.Save(md.FrameBuffer, Path.Combine(shots, $"240p-{k}.png"), md.FrameWidth, md.FrameHeight);
                }
                if (verbose) Console.WriteLine($"frame {f + 1}: {md.FrameWidth}x{md.FrameHeight}, {colours[k]} colours, PC={md.Cpu.PC:X6}");
            }
        }
        Report($"240p suite: picture {md.FrameWidth}x{md.FrameHeight}, colours {string.Join('/', colours)}", colours.All(c => c >= 2) && !md.Lagged, ref failed);
        return failed;
    }

    // ---------------------------------------------------------------- states

    static int RunStateChecks(string dir)
    {
        string rom = Path.Combine(dir, "240p", "240pSuite-1.21.bin");
        byte[] data = File.Exists(rom) ? MdCartridge.Normalize(File.ReadAllBytes(rom)) : TinyRom();
        int failed = 0;
        foreach (var region in new[] { MdRegion.Usa, MdRegion.Europe })
        {
            Md Make()
            {
                var m = new Md { DiscardOutput = true, RegionOverride = region };
                m.Load(data, "test.bin");
                return m;
            }
            static ushort In(int f, int salt) => (ushort)((f + salt) % 40 < 3 ? Md.ButtonStart : (f + salt) % 23 < 2 ? Md.ButtonA | Md.ButtonDown : 0);
            var a = Make();
            for (int f = 0; f < 420; f++) { a.SetButtons(0, In(f, 0)); a.RunFrame(); }
            byte[] state = a.SaveState();
            var hashes = new uint[60];
            for (int f = 0; f < 60; f++) { a.SetButtons(0, In(f, 7)); a.RunFrame(); hashes[f] = a.StateHash(); }
            a.LoadState(state);
            bool same = true;
            for (int f = 0; f < 60; f++) { a.SetButtons(0, In(f, 7)); a.RunFrame(); same &= a.StateHash() == hashes[f]; }
            Report($"{region} state round trip", same, ref failed);

            var b = Make(); var c = Make();
            bool det = true;
            for (int f = 0; f < 600; f++) { b.SetButtons(0, In(f, 3)); c.SetButtons(0, In(f, 3)); b.RunFrame(); c.RunFrame(); det &= b.StateHash() == c.StateHash(); }
            Report($"{region} determinism", det, ref failed);

            uint before = a.StateHash();
            var bad = (byte[])state.Clone();
            for (int i = 24; i < bad.Length; i += 7) bad[i] ^= 0x5A;
            bool refused;
            try { a.LoadState(bad); refused = false; }
            catch (InvalidDataException) { refused = true; }
            Report($"{region} damaged state refused", refused && a.StateHash() == before, ref failed);
            try { a.LoadState(state.AsSpan(0, state.Length / 2).ToArray()); refused = false; }
            catch (InvalidDataException) { refused = true; }
            Report($"{region} truncated state refused", refused && a.StateHash() == before, ref failed);

            using var raw = new MemoryStream();
            a.SaveStateRaw(raw);
            uint h0 = a.StateHash();
            for (int f = 0; f < 30; f++) a.RunFrame();
            a.LoadStateRaw(raw.ToArray());
            Report($"{region} raw state round trip", a.StateHash() == h0, ref failed);
        }
        return failed;
    }

    // ---------------------------------------------------------------- sound

    /// <summary>Sonic the Hedgehog says "SEGA" through the DAC at power-on: thousands of DAC writes in the first seconds, finite
    /// stereo samples with real level; and the sound stays finite for a minute of the attract mode.</summary>
    static int Audio(string sonic)
    {
        if (!File.Exists(sonic)) { Console.WriteLine($"audio: {sonic} not found, skipped"); return 0; }
        int failed = 0;
        var md = Boot(sonic, discard: false);
        var buf = new float[16384];
        long samples = 0, nan = 0;
        float peak = 0, peakL = 0, peakR = 0;
        long dacAt3s = 0;
        for (int f = 0; f < 60 * 60; f++)
        {
            md.RunFrame();
            int n;
            while ((n = md.ReadSamples(buf)) > 0)
            {
                samples += n;
                for (int i = 0; i < n; i++)
                {
                    float s = buf[i];
                    if (!float.IsFinite(s)) { nan++; continue; }
                    float m = Math.Abs(s);
                    peak = Math.Max(peak, m);
                    if ((i & 1) == 0) peakL = Math.Max(peakL, m); else peakR = Math.Max(peakR, m);
                }
            }
            if (f == 180) dacAt3s = md.DacWrites;
        }
        double secs = 60;
        Report($"audio: {samples / 2 / secs:F0} stereo samples/s, {nan} non-finite, peak {peak:F3} (L {peakL:F3}, R {peakR:F3})",
            nan == 0 && peak > 0.05f && peak <= 1.0f && Math.Abs(samples / 2 / secs - 48000) < 500, ref failed);
        Report($"audio: the SEGA voice: {dacAt3s} DAC writes in the first 3 s", dacAt3s > 2000, ref failed);
        return failed;
    }

    static void Report(string what, bool ok, ref int failed)
    {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")}  {what}");
        if (!ok) failed++;
    }

    // ---------------------------------------------------------------- tools

    /// <summary>The compat sweep's pad: Start taps, A taps, C taps, then walk right (A starts most games' menus).</summary>
    internal static ushort ScriptedInput(int f)
    {
        ushort b = 0;
        int t = f % 600;
        if (f >= 240 && t is >= 0 and < 8) b |= Md.ButtonStart;
        if (f >= 240 && t is >= 150 and < 158) b |= Md.ButtonA;
        if (f >= 240 && t is >= 300 and < 308) b |= Md.ButtonC;
        if (f >= 900 && t is >= 100 and < 260) b |= Md.ButtonRight;
        return b;
    }

    public static int Shot(string[] a)
    {
        if (a.Length < 4) { Console.WriteLine("mdshot <rom|zip> <frames> <out.png> [--idle] [--three] [--regs] [--press f:hex ...]"); return 1; }
        bool idle = false, three = false;
        var presses = new List<(int Frame, ushort Buttons)>();
        for (int i = 4; i < a.Length; i++)
        {
            if (a[i] == "--idle") idle = true;
            else if (a[i] == "--three") three = true;
            else if (a[i] == "--regs") { }
            else if (a[i] == "--press")
            {
                var p = a[++i].Split(':');
                presses.Add((int.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture), Convert.ToUInt16(p[1], 16)));
            }
        }
        var md = Boot(a[1]);
        if (three) md.SixButton[0] = md.SixButton[1] = false;
        int frames = int.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture);
        var sw = Stopwatch.StartNew();
        for (int f = 0; f < frames; f++)
        {
            ushort b = idle || presses.Count > 0 ? (ushort)0 : ScriptedInput(f);
            foreach (var (pf, pb) in presses) if (f >= pf && f < pf + 6) b |= pb;
            md.SetButtons(0, b);
            md.RunFrame();
        }
        CompatTest.Png.Save(md.FrameBuffer, a[3], md.FrameWidth, md.FrameHeight);
        Console.WriteLine($"{md.Cart!.Title} [{md.RegionName}] {md.FrameWidth}x{md.FrameHeight}, PC={md.Cpu.PC:X6}, {sw.Elapsed.TotalMilliseconds / frames:F2} ms/frame");
        if (a.Contains("--regs"))
        {
            // one more frame with every instruction's PC counted, the registers and the code at the busiest PCs
            var hist = new Dictionary<uint, int>();
            md.StepHook = () => { hist.TryGetValue(md.Cpu.PC, out int n); hist[md.Cpu.PC] = n + 1; };
            md.RunFrame();
            md.StepHook = null;
            var c = md.Cpu;
            Console.WriteLine($"D {string.Join(' ', c.D.Select(x => x.ToString("X8")))}");
            Console.WriteLine($"A {string.Join(' ', c.A.Select(x => x.ToString("X8")))}  SR={c.SR:X4} stopped={c.Stopped} Z80bus={md.Read8(0xA11100):X2}");
            Console.WriteLine($"VDP regs {string.Join(' ', md.Vdp.Regs.Take(24).Select(x => x.ToString("X2")))} vint={md.Vdp.VintPending} line={md.Vdp.Line} status={md.Read16(0xC00004):X4}");
            foreach (var (pc, n) in hist.OrderByDescending(kv => kv.Value).Take(12))
                Console.WriteLine($"  {pc:X6} x{n}: {string.Join(' ', Enumerable.Range(0, 6).Select(i => md.Read16(pc + (uint)i * 2).ToString("X4")))}");
        }
        return 0;
    }

    public static int Bench(string[] a)
    {
        int frames = 1200;
        var roms = new List<string>();
        for (int i = 1; i < a.Length; i++)
        {
            if (a[i] == "--frames") frames = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else roms.Add(a[i]);
        }
        foreach (var rom in roms)
        {
            var md = Boot(rom, discard: false);
            var buf = new float[16384];
            for (int f = 0; f < 300; f++) { md.SetButtons(0, ScriptedInput(f)); md.RunFrame(); while (md.ReadSamples(buf) > 0) { } }
            var sw = Stopwatch.StartNew();
            for (int f = 300; f < 300 + frames; f++) { md.SetButtons(0, ScriptedInput(f)); md.RunFrame(); while (md.ReadSamples(buf) > 0) { } }
            double ms = sw.Elapsed.TotalMilliseconds / frames;
            Console.WriteLine($"{Path.GetFileNameWithoutExtension(rom),-50} {ms:F2} ms/frame ({1000 / ms / md.FrameRate:F1}x real time)");
        }
        return 0;
    }
}
