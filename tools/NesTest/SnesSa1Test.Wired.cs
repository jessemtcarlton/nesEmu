using SnesCore;

// The wired SA-1 (SnesSa1) on synthetic cartridges built here: a 4 MiB LoROM image with the SA-1 map mode (23h), 32 KiB of
// battery BW-RAM, a marker byte per 1 MiB block and small 65C816 programs for both CPUs. Expected values come from the
// documents (fullsnes "SA-1", the SNES Development Manual book II section 1) and from reference computations in this file.
static partial class SnesSa1Test
{
    /// <summary>The marker at offset F000h of each 1 MiB ROM block: B0h + the block.</summary>
    const int MarkerOffset = 0xF000;

    /// <summary>A 4 MiB SA-1 cartridge (map mode 23h, chipset 35h: ROM, RAM, battery, coprocessor; 32 KiB BW-RAM). The console's
    /// program starts at 00:8000 (offset 0); the SA-1's programs go at 00:9000 (offset 1000h) and its handlers at 9100h / 9200h.</summary>
    internal static byte[] Sa1Rom(int size = 0x400000)
    {
        var rom = new byte[size];
        int h = 0x7FC0;
        const string title = "SA1 TEST";
        for (int i = 0; i < 21; i++) rom[h + i] = (byte)(i < title.Length ? title[i] : ' ');
        rom[h + 0x15] = 0x23; rom[h + 0x16] = 0x35; rom[h + 0x17] = 0x0C; rom[h + 0x18] = 0x05; rom[h + 0x19] = 0x01;
        rom[h + 0x1C] = 0xFF; rom[h + 0x1D] = 0xFF;
        rom[h + 0x3C] = 0x00; rom[h + 0x3D] = 0x80; // reset 8000
        rom[h + 0x2E] = 0x00; rom[h + 0x2F] = 0x88; // native IRQ 8800
        for (int b = 0; b * 0x100000 < size; b++) rom[b * 0x100000 + MarkerOffset] = (byte)(0xB0 + b);
        Put(rom, 0, 0x78, 0x80, 0xFE); // sei; bra * (the console runs from ROM)
        return rom;
    }

    static void Put(byte[] rom, int at, params byte[] code) => code.CopyTo(rom, at);

    /// <summary>The SA-1 program's start: native mode, I-RAM writable (CIWP = FFh); 7 bytes, the test's code follows at 1007h.</summary>
    static readonly byte[] Preamble = [0x18, 0xFB, 0xA9, 0xFF, 0x8D, 0x2A, 0x22];

    /// <summary>LDA #v; STA abs.</summary>
    static byte[] Set(int port, int v) => [0xA9, (byte)v, 0x8D, (byte)port, (byte)(port >> 8)];

    /// <summary>An IRQ / NMI handler: adds one to the I-RAM word at <paramref name="counter"/> and clears CIC bits <paramref name="clear"/>.</summary>
    static byte[] Handler(int counter, int clear) =>
        [0x48, 0xC2, 0x20, 0xEE, (byte)counter, 0x00, 0xE2, 0x20, 0xA9, (byte)clear, 0x8D, 0x0B, 0x22, 0x68, 0x40];

    /// <summary>CLI; WAI; BRA back to the WAI.</summary>
    static readonly byte[] Sleep = [0x58, 0xCB, 0x80, 0xFD];

    /// <summary>REP #20h; INC $0000 (a 16-bit count in I-RAM); BRA back to the INC.</summary>
    static readonly byte[] CountLoop = [0xC2, 0x20, 0xEE, 0x00, 0x00, 0x80, 0xFB];

    static (Snes S, SnesSa1 Chip, ICpuBus Bus) Boot(byte[] rom)
    {
        var s = new Snes();
        s.Apu.DiscardOutput = true;
        s.Load(rom);
        var chip = (SnesSa1)s.Coprocessor!;
        return (s, chip, chip);
    }

    /// <summary>Starts the SA-1 CPU at <paramref name="pc"/> from the console's side (CRV, the vectors, then CCNT's reset bit
    /// cleared), with I-RAM writable from the console (SIWP).</summary>
    static void Start(SnesSa1 chip, int pc)
    {
        chip.Write(0x2203, (byte)pc); chip.Write(0x2204, (byte)(pc >> 8));
        chip.Write(0x2205, 0x00); chip.Write(0x2206, 0x92); // CNV 9200
        chip.Write(0x2207, 0x00); chip.Write(0x2208, 0x91); // CIV 9100
        chip.Write(0x2229, 0xFF);
        chip.Write(0x2200, 0x00);
    }

    static int Word(byte[] a, int at) => a[at] | a[at + 1] << 8;

    static void Wired()
    {
        WiredMap();
        WiredBwram();
        WiredIram();
        WiredVectors();
        WiredRun();
        WiredInterrupts();
        WiredTimer();
        WiredUnits();
        WiredDma();
        WiredCharConversion();
        WiredStates();
        WiredConsoleSide();
        WiredStateChecks();
        WiredMsu();
    }

