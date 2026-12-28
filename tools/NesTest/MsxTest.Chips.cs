using MsxCore;

// msxtest's chip tests: the AY-3-8910, the cartridge mappers and their detection, the V9938 and the cassette.
static partial class MsxTest
{
    static void Psg()
    {
        var p = new Ay8910();
        void W(int r, int v) { p.WriteAddress((byte)r); p.WriteData((byte)v); }
        W(7, 0x3E); // tone A on, the rest off
        W(8, 15);
        W(0, 10); W(1, 0);
        int changes = 0;
        float last = p.Output();
        for (int i = 0; i < 200; i++) { p.Tick(); float o = p.Output(); if (o != last) changes++; last = o; }
        // period 10: the square wave flips every 10 chip clocks / 8, so every 5 ticks of 16 clocks (a tone of clock / (16 TP))
        Check(changes is >= 38 and <= 42, $"PSG: tone period 10 flips every 5 ticks ({changes} changes in 200)");
        W(8, 0);
        Check(p.Output() == 0, "PSG: volume 0 is silent");
        p.WriteAddress(1);
        Check(p.ReadData() == 0, "PSG: registers read back");
        W(1, 0xFF);
        p.WriteAddress(1);
        Check(p.ReadData() == 0x0F, "PSG: R1 keeps 4 bits");
        // envelope shape 0Dh (attack, hold): rises to 15 and stays
        W(7, 0x3F); W(8, 0x10); W(11, 1); W(12, 0); W(13, 0x0D);
        for (int i = 0; i < 2000; i++) p.Tick();
        float held = p.Output();
        for (int i = 0; i < 500; i++) p.Tick();
        Check(held > 0 && Math.Abs(p.Output() - held) < 1e-6, "PSG: envelope 0Dh rises and holds");
        // port A reads the joystick through the callback
        p.ReadPortA = () => 0x3E;
        W(7, 0x80);
        p.WriteAddress(14);
        Check(p.ReadData() == 0x3E, "PSG: R14 reads port A's lines");
    }

    static byte[] Banked(int kb)
    {
        var r = new byte[kb * 1024];
        for (int b = 0; b < r.Length / 0x2000; b++) { r[b * 0x2000] = (byte)b; r[b * 0x2000 + 1] = 0xA5; }
        r[0] = (byte)'A'; r[1] = (byte)'B';
        return r;
    }

