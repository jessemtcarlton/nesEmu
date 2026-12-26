using System.Diagnostics;
using System.Reflection;
using System.Text;
using SnesCore;

// snesscrolltest [--roms <dir>] : the Super NES horizontal scroll registers and HDMA channels started mid-frame, on synthetic
//   ROMs the test builds (a white 8-pixel column on BG1, found in the picture):
//   - BGnHOFS written low byte 5Ch, then high byte 00h, scrolls by 92: the high-byte write takes the low three bits from what
//     the low-byte write left (fullsnes "BGnHOFS = (Current<<8) | (Prev&~7) | ((Reg>>8)&7)"); cut to 10 bits it scrolled by 88
//   - an HDMA channel to BG1HOFS, its table address and line counter (01h) set in vertical blank and HDMAEN written from a
//     V-IRQ at line 100 (fullsnes "Starting HDMA midframe"): the frame's first channel counts its line counter down first and
//     then sends the table's entry (scroll 64); a channel added beside one already running begins with a transfer, so it
//     sends the line count and the first data byte (scroll 1), while the channel already running (BG1VOFS, in a pause) is
//     left alone
//   --roms <dir>: also the games that showed it (skipped when the zips aren't there): Earthworm Jim (USA) walking right, BG1's
//   scroll never steps back; Aladdin (USA) walking and jumping right in the first street, the foreground's scroll (BG2HOFS,
//   set by an HDMA channel the game starts from its line-8 IRQ) at line 150 never jumps by 128 pixels or more from one frame
//   to the next, and is not the table's line count; Super Mario World (in Super Mario All-Stars + Super Mario World (USA)),
//   chosen in the menu, a file started, the intro passed and walking right in Yoshi's Island 2, BG1's scroll never steps back.
static class SnesScrollTest
{
    static int _failed, _passed;

    static void Check(bool ok, string what)
    {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
        if (ok) _passed++; else _failed++;
    }