    static void WiredMap()
    {
        var (s, chip, bus) = Boot(Sa1Rom());
        Check(s.Cart!.Chip == SnesChip.Sa1, "map mode 23h loads as an SA-1 cartridge (no longer refused)");
        Check(chip.Read(0x01F000, 0) == 0xB0 && chip.Read(0x21F000, 0) == 0xB1 && chip.Read(0x81F000, 0) == 0xB2 && chip.Read(0xA1F000, 0) == 0xB3,
            "LoROM at reset: 00-1F block 0, 20-3F block 1, 80-9F block 2, A0-BF block 3");
        Check(chip.Read(0xC0F000, 0) == 0xB0 && chip.Read(0xD0F000, 0) == 0xB1 && chip.Read(0xE0F000, 0) == 0xB2 && chip.Read(0xF0F000, 0) == 0xB3,
            "HiROM at reset: C0, D0, E0, F0 hold blocks 0-3 (CXB-FXB = 0, 1, 2, 3)");
        chip.Write(0x2220, 0x82);
        Check(chip.Read(0x01F000, 0) == 0xB2 && chip.Read(0xC0F000, 0) == 0xB2, "CXB 82h: block 2 at LoROM 00-1F and HiROM C0-CF");
        chip.Write(0x2220, 0x03);
        Check(chip.Read(0x01F000, 0) == 0xB0 && chip.Read(0xC0F000, 0) == 0xB3, "CXB 03h (bit 7 clear): LoROM 00-1F keeps block 0, HiROM C0 gets block 3");
        chip.Write(0x2223, 0x81);
        Check(bus.Read(0xA1F000) == 0xB1 && bus.Read(0xF0F000) == 0xB1, "FXB 81h maps block 1 for the SA-1 CPU too (A0-BF and F0-FF)");
        chip.Write(0x2221, 0x86);
        Check(chip.Read(0x21F000, 0) == 0xB2, "DXB 86h: block 6 of a 4 MiB ROM mirrors block 2");
        Check(s.PeekBus(0xC0F000) == 0xB3, "the bus peek (debugger, RAM search) sees the mapped ROM");

        // a map mode ending in 3 without an SA-1 chipset (Contra III's header: 53h, chipset 00h) is a plain cartridge
        var plain = Sa1Rom();
        plain[0x7FD5] = 0x53; plain[0x7FD6] = 0x00;
        var p = new Snes();
        p.Load(plain);
        Check(p.Cart!.Chip == SnesChip.None && p.Coprocessor == null, "map mode 53h with chipset 00h is not an SA-1 cartridge");
    }

    static void WiredBwram()
    {
        var (s, chip, bus) = Boot(Sa1Rom());
        chip.Write(0x400010, 0x5A);
        Check(chip.Read(0x400010, 0) == 0xFF, "BW-RAM is write-protected at reset (BWPA = FFh, SBWE = 0)");
        chip.Write(0x2226, 0x80);
        chip.Write(0x400010, 0x5A);
        Check(chip.Read(0x400010, 0) == 0x5A, "SBWE bit 7 lets the console write BW-RAM");
        chip.Write(0x2226, 0x00);
        chip.Write(0x2228, 0x00);
        chip.Write(0x400010, 0x11);
        chip.Write(0x400110, 0x22);
        Check(chip.Read(0x400010, 0) == 0x5A && chip.Read(0x400110, 0) == 0x22, "BWPA 0: only the first 256 bytes stay protected");
        Check(chip.Read(0x410010, 0) == 0x5A && chip.Read(0x4C8010, 0) == 0x5A, "32 KiB of BW-RAM repeat through banks 40-4F");
        chip.Write(0x402005, 0x77);
        chip.Write(0x2224, 0x01);
        Check(chip.Read(0x006005, 0) == 0x77 && chip.Read(0x816005, 0) == 0x77, "BMAPS 1: the console's 6000-7FFF window shows BW-RAM 2000h-3FFFh in 00-3F and 80-BF");

        bus.Write(0x400020, 0x33);
        Check(bus.Read(0x400020) == 0xFF, "the SA-1's writes to the protected area need CBWE");
        bus.Write(0x2227, 0x80);
        bus.Write(0x400020, 0x33);
        Check(bus.Read(0x400020) == 0x33, "CBWE bit 7 lets the SA-1 write it");
        chip.Write(0x400030, 0x44);
        bus.Write(0x2227, 0x00);
        chip.Write(0x2226, 0x80);
        bus.Write(0x400040, 0x55);
        Check(chip.Read(0x400030, 0) == 0x44 && bus.Read(0x400040) == 0x55,
            "either write enable opens the protected area to both CPUs (CBWE alone: the console writes; SBWE alone: the SA-1 writes)");
        chip.Write(0x2226, 0x00);
        Check(s.GetBatteryRam()![0x20] == 0x33 && s.HasBattery, "BW-RAM is the battery RAM (chipset 35h): the .srm file holds what the SA-1 wrote");

        // the bitmap view: 4-bit pixels two to a byte, the left pixel in the low nibble
        chip.Write(0x2226, 0x80);
        chip.Write(0x400200, 0x00);
        bus.Write(0x600401, 0x0A);
        bus.Write(0x600400, 0x05);
        Check(chip.Read(0x400200, 0) == 0xA5 && bus.Read(0x600401) == 0x0A && bus.Read(0x600400) == 0x05,
            $"bitmap 4-bit: pixels 400h-401h are the low and high nibble of BW-RAM 200h ({chip.Read(0x400200, 0):X2})");
        bus.Write(0x223F, 0x80);
        bus.Write(0x600802, 0x03);
        Check(chip.Read(0x400200, 0) == 0xB5 && bus.Read(0x600802) == 0x03 && bus.Read(0x600800) == 0x01,
            $"bitmap 2-bit (BBF bit 7): pixel 802h is bits 4-5 of BW-RAM 200h ({chip.Read(0x400200, 0):X2})");
        bus.Write(0x2225, 0x81);
        chip.Write(0x400801, 0x00);
        bus.Write(0x006005, 0x02);
        Check(chip.Read(0x400801, 0) == 0x08, $"BMAP 81h: the SA-1's 6000-7FFF window is bitmap block 1 (pixel 2005h, BW-RAM 801h bits 2-3) ({chip.Read(0x400801, 0):X2})");
        Check(chip.Read(0x600000, 0x42) == 0x42, "the console does not see the bitmap banks 60-6F (open bus)");
    }