    /// <summary>Sets the last four bytes of <paramref name="data"/> so that its CRC-32 is <paramref name="crc"/> (the CRC's
    /// register worked back through those bytes: each step's table entry is the one whose top byte matches).</summary>
    static void ForceCrc(byte[] data, uint crc)
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ c >> 1 : c >> 1;
            table[n] = c;
        }
        uint reg = 0xFFFFFFFF;
        for (int i = 0; i < data.Length - 4; i++) reg = reg >> 8 ^ table[(reg ^ data[i]) & 0xFF];
        // backwards from the final register: the table index of each of the four steps
        var idx = new int[4];
        uint want = ~crc;
        for (int k = 3; k >= 0; k--)
        {
            idx[k] = Array.FindIndex(table, t => t >> 24 == want >> 24);
            want = (want ^ table[idx[k]]) << 8;
        }
        // forwards: the byte that makes each step use that index
        for (int k = 0; k < 4; k++)
        {
            data[data.Length - 4 + k] = (byte)((reg ^ (uint)idx[k]) & 0xFF);
            reg = reg >> 8 ^ table[idx[k]];
        }
    }

    static void Mappers()
    {
        // ASCII 8: 6000h/6800h/7000h/7800h select the 8 KB banks of 4000h/6000h/8000h/A000h
        var a8 = new MsxCartridge(Banked(256), MsxMapper.Ascii8);
        a8.Write(0x6000, 5); a8.Write(0x6800, 6); a8.Write(0x7000, 7); a8.Write(0x7800, 8);
        Check(a8.Read(0x4000) == 5 && a8.Read(0x6000) == 6 && a8.Read(0x8000) == 7 && a8.Read(0xA000) == 8, "ASCII8: four 8 KB banks");
        // ASCII 16: 6000h / 7000h select 16 KB banks of 4000h / 8000h
        var a16 = new MsxCartridge(Banked(256), MsxMapper.Ascii16);
        a16.Write(0x6000, 3); a16.Write(0x7000, 5);
        Check(a16.Read(0x4000) == 6 && a16.Read(0x6000) == 7 && a16.Read(0x8000) == 10 && a16.Read(0xA000) == 11, "ASCII16: two 16 KB banks");
        // Konami: 4000h fixed to bank 0; 6000h, 8000h, A000h written in their areas
        var k = new MsxCartridge(Banked(256), MsxMapper.Konami);
        k.Write(0x4000, 9); k.Write(0x6000, 4); k.Write(0x8000, 12); k.Write(0xA000, 13);
        Check(k.Read(0x4000) == (byte)'A' && k.Read(0x6000) == 4 && k.Read(0x8000) == 12 && k.Read(0xA000) == 13, "Konami: 4000h fixed, three switched banks");
        // Konami SCC: 5000h/7000h/9000h/B000h; bank 3Fh at 9000h opens the SCC at 9800h
        var s = new MsxCartridge(Banked(512), MsxMapper.KonamiScc);
        s.Write(0x5000, 1); s.Write(0x7000, 2); s.Write(0x9000, 3); s.Write(0xB000, 4);
        Check(s.Read(0x4000) == 1 && s.Read(0x6000) == 2 && s.Read(0x8000) == 3 && s.Read(0xA000) == 4, "Konami SCC: four switched banks");
        s.Write(0x9000, 0x3F);
        s.Write(0x9800, 0x55);
        Check(s.Read(0x9800) == 0x55 && s.Scc != null, "Konami SCC: the SCC's wave RAM at 9800h when the bank is 3Fh");
        // ASCII 8 with SRAM: a bank number past the ROM shows the RAM, writable at 8000h-BFFFh
        var sr = new MsxCartridge(Banked(128), MsxMapper.Ascii8Sram);
        sr.Write(0x7000, 0x20); // 128 KB = 16 banks: 20h has the RAM bit
        sr.Write(0x8000, 0x42);
        Check(sr.Read(0x8000) == 0x42 && sr.Sram is { } ram && ram[0] == 0x42, "ASCII8 SRAM: the battery RAM maps and keeps writes");
        // R-Type: 16 KB segment 0Fh fixed at 4000h (its header is there), 7000h-77FFh switches 8000h
        var rt = new MsxCartridge(Banked(384), MsxMapper.RType);
        bool rtStart = rt.Read(0x4000) == 0x1E && rt.Read(0x6000) == 0x1F && rt.Read(0x8000) == (byte)'A'; // segment 0 at 8000h
        rt.Write(0x7000, 5);
        rt.Write(0x7800, 9); // past the register: not a bank write
        Check(rtStart && rt.Read(0x8000) == 10 && rt.Read(0xA000) == 11 && rt.Read(0x4000) == 0x1E,
            "R-Type: segment 0Fh fixed at 4000h, 7000h-77FFh selects 8000h's segment");
        // Harry Fox: 16 KB segments 0 / 1 at reset, 6000h switches 4000h, 7000h switches 8000h
        var hf = new MsxCartridge(Banked(64), MsxMapper.HarryFox);
        bool hfStart = hf.Read(0x4000) == (byte)'A' && hf.Read(0x6000) == 1 && hf.Read(0x8000) == 2 && hf.Read(0xA000) == 3;
        hf.Write(0x6000, 3); hf.Write(0x7000, 2);
        Check(hfStart && hf.Read(0x4000) == 6 && hf.Read(0x6000) == 7 && hf.Read(0x8000) == 4 && hf.Read(0xA000) == 5,
            "Harry Fox: segments 0 and 1 at reset, 6000h / 7000h select the 16 KB segments of 4000h / 8000h");
        // a cartridge in the known-board table is taken by its CRC, whatever its stores say: ASCII 8 stores everywhere, but the
        // CRC of Aleste (an ASCII 16 board)
        var known = Banked(256);
        foreach (var (i, hi) in new[] { (0, 0x68), (1, 0x78), (2, 0x68), (3, 0x78), (4, 0x68), (5, 0x78), (6, 0x68), (7, 0x78), (8, 0x68), (9, 0x78) })
        { int at = 0x100 + i * 3; known[at] = 0x32; known[at + 1] = 0; known[at + 2] = (byte)hi; }
        var plainA8 = MsxCartridge.Detect(known, "x");
        ForceCrc(known, 0xC29EDD84);
        Check(plainA8 == MsxMapper.Ascii8 && NesCore.Cartridge.Crc32Of(known) == 0xC29EDD84 && MsxCartridge.Detect(known, "x") == MsxMapper.Ascii16,
            $"Detect: a cartridge in the known-board table gets its board by CRC ({plainA8} by its stores, {MsxCartridge.Detect(known, "x")} by CRC)");
        // plain 32 KB at 4000h
        var p = new MsxCartridge(Banked(32), MsxMapper.Plain);
        Check(p.Read(0x4000) == (byte)'A' && p.Read(0x6000) == 1 && p.Read(0x8000) == 2 && p.Read(0x0000) == p.Read(0x8000) && p.Read(0xC000) == 0xFF,
            "Plain 32 KB: at 4000h-BFFFh, page 0 showing its second half (the mirror page-0 starters use)");
        // detection: Konami SCC writes (LD (5000h),A ... LD (B000h),A) and ASCII 8 writes (6000h ... 7800h)
        var dk = Banked(256);
        for (int i = 0; i < 4; i++) { int at = 0x100 + i * 3; dk[at] = 0x32; dk[at + 1] = 0x00; dk[at + 2] = (byte)(0x50 + i * 0x20); }
        Check(MsxCartridge.Detect(dk, "x") == MsxMapper.KonamiScc, $"Detect: Konami SCC by its bank writes ({MsxCartridge.Detect(dk, "x")})");
        var da = Banked(256);
        foreach (var (i, hi) in new[] { (0, 0x60), (1, 0x68), (2, 0x70), (3, 0x78) }) { int at = 0x100 + i * 3; da[at] = 0x32; da[at + 1] = 0; da[at + 2] = (byte)hi; }
        Check(MsxCartridge.Detect(da, "x") == MsxMapper.Ascii8, $"Detect: ASCII8 by its bank writes ({MsxCartridge.Detect(da, "x")})");
        Check(MsxCartridge.Detect(Banked(32), "x") == MsxMapper.Plain, "Detect: 32 KB is plain");
        // the MSX2 memory mapper: ports FCh-FFh select the 16 KB segments
        var mm = new MsxMapperRam(256);
        mm.PowerOn();
        mm.Reset();
        mm.WritePort(2, 5);
        mm.Write(0x8000, 0x77);
        mm.WritePort(2, 6);
        bool other = mm.Read(0x8000) != 0x77;
        mm.WritePort(0, 5);
        Check(other && mm.Read(0x0000) == 0x77, "Memory mapper: segments move between pages");
    }

    static V9938 Vdp9938(out Action<int, int> reg)
    {
        var v = new V9938();
        v.PowerOn();
        reg = (r, x) => { v.WriteControl((byte)x, 0); v.WriteControl((byte)(0x80 | r), 0); };
        return v;
    }

    static void V9938Ports()
    {
        var v = Vdp9938(out var reg);
        // a write at 1ABCDh through R14 and the address
        reg(14, 6);
        v.WriteControl(0xCD, 0); v.WriteControl(0x40 | 0x2B, 0);
        v.WriteData(0x5A, 0);
        Check(v.Vram[0x1ABCD] == 0x5A, "V9938: R14 gives the address's top bits");
        // reading back with the prefetch
        reg(14, 6);
        v.WriteControl(0xCD, 0); v.WriteControl(0x2B, 0);
        Check(v.ReadData(0) == 0x5A, "V9938: reads prefetch");
        // the address counter carries into R14
        reg(14, 0);
        v.WriteControl(0xFF, 0); v.WriteControl(0x40 | 0x3F, 0);
        v.WriteData(1, 0); v.WriteData(2, 0);
        Check(v.Vram[0x3FFF] == 1 && v.Vram[0x4000] == 2 && v.Register(14) == 1, "V9938: the address counter carries into R14");
        // indirect register writes with auto-increment
        reg(17, 32);
        v.WriteIndirect(0x11, 0); v.WriteIndirect(0x22, 0);
        Check(v.Register(32) == 0x11 && v.Register(33) == 0x22, "V9938: R17 / port 9Bh write registers in turn");
        // status S2 has its fixed bits; S1's ID is 0 (V9938)
        reg(15, 2);
        Check((v.ReadStatus(0) & 0x0C) == 0x0C, "V9938: S2's bits 3-2 read 1");
        reg(15, 1);
        Check((v.ReadStatus(0) & 0x3E) == 0, "V9938: S1's ID is 0");
        reg(15, 0);
        // the palette: colour 1 = R7 G0 B0
        reg(16, 1);
        v.WritePalette(0x70, 0); v.WritePalette(0x00, 0);
        Check(v.PaletteData[2] == 0x70 && v.PaletteData[3] == 0 && v.Register(16) == 2, "V9938: palette writes and R16 counts");
        // the frame interrupt at line 212 with LN, the line interrupt at R19
        reg(1, 0x60); reg(9, 0x80); reg(0, 0x10); reg(19, 50);
        bool irqAt50 = false, frame = false;
        for (int line = 0; line < 262; line++)
        {
            v.StartLine(line, line * 228L);
            if (line == 50 && v.Irq(line * 228L + 227)) irqAt50 = true;
            if (line == 212 && v.Irq(line * 228L + 10)) frame = true;
            if (line == 50) { reg(15, 1); v.ReadStatus(line * 228L + 227); reg(15, 0); }
        }
        v.EndFrame();
        Check(irqAt50, "V9938: the line interrupt at R19");
        Check(frame && (v.ReadStatus(0) & 0x80) != 0, "V9938: the frame interrupt after 212 lines");
        Check(v.FrameHeight == 212, $"V9938: LN gives 212 lines ({v.FrameHeight})");
    }

    static void RunCommand(V9938 v, Action<int, int> reg, int sx, int sy, int dx, int dy, int nx, int ny, int clr, int arg, int cmd)
    {
        int[] r = [sx, sx >> 8, sy, sy >> 8, dx, dx >> 8, dy, dy >> 8, nx, nx >> 8, ny, ny >> 8, clr, arg];
        for (int i = 0; i < r.Length; i++) reg(32 + i, r[i] & 0xFF);
        reg(46, cmd);
        v.FinishCommand();
    }

    static void V9938Commands()
    {
        var v = Vdp9938(out var reg);
        // GRAPHIC 4 (SCREEN 5): M5-M1 = 01100
        reg(0, 0x06); reg(1, 0x40);
        // HMMV: fill 16x4 dots at (8,10) with 0x12
        RunCommand(v, reg, 0, 0, 8, 10, 16, 4, 0x12, 0, 0xC0);
        Check(v.Vram[10 * 128 + 4] == 0x12 && v.Vram[13 * 128 + 11] == 0x12 && v.Vram[14 * 128 + 4] == 0 && v.Vram[10 * 128 + 12] == 0, "V9938 G4: HMMV fills bytes");
        reg(15, 2);
        Check((v.ReadStatus(0) & 1) == 0, "V9938: CE clear after the command");
        reg(15, 0);
        Check((v.Register(38) | v.Register(39) << 8) == 14, "V9938: DY after HMMV is the next row");
        // LMMV with OR: colour 4 ORed on a dot
        RunCommand(v, reg, 0, 0, 8, 10, 1, 1, 0x04, 0, 0x82);
        Check(v.Vram[10 * 128 + 4] == 0x52, $"V9938 G4: LMMV OR on the left dot ({v.Vram[10 * 128 + 4]:X2})");
        // PSET then POINT
        RunCommand(v, reg, 0, 0, 101, 20, 0, 0, 0x0B, 0, 0x50);
        RunCommand(v, reg, 101, 20, 0, 0, 0, 0, 0, 0, 0x40);
        reg(15, 7);
        Check(v.ReadStatus(0) == 0x0B, "V9938 G4: PSET and POINT");
        reg(15, 0);
        // LMMM: copy a 4x2 block to the left (DIX)
        RunCommand(v, reg, 8, 10, 60, 30, 4, 2, 0, 0, 0x90);
        Check(v.Vram[30 * 128 + 30] == 0x52 && v.Vram[31 * 128 + 31] == 0x12, "V9938 G4: LMMM copies dots");
        // TIMP: transparent colour 0 leaves the destination
        RunCommand(v, reg, 0, 0, 200, 40, 2, 1, 0x05, 0, 0x80);
        RunCommand(v, reg, 0, 0, 200, 40, 2, 1, 0x00, 0, 0x88);
        Check(v.Vram[40 * 128 + 100] == 0x55, "V9938 G4: TIMP skips colour 0");
        // LINE from (0,100) 10 long, 5 short, colour 3
        RunCommand(v, reg, 0, 0, 0, 100, 10, 5, 3, 0, 0x70);
        int dots = 0;
        for (int y = 100; y <= 106; y++) for (int x = 0; x < 12; x++) if (((v.Vram[y * 128 + x / 2] >> ((1 - (x & 1)) * 4)) & 15) == 3) dots++;
        Check(dots == 11, $"V9938 G4: LINE draws NX + 1 dots ({dots})");
        // SRCH: find colour 3 searching right from (0,103)
        RunCommand(v, reg, 0, 103, 0, 0, 0, 0, 3, 0, 0x60);
        reg(15, 2);
        bool found = (v.ReadStatus(0) & 0x10) != 0;
        reg(15, 8);
        int bx = v.ReadStatus(0);
        reg(15, 0);
        Check(found && bx > 0 && bx < 12, $"V9938 G4: SRCH finds the border colour (x {bx})");
        // HMMC: the CPU's bytes through R44 while TR is set
        int[] r = [0, 0, 0, 0, 16, 0, 50, 0, 4, 0, 1, 0, 0xAB, 0];
        for (int i = 0; i < r.Length; i++) reg(32 + i, r[i]);
        reg(46, 0xF0);
        v.FinishTransfer();
        reg(15, 2);
        bool tr = (v.ReadStatus(0) & 0x80) != 0;
        reg(15, 0);
        reg(44, 0xCD);
        v.FinishCommand();
        Check(tr && v.Vram[50 * 128 + 8] == 0xAB && v.Vram[50 * 128 + 9] == 0xCD, "V9938 G4: HMMC takes the CPU's bytes");
        // YMMM: rows 10-11 from X 0 to the right edge, copied to rows 70-71
        RunCommand(v, reg, 0, 10, 0, 70, 0, 2, 0, 0, 0xE0);
        Check(v.Vram[70 * 128 + 4] == 0x52 && v.Vram[71 * 128 + 11] == 0x12, "V9938 G4: YMMM copies rows");
        // GRAPHIC 7 (SCREEN 8): one byte a dot, the banks interleaved
        reg(0, 0x0E); reg(1, 0x40);
        RunCommand(v, reg, 0, 0, 3, 1, 1, 1, 0xE7, 0, 0x50);
        int a = 1 * 256 + 3;
        Check(v.Vram[((a & 1) << 16) | (a >> 1)] == 0xE7, "V9938 G7: PSET writes the interleaved byte");
        // GRAPHIC 5 (SCREEN 6): four dots a byte
        reg(0, 0x08); reg(1, 0x40);
        RunCommand(v, reg, 0, 0, 2, 0, 0, 0, 3, 0, 0x50);
        Check(v.Vram[0] == 0x0C, $"V9938 G5: PSET on the third dot ({v.Vram[0]:X2})");
        // the command takes time: an HMMV of 256x10 bytes at the measured speed does not finish in 100 cycles
        reg(0, 0x06); reg(1, 0x40);
        int[] h = [0, 0, 0, 0, 0, 0, 200, 0, 0, 0, 10, 0, 0x33, 0];
        for (int i = 0; i < h.Length; i++) reg(32 + i, h[i]);
        v.WriteControl(0xC0, 1000); v.WriteControl(0x80 | 46, 1000);
        reg(15, 2);
        bool busy = (v.ReadStatus(1100) & 1) != 0;
        bool done = (v.ReadStatus(1000 + 1280 * 12) & 1) == 0;
        reg(15, 0);
        Check(busy && done, "V9938: HMMV runs at about 10.6 CPU cycles a byte");
    }

    static void V9938Sprites()
    {
        var v = Vdp9938(out var reg);
        // GRAPHIC 4, sprites 8x8, attribute table at 7600h (colour table 7400h), patterns at 7800h
        reg(0, 0x06); reg(1, 0x40); reg(5, 0xEC); reg(11, 0); reg(6, 0x0F); reg(8, 0x08);
        void Poke(int a, int b) { v.Vram[a] = (byte)b; }
        for (int i = 0; i < 8; i++) Poke(0x7800 + i, 0xFF);
        // nine sprites on line 20 (Y = 19), then the end mark
        for (int s = 0; s < 9; s++)
        {
            Poke(0x7600 + s * 4, 19); Poke(0x7600 + s * 4 + 1, s * 10); Poke(0x7600 + s * 4 + 2, 0);
            for (int r = 0; r < 16; r++) Poke(0x7400 + s * 16 + r, 2 + s);
        }
        Poke(0x7600 + 9 * 4, 216);
        // palette colour 2 bright red
        reg(16, 2); v.WritePalette(0x70, 0); v.WritePalette(0, 0);
        for (int line = 0; line < 30; line++) v.StartLine(line, line * 228L);
        reg(15, 0);
        byte s0 = v.ReadStatus(0);
        Check((s0 & 0x40) != 0 && (s0 & 0x1F) == 8, $"V9938 sprite mode 2: the ninth sprite on a line is flagged ({s0:X2})");
        v.EndFrame();
        uint px = v.Frame[20 * v.FrameWidth + 1];
        Check(px == 0xFFFF0000u, $"V9938 sprite mode 2: sprite 0 drawn in its line colour ({px:X8})");
        // CC: sprite 1 over sprite 0's place ORs its colour (2 | 4 = 6) and does not collide
        Poke(0x7600 + 4 + 1, 0);
        for (int r = 0; r < 16; r++) Poke(0x7400 + 16 + r, 0x40 | 4);
        reg(16, 6); v.WritePalette(0x07, 0); v.WritePalette(0, 0);
        v.ReadStatus(0);
        for (int line = 0; line < 30; line++) v.StartLine(line, line * 228L);
        v.EndFrame();
        Check(v.Frame[20 * v.FrameWidth + 1] == 0xFF0000FFu, $"V9938 sprite mode 2: CC ORs the colours ({v.Frame[20 * v.FrameWidth + 1]:X8})");
    }

    static void Tape()
    {
        // a .cas with a binary file: header block (ten D0h, name), data block (start, end, run, the bytes)
        byte[] mark = [0x1F, 0xA6, 0xDE, 0xBA, 0xCC, 0x13, 0x7D, 0x74];
        var cas = new List<byte>(mark);
        for (int i = 0; i < 10; i++) cas.Add(0xD0);
        cas.AddRange("TEST  "u8.ToArray());
        cas.AddRange(mark);
        // a program at C000h that writes 42h to C100h and loops
        byte[] code = [0x3E, 0x42, 0x32, 0x00, 0xC1, 0x18, 0xFE];
        cas.AddRange([0x00, 0xC0, (byte)(code.Length - 1), 0xC0, 0x00, 0xC0]);
        cas.AddRange(code);
        Check(MsxCassette.IsCas(cas.ToArray()), "Tape: a .cas starts with the header mark");
        var m = new Msx(MsxModel.Msx1, MsxRegion.Europe, false) { SampleRate = 44100 };
        m.Load("test.cas", cas.ToArray());
        Frames(m, 120);
        Check(m.Peek(0xC100) == 0x42, $"Tape: a machine-code file on the tape loads and runs ({m.Peek(0xC100):X2})");
    }
}