    public static int Run(string[] a)
    {
        string? roms = null;
        for (int i = 1; i < a.Length; i++)
            if (a[i] == "--roms") roms = a[++i];
        var sw = Stopwatch.StartNew();
        _failed = _passed = 0;
        try { Synthetic(); }
        catch (Exception e) when (e is InvalidOperationException or InvalidDataException or IndexOutOfRangeException) { Check(false, $"synthetic ROMs: {e.GetType().Name}: {e.Message}"); }
        if (roms != null) Games(roms);
        Console.WriteLine($"snesscrolltest: {_passed} passed, {_failed} failed, {sw.Elapsed.TotalSeconds:F1} s");
        return _failed == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- synthetic ROMs

    static void Synthetic()
    {
        var hofs = Boot(Program(hofsLow: 0x5C, hdma: false, vblankHdmaen: 0, irqHdmaen: 0));
        int col = WhiteColumn(hofs, 100);
        Check(col == 256 - 92, $"BGnHOFS 5Ch then 00h: scrolled by 92, the column at x {256 - 92} (found at {col})");

        var first = Boot(Program(hofsLow: 0, hdma: true, vblankHdmaen: 0x00, irqHdmaen: 0x01));
        int top = WhiteColumn(first, 50), below = WhiteColumn(first, 150);
        Check(top == 0, $"HDMA started mid-frame: above the IRQ line the scroll is the program's 0 (column at {top})");
        Check(below == 256 - 64, $"HDMA started mid-frame as the frame's first channel: it counts the line counter down, then sends the entry (scroll 64, column at {256 - 64}; found at {below})");

        var beside = Boot(Program(hofsLow: 0, hdma: true, vblankHdmaen: 0x02, irqHdmaen: 0x03));
        int added = WhiteColumn(beside, 150);
        Check(added == 255, $"HDMA channel added mid-frame beside a running one: begins with a transfer, the line count 01h as the low byte (scroll 1, column at 255; found at {added})");
        // the running channel (BG1VOFS, in a 127-line pause) is left alone: below the IRQ line the column's bands are those
        // of vertical scroll 0
        int wrong = 0;
        for (int row = 102; row < 224; row++)
            if (((beside.FrameBuffer[row * 256 + 2] & 0xFFFFFF) == 0xFFFFFF) != ((row + 1) / 8 % 2 == 0)) wrong++;
        Check(wrong == 0, $"HDMA channel added mid-frame: the channel already running (BG1VOFS, in its pause) is left alone below the IRQ line ({wrong} of 122 rows not as vertical scroll 0)");
    }

    static Snes Boot(byte[] rom)
    {
        var s = new Snes();
        s.Apu.DiscardOutput = true;
        s.Load(rom);
        for (int f = 0; f < 10; f++) s.RunFrame();
        return s;
    }

    /// <summary>The first x of the white column on picture row <paramref name="row"/> (the column wraps at 256), or -1.</summary>
    static int WhiteColumn(Snes s, int row)
    {
        if (s.FrameWidth != 256) return -1;
        var lit = new bool[256];
        for (int x = 0; x < 256; x++) lit[x] = (s.FrameBuffer[row * 256 + x] & 0xFFFFFF) == 0xFFFFFF;
        if (lit.Count(l => l) != 8) return -1;
        for (int x = 0; x < 256; x++)
            if (lit[x] && !lit[(x + 255) & 255]) return x;
        return -1;
    }

    /// <summary>A LoROM program: BG1 in mode 0 with tile 1 (all colour 1, white) in the even rows of map column 0 and nothing
    /// else (so the column is lit in bands of 8 lines), BG1HOFS written <paramref name="hofsLow"/> then 00h. With
    /// <paramref name="hdma"/>, channel 0 sends two bytes a line to BG1HOFS from the table at $9000 (01h, 40h, 00h, then 00h: one
    /// line of scroll 64, then the end), channel 1 two bytes to BG1VOFS from $9010 (127 lines of scroll 0, then 127 lines of
    /// 7Fh, then the end: a transfer out of turn would send 7Fh, 20h, a vertical scroll of 127). Every vertical blank sets HDMAEN to <paramref name="vblankHdmaen"/>, BG1HOFS
    /// to 0, channel 0's table address to $9000 and its line counter to 01h; the V-IRQ at line 100 writes
    /// <paramref name="irqHdmaen"/>.</summary>
    static byte[] Program(byte hofsLow, bool hdma, byte vblankHdmaen, byte irqHdmaen)
    {
        var p = new List<byte>();
        void E(params byte[] b) => p.AddRange(b);
        void Sta(int addr) => E(0x8D, (byte)addr, (byte)(addr >> 8));
        void Stz(int addr) => E(0x9C, (byte)addr, (byte)(addr >> 8));
        void Set(int addr, byte v) { if (v == 0) Stz(addr); else { E(0xA9, v); Sta(addr); } }
        E(0x78, 0x18, 0xFB, 0xE2, 0x30);               // SEI, CLC, XCE, SEP #$30
        Set(0x2100, 0x80);                             // forced blank
        Set(0x2121, 0x01); Set(0x2122, 0xFF); Set(0x2122, 0x7F); // colour 1 white
        Set(0x2115, 0x80);                             // VRAM: increment after the high byte
        Set(0x2116, 0x08); Stz(0x2117);                // tile 1 (2 bpp, 8 words a tile: word $0008)
        E(0xA2, 0x08);                                 // LDX #8
        int loop = p.Count;
        Set(0x2118, 0xFF); Stz(0x2119); E(0xCA);       // plane 0 all ones, plane 1 zero; DEX
        E(0xD0, (byte)(loop - (p.Count + 2)));         // BNE loop
        Set(0x2115, 0x81);                             // increment by 32: down the map's column 0
        Stz(0x2116); Set(0x2117, 0x04);                // map at word $0400
        E(0xA2, 0x10);                                 // LDX #16
        int rows = p.Count;
        Set(0x2118, 0x01); Stz(0x2119);                // even map rows: tile 1
        Stz(0x2118); Stz(0x2119); E(0xCA);             // odd map rows: tile 0; DEX
        E(0xD0, (byte)(rows - (p.Count + 2)));         // BNE rows
        Set(0x2107, 0x04); Stz(0x210B); Stz(0x2105);   // BG1 map at $0400, characters at 0, mode 0
        Set(0x210D, hofsLow); Stz(0x210D);             // BG1HOFS low, then high
        Stz(0x210E); Stz(0x210E);
        Set(0x212C, 0x01);                             // main screen: BG1
        if (hdma)
        {
            Set(0x4300, 0x02); Set(0x4301, 0x0D); Stz(0x4302); Set(0x4303, 0x90); Stz(0x4304);
            Set(0x4310, 0x02); Set(0x4311, 0x0E); Set(0x4312, 0x10); Set(0x4313, 0x90); Stz(0x4314);
            Set(0x420C, (byte)(vblankHdmaen | 1));     // the first frames run channel 0 from its start (it ends with do-transfer set)
            Set(0x4209, 100); Stz(0x420A);
            Set(0x4200, 0x20);                         // V-IRQ
        }
        Set(0x2100, 0x0F);
        if (hdma) E(0x58);                             // CLI
        int main = p.Count;
        if (hdma)
        {
            E(0x2C, 0x12, 0x42, 0x10, 0xFB);           // wait for vertical blank: BIT $4212, BPL
            Set(0x420C, vblankHdmaen);
            Stz(0x210D); Stz(0x210D);
            Stz(0x4308); Set(0x4309, 0x90); Set(0x430A, 0x01);
            E(0x2C, 0x12, 0x42, 0x30, 0xFB);           // wait for its end: BIT $4212, BMI
        }
        E(0x80, (byte)(main - (p.Count + 2)));         // BRA main
        int irq = p.Count;
        E(0xAD, 0x11, 0x42);                           // LDA $4211 (acknowledge)
        Set(0x420C, irqHdmaen);
        E(0x40);                                       // RTI

        var rom = new byte[0x8000];
        p.CopyTo(rom, 0);
        byte[] table0 = [0x01, 0x40, 0x00, 0x00], table1 = [0x7F, 0x00, 0x00, 0x7F, 0x20, 0x00, 0x00];
        table0.CopyTo(rom, 0x1000);
        table1.CopyTo(rom, 0x1010);
        Encoding.ASCII.GetBytes("SCROLL TEST          ").AsSpan(0, 21).CopyTo(rom.AsSpan(0x7FC0));
        rom[0x7FD5] = 0x20; rom[0x7FD7] = 0x05; rom[0x7FD9] = 0x01;
        rom[0x7FEE] = (byte)irq; rom[0x7FEF] = (byte)(0x80 + (irq >> 8)); // native IRQ
        rom[0x7FFC] = 0x00; rom[0x7FFD] = 0x80;        // reset
        return rom;
    }

    // ---------------------------------------------------------------- the games (opt-in)

    static ushort[] HofsOf(Snes s) =>
        (ushort[])typeof(SnesPpu).GetField("Hofs", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s.Ppu)!;

    static int LineOf(Snes s) => (int)typeof(Snes).GetField("_v", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s)!;

    static Snes? Game(string dir, string name)
    {
        string path = Path.Combine(dir, name);
        if (!File.Exists(path)) { Console.WriteLine($"skip {name}: not in {dir}"); return null; }
        var s = new Snes();
        s.Apu.DiscardOutput = true;
        s.Load(SnesTest.LoadRomFile(path));
        return s;
    }

    /// <summary>snesrun's --start-until pattern: Start and A in turn, every two seconds.</summary>
    static ushort StartPattern(int f) => (ushort)(f % 120 is >= 100 and < 106 ? 0x0008 : f % 120 is >= 60 and < 66 ? 0x0100 : 0);

    const int SmwWalkFrom = 5400, SmwWalkEnd = 6000;
    static readonly int[] SmwStarts = [600, 1100, 1250, 1400, 1550, 1700];

    /// <summary>Super Mario All-Stars: Start at the title, Left to Super Mario World, Start through the file screens; A and B
    /// in turn every 40 frames through the intro and Yoshi's message; Right out of Yoshi's house; Right on the map to Yoshi's
    /// Island 2, A into it; then Right held.</summary>
    static ushort SmwInput(int f)
    {
        if (f >= SmwWalkFrom) return 0x0080;
        if (f is >= 950 and < 960) return 0x0040;
        foreach (int start in SmwStarts)
            if (f >= start && f < start + 6) return 0x0008;
        if (f is >= 4350 and < 4700) return 0x0080;     // out of Yoshi's house to the map
        if (f is >= 4900 and < 4910) return 0x0080;     // on the map: Right, to Yoshi's Island 2
        if (f is >= 5100 and < 5106) return 0x0100;     // A: into the level
        if (f is >= 2100 and < 4300 && f % 40 < 6) return f % 80 < 40 ? (ushort)0x0100 : (ushort)0x0001;
        return 0;
    }

    static void Games(string dir)
    {
        var jim = Game(dir, "Earthworm Jim (USA).zip");
        if (jim != null)
        {
            var hofs = HofsOf(jim);
            int back = 0, last = -1, firstSeen = -1;
            for (int f = 1; f <= 1560; f++)
            {
                jim.SetButtons(0, f <= 1415 ? StartPattern(f) : f >= 1430 ? (ushort)0x0080 : (ushort)0);
                jim.RunFrame();
                if (f < 1480) continue;
                int h = hofs[0] & 0x3FF;
                if (firstSeen < 0) firstSeen = h;
                if (last >= 0 && h < last) back++;
                last = h;
            }
            Check(back == 0 && last - firstSeen >= 64,
                $"Earthworm Jim walking right: BG1's scroll goes from {firstSeen:X3} to {last:X3} and never steps back ({back} steps back)");
        }
        var smw = Game(dir, "Super Mario All-Stars + Super Mario World (USA).zip");
        if (smw != null)
        {
            var hofs = HofsOf(smw);
            int back = 0, last = -1, firstSeen = -1;
            for (int f = 1; f <= SmwWalkEnd; f++)
            {
                smw.SetButtons(0, SmwInput(f));
                smw.RunFrame();
                if (f < SmwWalkFrom + 20) continue;
                int h = hofs[0] & 0x3FF;
                if (firstSeen < 0) firstSeen = h;
                if (last >= 0 && h < last) back++;
                last = h;
            }
            Check(back == 0 && last - firstSeen >= 64,
                $"Super Mario World walking right: BG1's scroll goes from {firstSeen:X3} to {last:X3} and never steps back ({back} steps back)");
        }
        var aladdin = Game(dir, "Aladdin (USA).zip");
        if (aladdin != null)
        {
            var hofs = HofsOf(aladdin);
            int atLine = -1;
            aladdin.StepHook = () => { if (LineOf(aladdin) == 150) atLine = hofs[1] & 0x3FF; };
            int jumps = 0, lineCount = 0, prev = -1, frames = 0;
            var hashes = new List<uint>();
            int aba = 0;
            for (int f = 1; f <= 1600; f++)
            {
                aladdin.SetButtons(0, f <= 1150 ? StartPattern(f) : f >= 1300 ? (ushort)(0x0080 | (f % 40 < 15 ? 0x0001 : 0)) : (ushort)0);
                atLine = -1;
                aladdin.RunFrame();
                if (f < 1450) continue;
                frames++;
                if (atLine >= 0 && prev >= 0 && Math.Abs(atLine - prev) is >= 0x80 and <= 0x380) jumps++;
                if ((atLine & 0xFF) == 0x01) lineCount++;
                prev = atLine;
                uint h = 2166136261;
                for (int i = 0; i < aladdin.FrameWidth * aladdin.FrameHeight; i++) h = (h ^ aladdin.FrameBuffer[i]) * 16777619;
                hashes.Add(h);
                if (hashes.Count >= 3 && hashes[^1] == hashes[^3] && hashes[^1] != hashes[^2]) aba++;
            }
            Check(frames > 0 && jumps == 0 && lineCount < frames / 2,
                $"Aladdin first street, walking right: the foreground's scroll at line 150 never jumps 128 pixels or more ({jumps} jumps in {frames} frames; {lineCount} frames with the table's line count as its low byte; {aba} A/B/A pictures)");
        }
    }
}