    static void WiredIram()
    {
        var (_, chip, bus) = Boot(Sa1Rom());
        chip.Write(0x003010, 0x44);
        Check(chip.Read(0x003010, 0) == 0x00, "I-RAM is write-protected from the console at reset (SIWP = 0)");
        chip.Write(0x2229, 0x01);
        chip.Write(0x003010, 0x44);
        chip.Write(0x003110, 0x55);
        Check(chip.Read(0x003010, 0) == 0x44 && chip.Read(0x003110, 0) == 0x00, "SIWP bit 0 opens 3000-30FF only");
        Check(bus.Read(0x000010) == 0x44 && bus.Read(0x803010) == 0x44, "the SA-1 sees I-RAM at 0000-07FF and 3000-37FF");
        bus.Write(0x222A, 0x02);
        bus.Write(0x000010, 0x66);
        bus.Write(0x000110, 0x77);
        Check(bus.Read(0x000010) == 0x44 && bus.Read(0x003110) == 0x77, "CIWP bit 1 opens 3100-31FF (0100-01FF) for the SA-1 only");
    }

    static void WiredVectors()
    {
        var rom = Sa1Rom();
        rom[0x7FEA] = 0x34; rom[0x7FEB] = 0x12;
        var (_, chip, bus) = Boot(rom);
        Check(chip.Read(0x00FFEA, 0) == 0x34, "the console's NMI vector comes from ROM while SCNT bit 4 is clear");
        bus.Write(0x220C, 0xCD); bus.Write(0x220D, 0xAB);
        bus.Write(0x220E, 0x21); bus.Write(0x220F, 0x43);
        bus.Write(0x2209, 0x50);
        Check(chip.Read(0x00FFEA, 0) == 0xCD && chip.Read(0x00FFEB, 0) == 0xAB && chip.Read(0x00FFEE, 0) == 0x21 && chip.Read(0x00FFEF, 0) == 0x43,
            "SCNT bits 4 and 6: the console's NMI and IRQ vectors come from SNV and SIV");
        chip.Write(0x2203, 0x11); chip.Write(0x2204, 0x22);
        chip.Write(0x2205, 0x33); chip.Write(0x2206, 0x44);
        chip.Write(0x2207, 0x55); chip.Write(0x2208, 0x66);
        Check(bus.Read(0x00FFFC) == 0x11 && bus.Read(0x00FFFD) == 0x22 && bus.Read(0x00FFEA) == 0x33 && bus.Read(0x00FFEF) == 0x66,
            "the SA-1 CPU's reset, NMI and IRQ vectors are always CRV, CNV and CIV");
    }

    /// <summary>One SA-1 count loop, the count per frame after a settling frame, with the console's CPU in ROM or waiting.</summary>
    static int CountRate(bool loopInIram, bool snesWaits, bool bwram = false)
    {
        var rom = Sa1Rom();
        if (snesWaits) Put(rom, 0, 0x78, 0xCB, 0x80, 0xFD);
        byte[] loop = bwram ? [.. Preamble, .. Set(0x2227, 0x80), 0xC2, 0x20, 0xEE, 0x00, 0x60, 0x80, 0xFB] : [.. Preamble, .. CountLoop];
        Put(rom, 0x1000, loop);
        var (s, chip, _) = Boot(rom);
        if (loopInIram) for (int i = 0; i < loop.Length; i++) chip.Poke((uint)(0x003100 + i), loop[i]);
        if (bwram) chip.Write(0x2228, 0x00); // BWPA 0, so the count at BW-RAM 0 needs CBWE (set by the loop)
        Start(chip, loopInIram ? 0x0100 : 0x9000);
        s.RunFrame();
        int Count() => bwram ? s.GetBatteryRam()![0] | s.GetBatteryRam()![1] << 8 : Word(chip.IRam, 0);
        int a = Count();
        s.RunFrame();
        return (Count() - a) & 0xFFFF;
    }

    static void WiredRun()
    {
        var rom = Sa1Rom();
        Put(rom, 0x1000, [.. Preamble, .. CountLoop]);
        var (s, chip, _) = Boot(rom);
        s.RunFrame();
        Check(Word(chip.IRam, 0) == 0, "the SA-1 CPU stays stopped while CCNT's reset bit is set (power on)");
        Start(chip, 0x9000);
        s.RunFrame();
        int a = Word(chip.IRam, 0);
        s.RunFrame();
        int b = Word(chip.IRam, 0);
        Check(a > 0 && b > a, $"cleared, the SA-1 CPU starts at CRV and runs beside the console's CPU ({a}, {b})");
        chip.Write(0x2200, 0x20);
        int c = Word(chip.IRam, 0);
        s.RunFrame();
        Check(Word(chip.IRam, 0) == c, "setting CCNT's reset bit stops it");

        // INC abs (16-bit, 8 cycles) and BRA (3 cycles) from I-RAM: 11 cycles of 2 master clocks
        const double frameClocks = 1364.0 * 262 - 2;
        int iram = CountRate(loopInIram: true, snesWaits: true);
        double want = frameClocks / 22;
        Check(Math.Abs(iram - want) < want * 0.02, $"from I-RAM the SA-1 runs at 10.74 MHz: {iram} loops a frame, {want:F0} expected");
        int iramSnesRom = CountRate(loopInIram: true, snesWaits: false);
        Check(Math.Abs(iramSnesRom - iram) <= 2, $"an I-RAM loop does not slow down while the console runs from ROM ({iramSnesRom} vs {iram})");
        int romAlone = CountRate(loopInIram: false, snesWaits: true);
        Check(Math.Abs(romAlone - iram) <= 2, $"from ROM alone it runs at 10.74 MHz too ({romAlone})");
        int romShared = CountRate(loopInIram: false, snesWaits: false);
        // with both on ROM the five ROM fetches of the loop take 4 clocks: 32 clocks a loop instead of 22 (manual 1-2-3)
        double wantShared = frameClocks / 32;
        Check(Math.Abs(romShared - wantShared) < wantShared * 0.02, $"with both CPUs on ROM the SA-1's ROM cycles run at 5.37 MHz: {romShared} loops, {wantShared:F0} expected");
        int bw = CountRate(loopInIram: true, snesWaits: true, bwram: true);
        // the four data cycles on BW-RAM take 4 clocks: 22 + 8 = 30
        double wantBw = frameClocks / 30;
        Check(Math.Abs(bw - wantBw) < wantBw * 0.02, $"BW-RAM cycles run at 5.37 MHz: {bw} loops, {wantBw:F0} expected");
    }

    static void WiredInterrupts()
    {
        // the console to the SA-1: IRQ (CIE bit 7) and NMI (bit 4), and the message
        var rom = Sa1Rom();
        Put(rom, 0x1000, [.. Preamble, .. Set(0x220A, 0x90), .. Sleep]);
        Put(rom, 0x1100, Handler(0x00, 0x80));
        Put(rom, 0x1200, Handler(0x02, 0x10));
        var (s, chip, bus) = Boot(rom);
        Start(chip, 0x9000);
        s.RunFrame();
        chip.Write(0x2200, 0x83);
        s.RunFrame();
        Check(Word(chip.IRam, 0) == 1 && (bus.Read(0x2301) & 0x80) == 0, "CCNT bit 7: an IRQ to the SA-1 at CIV; its handler clears CFR bit 7 through CIC");
        Check((bus.Read(0x2301) & 0x0F) == 3, "CCNT bits 0-3 are the message the SA-1 reads in CFR");
        chip.Write(0x2200, 0x10);
        s.RunFrame();
        Check(Word(chip.IRam, 2) == 1 && Word(chip.IRam, 0) == 1, "CCNT bit 4: an NMI to the SA-1 at CNV");

        // the SA-1 to the console: IRQ with a message, and the mask
        foreach (bool masked in new[] { false, true })
        {
            rom = Sa1Rom();
            Put(rom, 0, [0x78, 0x18, 0xFB, 0x9C, 0x00, 0x10, 0x9C, 0x01, 0x10, .. Set(0x2201, masked ? 0x00 : 0x80), 0x58, 0xCB, 0x80, 0xFD]);
            // the console's IRQ handler: SFR to 1000h, SIC, one more in 1001h
            Put(rom, 0x0800, [0x48, 0xAD, 0x00, 0x23, 0x8D, 0x00, 0x10, .. Set(0x2202, 0x80), 0xEE, 0x01, 0x10, 0x68, 0x40]);
            Put(rom, 0x1000, [.. Preamble, .. Set(0x2209, 0x85), 0xCB, 0x80, 0xFD]);
            (s, chip, _) = Boot(rom);
            s.RunFrame();
            Start(chip, 0x9000);
            s.RunFrame();
            if (!masked)
                Check(s.PeekBus(0x7E1001) == 1 && s.PeekBus(0x7E1000) == 0x85,
                    $"SCNT 85h: an IRQ to the console, whose SFR shows bit 7 and the message 5 ({s.PeekBus(0x7E1001)}, {s.PeekBus(0x7E1000):X2})");
            else
            {
                Check(s.PeekBus(0x7E1001) == 0 && (chip.Read(0x2300, 0) & 0x80) != 0, "with SIE bit 7 clear the IRQ waits, its flag set (manual 5.3.2)");
                chip.Write(0x2201, 0x80);
                s.RunFrame();
                Check(s.PeekBus(0x7E1001) == 1, "and comes when SIE enables it");
            }
        }
    }

    /// <summary>Timer IRQs counted over ten frames after one settling frame.</summary>
    static int TimerCount(int tmc, int h, int v)
    {
        var rom = Sa1Rom();
        Put(rom, 0x1000, [.. Preamble, .. Set(0x220A, 0x40), .. Set(0x2212, h), .. Set(0x2213, h >> 8), .. Set(0x2214, v), .. Set(0x2215, v >> 8),
            .. Set(0x2210, tmc), .. Sleep]);
        Put(rom, 0x1100, Handler(0x00, 0x40));
        var (s, chip, _) = Boot(rom);
        Start(chip, 0x9000);
        s.RunFrame();
        int a = Word(chip.IRam, 0);
        for (int i = 0; i < 10; i++) s.RunFrame();
        return Word(chip.IRam, 0) - a;
    }

    static void WiredTimer()
    {
        int hOnly = TimerCount(0x01, 0x080, 0);
        Check(Math.Abs(hOnly - 2620) <= 3, $"H/V timer, HEN: an IRQ on every line at H = 80h ({hOnly} in 10 frames of 262 lines)");
        int both = TimerCount(0x03, 0x080, 100);
        Check(Math.Abs(both - 10) <= 1, $"HEN and VEN: one IRQ a frame at H 80h, V 100 ({both} in 10 frames)");
        int vOnly = TimerCount(0x02, 0, 200);
        Check(Math.Abs(vOnly - 10) <= 1, $"VEN alone: one IRQ a frame ({vOnly} in 10 frames)");
        int linear = TimerCount(0x81, 0x100, 0);
        double want = 10 * (1364.0 * 262 - 2) / (512 * 4);
        Check(Math.Abs(linear - want) <= 3, $"linear timer, HEN: an IRQ every 512 dots ({linear}, {want:F0} expected)");
        int off = TimerCount(0x00, 0x080, 100);
        Check(off == 0, "TMC 0: no timer IRQ");
    }

    static void WiredUnits()
    {
        var rom = Sa1Rom();
        Put(rom, 0x2000, 0x34, 0x12, 0x78, 0x56, 0xBC, 0x9A);
        Put(rom, 0x110010, 0xEF, 0xBE);
        Put(rom, 0x010010, 0x0D, 0xF0);
        var (_, chip, bus) = Boot(rom);
        bus.Write(0x2250, 0x00);
        bus.Write(0x2251, 0xFD); bus.Write(0x2252, 0xFF);
        bus.Write(0x2253, 0x07); bus.Write(0x2254, 0x00);
        int mr = bus.Read(0x2306) | bus.Read(0x2307) << 8 | bus.Read(0x2308) << 16 | bus.Read(0x2309) << 24;
        Check(mr == -21, $"the arithmetic unit on its ports: MCNT 0, MA -3, MB 7 gives MR -21 ({mr})");

        bus.Write(0x2259, 0x00); bus.Write(0x225A, 0x20); bus.Write(0x225B, 0x00);
        int w0 = bus.Read(0x230C) | bus.Read(0x230D) << 8;
        bus.Write(0x2258, 0x04);
        int w1 = bus.Read(0x230C) | bus.Read(0x230D) << 8;
        Check(w0 == 0x1234 && w1 == 0x8123, $"the bit reader on its ports: VDA 2000h reads 1234h; VBD 4 (fixed mode) shifts 4 bits: 8123h ({w0:X4}, {w1:X4})");
        bus.Write(0x2258, 0x88);
        bus.Write(0x225B, 0x00);
        int a0 = bus.Read(0x230C) | bus.Read(0x230D) << 8;
        int a1 = bus.Read(0x230C) | bus.Read(0x230D) << 8;
        Check(a0 == 0x1234 && a1 == 0x7812, $"auto-increment (VBD 88h): each read of VDP moves on 8 bits ({a0:X4}, {a1:X4})");
        chip.Write(0x2220, 0x01);
        bus.Write(0x2258, 0x00);
        bus.Write(0x2259, 0x10); bus.Write(0x225A, 0x00); bus.Write(0x225B, 0xC1);
        int hi = bus.Read(0x230C) | bus.Read(0x230D) << 8;
        Check(hi == 0xBEEF, $"VDA through the Super MMC (pins the untested choice): C1:0010 with CXB 1 reads ROM 110010h ({hi:X4})");

        // Jumpin' Derby's case: a 2 MiB cartridge, DXB 81h, VDA D7:3F7C; the start must land inside the ROM (173F7Ch, which the
        // plain offset folded into 2 MiB gives too), not read zeros past the end
        var small = Sa1Rom(0x200000);
        Put(small, 0x173F7C, 0x21, 0x43);
        var (_, chip2, bus2) = Boot(small);
        chip2.Write(0x2221, 0x81);
        bus2.Write(0x2258, 0x00);
        bus2.Write(0x2259, 0x7C); bus2.Write(0x225A, 0x3F); bus2.Write(0x225B, 0xD7);
        int jd = bus2.Read(0x230C) | bus2.Read(0x230D) << 8;
        Check(jd == 0x4321, $"VDA D7:3F7C on a 2 MiB cartridge with DXB 81h reads ROM 173F7Ch ({jd:X4})");
        chip2.Write(0x2221, 0x87);
        bus2.Write(0x225B, 0xD7);
        jd = bus2.Read(0x230C) | bus2.Read(0x230D) << 8;
        Check(jd == 0x4321, $"VDA beyond the ROM folds into it (pins the fold choice, unverified on hardware): D7:3F7C with DXB 87h, 773F7Ch, reads 173F7Ch ({jd:X4})");
    }

    static void WiredDma()
    {
        var rom = Sa1Rom();
        for (int i = 0; i < 16; i++) rom[0x1234 + i] = (byte)(0x40 + i * 3);
        var (s, chip, bus) = Boot(rom);
        // ROM to I-RAM: SDA C0:1234 through the MMC, 16 bytes to I-RAM 0100h; it starts with the write of DDA's middle byte
        bus.Write(0x2230, 0x80);
        bus.Write(0x2232, 0x34); bus.Write(0x2233, 0x12); bus.Write(0x2234, 0xC0);
        bus.Write(0x2238, 16); bus.Write(0x2239, 0);
        bus.Write(0x2235, 0x00); bus.Write(0x2236, 0x01);
        long start = chip.Clock;
        bool copied = true;
        for (int i = 0; i < 16; i++) copied &= chip.IRam[0x100 + i] == rom[0x1234 + i];
        Check(copied, "normal DMA, ROM to I-RAM: 16 bytes from C0:1234 to I-RAM 0100h");
        Check((bus.Read(0x2301) & 0x20) == 0, "the DMA's IRQ flag (CFR bit 5) is not set before the transfer time is over");
        chip.RunTo(start + 16 * SnesSa1.CycleFast + 8);
        Check((bus.Read(0x2301) & 0x20) != 0, "and is set when it is (2 master clocks a byte, ROM to I-RAM)");

        // I-RAM to BW-RAM starts on DDA's high byte
        bus.Write(0x220B, 0x20);
        bus.Write(0x2230, 0x86);
        bus.Write(0x2232, 0x00); bus.Write(0x2233, 0x01); bus.Write(0x2234, 0x00);
        bus.Write(0x2235, 0x00); bus.Write(0x2236, 0x05);
        Check(s.GetBatteryRam()![0x500] == 0xFF, "a DMA to BW-RAM does not start on DDA's middle byte");
        bus.Write(0x2237, 0x00);
        Check(s.GetBatteryRam()![0x500] == rom[0x1234] && s.GetBatteryRam()![0x50F] == rom[0x1243], "I-RAM to BW-RAM starts on DDA's high byte");

        // BW-RAM to I-RAM with DMA priority: the SA-1 CPU waits 4 master clocks a byte
        bus.Write(0x2230, 0xC1);
        bus.Write(0x2232, 0x00); bus.Write(0x2233, 0x05); bus.Write(0x2234, 0x00);
        bus.Write(0x2238, 8); bus.Write(0x2239, 0);
        long before = chip.Clock;
        bus.Write(0x2235, 0x00); bus.Write(0x2236, 0x02);
        long spent = chip.Clock - before;
        Check(chip.IRam[0x200] == rom[0x1234] && chip.IRam[0x207] == rom[0x123B], "BW-RAM to I-RAM");
        Check(spent == 2 * SnesSa1.CycleFast + 8 * SnesSa1.CycleSlow, $"with DCNT bit 6 (DMA priority) the SA-1 CPU waits for the 8 bytes ({spent} clocks)");
    }

    /// <summary>The SNES planar format of an 8 x 8 character: per row y and plane p the byte of that plane's bits, the left pixel
    /// in bit 7, planes 2k and 2k+1 interleaved per row in the k-th 16 bytes.</summary>
    static byte[] Planar(Func<int, int, int> pixel, int bpp)
    {
        var c = new byte[bpp * 8];
        for (int y = 0; y < 8; y++)
            for (int p = 0; p < bpp; p++)
            {
                int b = 0;
                for (int x = 0; x < 8; x++) b |= (pixel(x, y) >> p & 1) << (7 - x);
                c[(p >> 1) * 16 + y * 2 + (p & 1)] = (byte)b;
            }
        return c;
    }

    static void WiredCharConversion()
    {
        // type 2: the SA-1 CPU writes 64 pixels (4-bit) to BRF, the chip writes the character to I-RAM at DDA, then the next
        // character to the second half of the buffer
        var (s, chip, bus) = Boot(Sa1Rom());
        static int Pix(int ch, int x, int y) => (x * 3 + y * 5 + ch * 7 + x * y) & 15;
        bus.Write(0x2230, 0xA0);
        bus.Write(0x2231, 0x01);
        bus.Write(0x2235, 0x00); bus.Write(0x2236, 0x04);
        for (int ch = 0; ch < 2; ch++)
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 8; x++) bus.Write((uint)(0x2240 + (y & 1) * 8 + x), (byte)Pix(ch, x, y));
        bool ok = true;
        for (int ch = 0; ch < 2; ch++)
        {
            var want = Planar((x, y) => Pix(ch, x, y), 4);
            for (int i = 0; i < want.Length; i++) ok &= chip.IRam[0x400 + ch * 32 + i] == want[i];
        }
        Check(ok, "character conversion 2 (4-bit): two characters written pixel by pixel come out planar at DDA and DDA + 32");

        // type 1: a packed 4-bit bitmap, 2 characters wide and 2 high, at BW-RAM 1000h; the console reads it as characters
        static int Bit(int x, int y) => (x * 5 + y * 3 + (x ^ y)) & 15;
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x += 2) chip.Poke((uint)(0x401000 + y * 8 + x / 2), (byte)(Bit(x, y) | Bit(x + 1, y) << 4));
        bus.Write(0x2230, 0xB0);
        chip.Write(0x2201, 0x20);
        chip.Write(0x2232, 0x00); chip.Write(0x2233, 0x10); chip.Write(0x2234, 0x40);
        chip.Write(0x2231, 0x05);
        chip.Write(0x2235, 0x00); chip.Write(0x2236, 0x06);
        Check((chip.Read(0x2300, 0) & 0x20) != 0 && chip.SnesIrq, "character conversion 1: DDA's write raises SFR bit 5 and, with SIE bit 5, the console's IRQ");
        ok = true;
        for (int c = 0; c < 4; c++)
        {
            int cx = (c & 1) * 8, cy = (c >> 1) * 8;
            var want = Planar((x, y) => Bit(cx + x, cy + y), 4);
            for (int i = 0; i < 32; i++) ok &= chip.Read(0x401000 + c * 32 + i, 0) == want[i];
        }
        Check(ok, "character conversion 1: the console's reads from SDA on return the bitmap as 4-bit characters, row by row of the virtual VRAM");
        bool buffered = true;
        var last = Planar((x, y) => Bit(8 + x, 8 + y), 4);
        for (int i = 0; i < 32; i++) buffered &= chip.IRam[0x620 + i] == last[i];
        Check(buffered, "and the characters pass through the I-RAM buffer at DDA, the halves in turn");
        chip.Write(0x2231, 0x85);
        Check(chip.Read(0x401000, 0) == (byte)(Bit(0, 0) | Bit(1, 0) << 4), "CDMA bit 7 ends it: BW-RAM reads as itself again");
        _ = s;
    }

    static void WiredStates()
    {
        var rom = Sa1Rom();
        Put(rom, 0x1000, [.. Preamble, .. Set(0x220A, 0x40), .. Set(0x2212, 0x40), .. Set(0x2210, 0x01), 0x58, .. CountLoop]);
        Put(rom, 0x1100, Handler(0x10, 0x40));
        var (s, chip, _) = Boot(rom);
        Start(chip, 0x9000);
        for (int i = 0; i < 5; i++) s.RunFrame();
        var state = s.SaveState();
        var (b, chipB, _) = Boot(rom);
        b.LoadState(state);
        for (int i = 0; i < 60; i++) { s.RunFrame(); b.RunFrame(); }
        Check(s.StateHash() == b.StateHash() && chip.IRam.AsSpan().SequenceEqual(chipB.IRam) && Word(chip.IRam, 0x10) > 0,
            "a save state carries the SA-1 (CPU, I-RAM, timer, ports): a second console loaded from it runs on alike for 60 frames");

        using var raw = new MemoryStream();
        s.SaveStateRaw(raw);
        var snapshot = raw.ToArray();
        for (int i = 0; i < 30; i++) s.RunFrame();
        uint first = s.StateHash();
        s.LoadStateRaw(snapshot);
        for (int i = 0; i < 30; i++) s.RunFrame();
        Check(s.StateHash() == first, "the raw state (rewind, run-ahead, netplay) replays the SA-1 alike");
    }

    /// <summary>A console program at 00:8000: a short wait (the SA-1 is counting by then), one general DMA of 256 bytes on channel
    /// 0 between the fixed address <paramref name="chipAddress"/> in the SA-1's space and work RAM 7E:2000 (through $2180), then,
    /// after a DMA into the chip, a long read of that address stored at 7E:0100.</summary>
    static byte[] ConsoleDma(bool intoChip, uint chipAddress)
    {
        var p = new List<byte> { 0x78, 0xA2, 0x00, 0xCA, 0xD0, 0xFD }; // sei; ldx #0; dex; bne
        void Sta(int port, int v) => p.AddRange(Set(port, v));
        Sta(0x2181, 0x00); Sta(0x2182, 0x20); Sta(0x2183, 0x00);
        Sta(0x4300, intoChip ? 0x88 : 0x08); // fixed A-bus address; B to A when into the chip
        Sta(0x4301, 0x80);
        Sta(0x4302, (int)(chipAddress & 0xFF)); Sta(0x4303, (int)(chipAddress >> 8 & 0xFF)); Sta(0x4304, (int)(chipAddress >> 16));
        Sta(0x4305, 0x00); Sta(0x4306, 0x01);
        Sta(0x420B, 0x01);
        if (intoChip) p.AddRange([0xAF, (byte)chipAddress, (byte)(chipAddress >> 8), (byte)(chipAddress >> 16), 0x8F, 0x00, 0x01, 0x7E]);
        p.AddRange([0x80, 0xFE]);
        return [.. p];
    }

    /// <summary>The console's DMA against an SA-1 counting loop (I-RAM 0 or BW-RAM 0): the 256 bytes read (DMA from the chip) or,
    /// after 256 bytes of work RAM were written into the counter's low byte, how far the count got past the last byte written.</summary>
    static (byte[] Read, int Left) DmaAgainstCount(bool bwram, bool intoChip)
    {
        var rom = Sa1Rom();
        byte[] loop = bwram ? [.. Preamble, .. Set(0x2227, 0x80), 0xC2, 0x20, 0xEE, 0x00, 0x60, 0x80, 0xFB] : [.. Preamble, .. CountLoop];
        Put(rom, 0x1000, loop);
        Put(rom, 0, ConsoleDma(intoChip, bwram ? 0x400000u : 0x003000u));
        var (s, chip, _) = Boot(rom);
        Start(chip, 0x9000);
        s.RunFrame();
        var read = new byte[256];
        for (int i = 0; i < 256; i++) read[i] = s.PeekBus(0x7E2000 + i);
        return (read, (s.PeekBus(0x7E0100) - s.PeekBus(0x7E20FF)) & 0xFF);
    }

    static void WiredConsoleSide()
    {
        // each console access to the chip first brings the SA-1 up to the console's time (SnesSa1.CatchUp); a DMA runs between
        // two instructions, so without it the SA-1 stands still for the whole transfer
        var (iramRead, _) = DmaAgainstCount(bwram: false, intoChip: false);
        int spread = (iramRead[255] - iramRead[0]) & 0xFF;
        Check(spread > 40, $"the console's reads of I-RAM catch the SA-1 up: a 256-byte DMA of the SA-1's I-RAM counter sees it climb by {spread}");
        var (bwRead, _) = DmaAgainstCount(bwram: true, intoChip: false);
        spread = (bwRead[255] - bwRead[0]) & 0xFF;
        Check(spread > 30, $"the console's reads of BW-RAM (bank 40) catch the SA-1 up: the counter climbs by {spread} during the DMA");
        var (_, iramLeft) = DmaAgainstCount(bwram: false, intoChip: true);
        Check(iramLeft < 20, $"the console's writes to I-RAM catch the SA-1 up: right after a 256-byte DMA into the counter it is {iramLeft} past the last byte written (about 70 if the SA-1 ran only after the DMA)");
        var (_, bwLeft) = DmaAgainstCount(bwram: true, intoChip: true);
        Check(bwLeft < 20, $"the console's writes to BW-RAM (bank 40) catch the SA-1 up: right after a 256-byte DMA into the counter it is {bwLeft} past the last byte written");

        // MEMSEL: SA-1 boards have no 3.58 MHz mode (manual 3.3.6.1), so a loop from bank 80 runs alike after $420D = 1
        int Loops(bool fast)
        {
            var rom = Sa1Rom();
            Put(rom, 0, 0x78, 0x5C, 0x10, 0x80, 0x80); // sei; jml 80:8010 (ROM 200010h, EXB = 2)
            Put(rom, 0x200010, [.. Set(0x420D, fast ? 1 : 0), 0x18, 0xFB, 0xC2, 0x20, 0xE6, 0x00, 0x80, 0xFC]); // clc; xce; rep #20h; inc $00; bra
            var (s, _, _) = Boot(rom);
            s.RunFrame();
            int a = s.PeekBus(0x7E0000) | s.PeekBus(0x7E0001) << 8;
            s.RunFrame();
            return ((s.PeekBus(0x7E0000) | s.PeekBus(0x7E0001) << 8) - a) & 0xFFFF;
        }
        int slow = Loops(false), fast = Loops(true);
        Check(slow > 1000 && slow == fast, $"MEMSEL is ignored on an SA-1 board: a loop in bank 80 runs {fast} times a frame after $420D = 1, {slow} without");

        // the "iram" memory space (debugger, RAM search, cheats)
        var (s2, chip2, _) = Boot(Sa1Rom());
        var iram = s2.Memory.FirstOrDefault(m => m.Name == "iram");
        iram?.Poke(5, 0x99);
        Check(iram != null && iram.Size == 0x800 && iram.Searchable && iram.BaseAddress == 0x3000 && chip2.IRam[5] == 0x99,
            "the memory space \"iram\": 2 KiB, searchable, at 3000h, and a poke shows in the chip's I-RAM");
    }

    static T Field<T>(object o, string name) =>
        (T)o.GetType().GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(o)!;

    static void SetField(object o, string name, object value) =>
        o.GetType().GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(o, value);

    static void WiredStateChecks()
    {
        // the SA-1's clock is part of the desync hash (netplay, replays)
        var (s, chip, bus) = Boot(Sa1Rom());
        s.RunFrame();
        uint h = s.StateHash();
        SetField(chip, "_clock", chip.Clock + 2);
        Check(s.StateHash() != h, "StateHash covers the SA-1's clock");
        h = s.StateHash();
        chip.IRam[0x700] ^= 0xFF;
        Check(s.StateHash() != h, "StateHash covers the SA-1's I-RAM");
        h = s.StateHash();
        chip.Cpu.E = !chip.Cpu.E;
        Check(s.StateHash() != h, "StateHash covers the SA-1 CPU's emulation flag");
        chip.Cpu.E = !chip.Cpu.E;

        // the debugger's and cheats' bus view: peek and poke reach I-RAM and BW-RAM without side effects
        s.PokeBus(0x003005, 0x5A);
        Check(chip.IRam[5] == 0x5A && s.PeekBus(0x003005) == 0x5A, $"PokeBus / PeekBus reach I-RAM at 00:3005 ({chip.IRam[5]:X2}, {s.PeekBus(0x003005):X2})");
        s.PokeBus(0x400010, 0xA7);
        Check(s.Cart!.Sram[0x10] == 0xA7 && s.PeekBus(0x400010) == 0xA7, $"PokeBus / PeekBus reach BW-RAM at 40:0010 ({s.Cart.Sram[0x10]:X2}, {s.PeekBus(0x400010):X2})");

        // a damaged state with a negative bit-reader position: refused on load, and the window read does not throw
        var bits = Field<SnesSa1BitReader>(chip, "_bits");
        SetField(bits, "_bitPosition", -64L);
        bool readOk;
        try { _ = bus.Read(0x230C); readOk = true; }
        catch (IndexOutOfRangeException) { readOk = false; }
        var state = s.SaveState();
        var (b, chipB, busB) = Boot(Sa1Rom());
        b.RunFrame();
        uint hb = b.StateHash();
        bool refused;
        try { b.LoadState(state); refused = false; }
        catch (InvalidDataException) { refused = true; }
        Check(readOk && refused && b.StateHash() == hb && chipB.Cpu != null && busB.Read(0x230C) == busB.Read(0x230C),
            $"a state with the bit reader at position -64 is refused and the console unchanged; the window reads without throwing (read {readOk}, refused {refused})");
    }

    /// <summary>An SA-1 cartridge with MSU-1 files: the console reaches the MSU-1 at 2000-2007 and the SA-1 at 2200-3FFF, and its
    /// state round-trips with the MSU-1 section and without it.</summary>
    static void WiredMsu()
    {
        var rom = Sa1Rom();
        // sei; lda $2002; sta $7E0100; lda $3005; sta $7E0101; bra *
        Put(rom, 0, 0x78, 0xAD, 0x02, 0x20, 0x8F, 0x00, 0x01, 0x7E, 0xAD, 0x05, 0x30, 0x8F, 0x01, 0x01, 0x7E, 0x80, 0xFE);
        static SnesMsuMedia Media() => new("sa1msu", file => file == "sa1msu.msu" ? new MemoryStream(new byte[16]) : null);
        Snes Make(bool msu)
        {
            var s = new Snes { MsuMedia = msu ? Media() : null };
            s.Apu.DiscardOutput = true;
            s.Load(rom);
            ((SnesSa1)s.Coprocessor!).IRam[5] = 0x6C;
            s.RunFrame();
            return s;
        }
        static string? Error(Action a) { try { a(); return null; } catch (InvalidDataException e) { return e.Message; } }

        var with = Make(true);
        Check(with.Msu != null && with.PeekBus(0x7E0100) == (byte)'S' && with.PeekBus(0x7E0101) == 0x6C,
            $"on an SA-1 cartridge the console reads the MSU-1 ID at 2002 and I-RAM at 3005 ({with.PeekBus(0x7E0100):X2}, {with.PeekBus(0x7E0101):X2})");
        byte[] good = with.SaveState();
        with.RunFrame();
        string? err = Error(() => with.LoadState(good));
        Check(err == null && with.SaveState().AsSpan().SequenceEqual(good), $"an SA-1 state with the MSU-1 section round-trips ({err ?? "loaded"})");

        var plain = Make(false);
        byte[] bare = plain.SaveState();
        plain.RunFrame();
        err = Error(() => plain.LoadState(bare));
        Check(err == null && plain.SaveState().AsSpan().SequenceEqual(bare), $"an SA-1 state without the MSU-1 section round-trips ({err ?? "loaded"})");
        uint hash = plain.StateHash();
        err = Error(() => plain.LoadState(good));
        Check(err != null && plain.StateHash() == hash, $"an SA-1 state with the MSU-1 section is refused without the files, the console unchanged ({err})");
        var other = Make(true);
        err = Error(() => other.LoadState(bare));
        Check(err == null && other.Msu != null && ((SnesSa1)other.Coprocessor!).IRam.AsSpan().SequenceEqual(((SnesSa1)plain.Coprocessor!).IRam),
            $"an SA-1 state without the section loads into the game with the files, the chip at power-on ({err ?? "loaded"})");
    }
}
