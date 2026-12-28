using NesCore;
using NesCore.Mappers;

/// <summary>
/// "mappertest": builds fake cartridges (every 8KB PRG bank / 1KB CHR bank carries its own index in its first two bytes),
/// writes mapper registers as documented on the NESdev wiki and asserts which PRG/CHR banks show up in each window and
/// which mirroring is selected. Expected values are hand-computed from the register descriptions, not from the code.
/// </summary>
static class MapperTest
{
    static int _fail, _pass;
    static string _case = "";

    sealed class Rig
    {
        public readonly Nes N = new();
        public readonly Cartridge C;
        public Mapper M => C.Mapper;

        public Rig(int mapper, int prg8, int chr1, int sub = 0, MirrorMode mir = MirrorMode.Vertical, bool chrRam = false, bool battery = false, int byte10 = 0)
        {
            var d = new byte[16 + prg8 * 0x2000 + (chrRam ? 0 : chr1 * 0x400)];
            d[0] = (byte)'N'; d[1] = (byte)'E'; d[2] = (byte)'S'; d[3] = 0x1A;
            d[4] = (byte)(prg8 / 2);
            d[5] = (byte)(chrRam ? 0 : chr1 / 8);
            d[6] = (byte)(((mapper & 0xF) << 4) | (mir == MirrorMode.FourScreen ? 8 : mir == MirrorMode.Vertical ? 1 : 0) | (battery ? 2 : 0));
            d[7] = (byte)((mapper & 0xF0) | 0x08);
            d[8] = (byte)((sub << 4) | (mapper >> 8));
            d[10] = (byte)byte10;
            for (int i = 0; i < prg8; i++) { d[16 + i * 0x2000] = (byte)i; d[16 + i * 0x2000 + 1] = (byte)(i >> 8); }
            if (!chrRam)
                for (int i = 0; i < chr1; i++) { int o = 16 + prg8 * 0x2000 + i * 0x400; d[o] = (byte)i; d[o + 1] = (byte)(i >> 8); }
            C = Cartridge.FromBytes(N, d);
            if (chrRam) MarkChr(C.Chr.Length / 0x400);
        }

        public void MarkChr(int n) { for (int i = 0; i < n; i++) { C.Chr[i * 0x400] = (byte)i; C.Chr[i * 0x400 + 1] = (byte)(i >> 8); } }

        public void W(int addr, int v) => M.CpuWrite((ushort)addr, (byte)v);
        public int PrgAt(int slot) => M.CpuRead((ushort)(0x8000 + slot * 0x2000)) | (M.CpuRead((ushort)(0x8001 + slot * 0x2000)) << 8);
        public int ChrAt(int slot) => M.PpuPeek((ushort)(slot * 0x400)) | (M.PpuPeek((ushort)(slot * 0x400 + 1)) << 8);

        /// <summary>Expect the 8KB banks in the four PRG windows ($8000, $A000, $C000, $E000); -1 = don't care.</summary>
        public void Prg(string what, params int[] e)
        {
            for (int i = 0; i < 4; i++) if (e[i] >= 0) Eq($"{what} PRG slot {i}", PrgAt(i), e[i]);
        }
        /// <summary>Expect the 1KB banks in the eight CHR windows; -1 = don't care.</summary>
        public void Chr(string what, params int[] e)
        {
            for (int i = 0; i < 8; i++) if (e[i] >= 0) Eq($"{what} CHR slot {i}", ChrAt(i), e[i]);
        }
        public void Mir(string what, MirrorMode e) => Eq($"{what} mirroring", M.Mirroring, e);
    }

    static void Eq<T>(string what, T got, T exp)
    {
        if (EqualityComparer<T>.Default.Equals(got, exp)) { _pass++; return; }
        _fail++;
        Console.WriteLine($"FAIL  [{_case}] {what}: expected {exp}, got {got}");
    }

    static void Case(string name, int mapper, int prg8, int chr1, Action<Rig> body, int sub = 0, MirrorMode mir = MirrorMode.Vertical, bool chrRam = false,
        bool battery = false, int byte10 = 0)
    {
        _case = name;
        int failBefore = _fail;
        try { body(new Rig(mapper, prg8, chr1, sub, mir, chrRam, battery, byte10)); }
        catch (Exception e) { _fail++; Console.WriteLine($"FAIL  [{name}] exception {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); }
        if (_fail == failBefore) Console.WriteLine($"ok    {name}");
    }

    const MirrorMode V = MirrorMode.Vertical, H = MirrorMode.Horizontal, A = MirrorMode.SingleScreenA, B = MirrorMode.SingleScreenB, F = MirrorMode.FourScreen;

    public static int Run()
    {
        Mmc3Family();
        Namco108Family();
        Taito();
        DiscreteBoards();
        Multicarts();
        Misc();
        BandaiEeprom();
        NewBoards();
        KaraokeAndQta();
        Smoke();
        Console.WriteLine($"\nmappertest: {_pass} checks passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }

    // MMC3 register helper: select + data
    static void M3(Rig r, int sel, int v) { r.W(0x8000, sel); r.W(0x8001, v); }

    static void Mmc3Family()
    {
        Case("4 MMC3 power-on + PRG/CHR modes", 4, 32, 256, r =>
        {
            r.Prg("reset", 0, 1, 30, 31);
            r.Chr("reset", 0, 1, 2, 3, 4, 5, 6, 7);
            M3(r, 0, 0x0A); M3(r, 1, 0x14); M3(r, 2, 0x20); M3(r, 3, 0x21); M3(r, 4, 0x22); M3(r, 5, 0x23); M3(r, 6, 3); M3(r, 7, 4);
            r.Prg("normal", 3, 4, 30, 31);
            r.Chr("normal", 10, 11, 20, 21, 0x20, 0x21, 0x22, 0x23);
            r.W(0x8000, 0xC6);   // PRG swap + CHR invert
            r.Prg("swapped", 30, 4, 3, 31);
            r.Chr("inverted", 0x20, 0x21, 0x22, 0x23, 10, 11, 20, 21);
            r.W(0xA000, 1); r.Mir("A000=1", H);
            r.W(0xA000, 0); r.Mir("A000=0", V);
        });
        Case("4 four-screen header ignores $A000", 4, 32, 256, r => { r.W(0xA000, 1); r.Mir("4scr", F); }, mir: F);
        Case("206 four-screen header", 206, 16, 64, r => { r.W(0x8000, 6); r.W(0x8001, 3); r.Mir("4scr", F); r.Prg("206", 3, -1, 14, 15); }, mir: F);
        Case("189 PRG32 via $4120", 189, 64, 256, r =>
        {
            r.W(0x4120, 0x32);                 // (v | v>>4) = 0x32|0x03 -> low nibble 3
            r.Prg("189", 12, 13, 14, 15);
            M3(r, 6, 9);                       // MMC3 PRG regs are ignored
            r.Prg("189 after R6", 12, 13, 14, 15);
            M3(r, 0, 0x0A); r.Chr("189", 10, 11, -1, -1, -1, -1, -1, -1);
        });
        Case("250 address-encoded MMC3", 250, 32, 256, r =>
        {
            r.W(0x8006, 0); r.W(0x8400 | 5, 0);     // select R6 (data = A7-A0 = 6), write data (A10 = odd, data = 5)
            r.W(0x8007, 0); r.W(0x8400 | 6, 0);     // R7 = 6
            r.Prg("250", 5, 6, 30, 31);
            r.W(0xA001, 0); r.Mir("250 mirror", H);   // $A000 with data 1 (A10 = 0 -> even register)
        });
        Case("191 CHR-RAM for bank bit 7", 191, 32, 256, r =>
        {
            M3(r, 2, 0x81); M3(r, 3, 5);
            r.M.ChrWrite(0x1000, 0x5A); r.M.ChrWrite(0x1400, 0x11);
            Eq("191 ram", r.M.PpuPeek(0x1000), (byte)0x5A);
            Eq("191 rom slot", r.ChrAt(5), 5);
            M3(r, 3, 0x80);
            Eq("191 ram bank0 vs 1", r.M.PpuPeek(0x1400), (byte)0x00);
        });
        Case("192 CHR-RAM for banks 8-11", 192, 32, 256, r =>
        {
            M3(r, 2, 8); M3(r, 3, 0x20);
            r.M.ChrWrite(0x1000, 0x5A);
            Eq("192 ram", r.M.PpuPeek(0x1000), (byte)0x5A);
            Eq("192 rom", r.ChrAt(5), 0x20);
            M3(r, 3, 9);
            Eq("192 ram bank 9 distinct", r.M.PpuPeek(0x1400), (byte)0);
            M3(r, 3, 12);
            Eq("192 bank 12 is ROM", r.ChrAt(5), 12);
        });
        Case("194 CHR-RAM for banks 0-1", 194, 32, 256, r =>
        {
            M3(r, 2, 0); M3(r, 3, 1); M3(r, 4, 2);
            r.M.ChrWrite(0x1000, 0x77); r.M.ChrWrite(0x1400, 0x78);
            Eq("194 ram0", r.M.PpuPeek(0x1000), (byte)0x77);
            Eq("194 ram1", r.M.PpuPeek(0x1400), (byte)0x78);
            Eq("194 rom", r.ChrAt(6), 2);
        });
        Case("205 MMC3 multicart blocks", 205, 64, 512, r =>
        {
            M3(r, 6, 3); M3(r, 7, 4); M3(r, 0, 0x0A); M3(r, 2, 0xFF);
            r.Prg("block0", 3, 4, 30, 31);
            r.W(0x6000, 1);
            r.Prg("block1", 19, 20, 30, 31);
            r.Chr("block1", 0x8A, 0x8B, -1, -1, -1, -1, -1, -1);
            r.W(0x6000, 2);
            r.Chr("block2", 0x10A, 0x10B, -1, -1, 0xFF & 0x7F | 0x100, -1, -1, -1);
            r.W(0x6000, 3);
            r.Prg("block3", 51, 52, 62, 63);
            r.Chr("block3", 0x18A, 0x18B, -1, -1, 0x1FF, -1, -1, -1);
        });
    }

    static void Namco108Family()
    {
        void Common(Rig r)
        {
            M3(r, 0, 0x0A); M3(r, 1, 0x14); M3(r, 2, 0x15); M3(r, 3, 0x16); M3(r, 4, 0x17); M3(r, 5, 0x18); M3(r, 6, 3); M3(r, 7, 4);
        }
        Case("206 DxROM", 206, 16, 128, r => { Common(r); r.Prg("206", 3, 4, 14, 15); r.Chr("206", 10, 11, 20, 21, 0x15, 0x16, 0x17, 0x18); r.Mir("206", V); });
        Case("88 Namco 3433", 88, 16, 128, r => { Common(r); r.Prg("88", 3, 4, 14, 15); r.Chr("88", 10, 11, 20, 21, 0x55, 0x56, 0x57, 0x58); r.Mir("88", V); });
        Case("154 Namco 3453", 154, 16, 128, r =>
        {
            r.Mir("154 initial", A);
            r.W(0x8000, 0x40); r.W(0x8001, 0x40); r.Mir("154 bit6", B);
            Common(r); r.Chr("154", 10, 11, 20, 21, 0x55, 0x56, 0x57, 0x58);
            r.W(0x8000, 0x00); r.Mir("154 bit6 clear", A);
        });
        Case("76 Namco 3446", 76, 16, 128, r =>
        {
            M3(r, 2, 3); M3(r, 3, 4); M3(r, 4, 5); M3(r, 5, 6); M3(r, 6, 3); M3(r, 7, 4);
            r.Chr("76", 6, 7, 8, 9, 10, 11, 12, 13);
            r.Prg("76", 3, 4, 14, 15);
        });
        Case("95 Namco 3425", 95, 16, 128, r =>
        {
            M3(r, 0, 0x2A); M3(r, 1, 0x14); M3(r, 2, 0x35);
            r.Chr("95", 10, 11, 20, 21, 0x15, -1, -1, -1);
            r.M.PpuWrite(0x2000, 1); r.M.PpuWrite(0x2800, 2);
            Eq("95 NT1 same page as NT0", r.M.PpuPeek(0x2400), (byte)1);
            Eq("95 NT3 same page as NT2", r.M.PpuPeek(0x2C00), (byte)2);
            r.M.PpuWrite(0x2C00, 3);
            Eq("95 NT2", r.M.PpuPeek(0x2800), (byte)3);
            Eq("95 NT0 untouched", r.M.PpuPeek(0x2000), (byte)1);
        });
    }

    static void Taito()
    {
        Case("33 TC0190", 33, 32, 256, r =>
        {
            r.W(0x8000, 0x45); r.W(0x8001, 6); r.W(0x8002, 0x0A); r.W(0x8003, 0x0B);
            r.W(0xA000, 0x30); r.W(0xA001, 0x31); r.W(0xA002, 0x32); r.W(0xA003, 0x33);
            r.Prg("33", 5, 6, 30, 31);
            r.Chr("33", 20, 21, 22, 23, 0x30, 0x31, 0x32, 0x33);
            r.Mir("33 bit 6", H);
            r.W(0x8000, 0x05); r.Mir("33 bit 6 clear", V);
        });
        Case("48 TC0690", 48, 32, 256, r =>
        {
            r.W(0x8000, 0x45); r.W(0x8001, 6); r.W(0x8002, 0x0A); r.W(0x8003, 0x0B);
            r.W(0xA000, 0x30); r.W(0xA001, 0x31); r.W(0xA002, 0x32); r.W(0xA003, 0x33);
            r.Prg("48", 5, 6, 30, 31);
            r.Chr("48", 20, 21, 22, 23, 0x30, 0x31, 0x32, 0x33);
            r.Mir("48 $8000 bit 6 ignored", V);
            r.W(0xE000, 0x40); r.Mir("48 $E000", H);
            r.W(0xE000, 0x00); r.Mir("48 $E000 clear", V);
        });
        Case("64 RAMBO-1 banking", 64, 32, 256, r =>
        {
            M3(r, 0, 0x10); M3(r, 1, 0x20); M3(r, 2, 0x30); M3(r, 3, 0x31); M3(r, 4, 0x32); M3(r, 5, 0x33); M3(r, 6, 5); M3(r, 7, 6); M3(r, 0xF, 7);
            r.Prg("64", 5, 6, 7, 31);
            r.Chr("64", 16, 17, 32, 33, 48, 49, 50, 51);
            M3(r, 0x46, 5); r.Prg("64 swap", 7, 5, 6, 31);
            M3(r, 0x28, 0x41); M3(r, 0x29, 0x43);
            r.Chr("64 K", 16, 0x41, 32, 0x43, 48, 49, 50, 51);
            M3(r, 0xA9, 0x43);
            r.Chr("64 K+inv", 48, 49, 50, 51, 16, 0x41, 32, 0x43);
            r.W(0xA000, 1); r.Mir("64 mirror", H);
        });
        Case("64 RAMBO-1 cycle IRQ", 64, 32, 256, r =>
        {
            r.W(0xC000, 3); r.W(0xC001, 1); r.W(0xE001, 0);
            for (int i = 0; i < 20; i++) r.M.CpuCycle();
            Eq("64 irq not yet (counter hits 0 on cycle 20, /IRQ follows one cycle later)", r.M.Irq, false);
            r.M.CpuCycle();
            Eq("64 irq after 21 cycles", r.M.Irq, true);
            r.W(0xE000, 0);
            Eq("64 irq acked", r.M.Irq, false);
        });
        Case("80 X1-005", 80, 32, 256, r =>
        {
            r.W(0x7EF0, 0x0B); r.W(0x7EF1, 0x14); r.W(0x7EF2, 0x30); r.W(0x7EF3, 0x31); r.W(0x7EF4, 0x32); r.W(0x7EF5, 0x33);
            r.W(0x7EFA, 5); r.W(0x7EFC, 6); r.W(0x7EFE, 7);
            r.Prg("80", 5, 6, 7, 31);
            r.Chr("80", 10, 11, 20, 21, 0x30, 0x31, 0x32, 0x33);
            r.W(0x7EF6, 0); r.Mir("80 7EF6=0", H);
            r.W(0x7EF7, 1); r.Mir("80 7EF7=1", V);
            r.W(0x7F05, 0x5A);
            Eq("80 ram disabled", r.M.CpuRead(0x7F05), -1);
            r.W(0x7EF8, 0xA3); r.W(0x7F05, 0x5A);
            Eq("80 ram", r.M.CpuRead(0x7F05), 0x5A);
            Eq("80 ram mirror", r.M.CpuRead(0x7F85), 0x5A);
        });
        Case("207 X1-005 + NT select", 207, 32, 256, r =>
        {
            r.W(0x7EF0, 0x8A); r.W(0x7EF1, 0x14); r.W(0x7EF2, 0x30);
            r.Chr("207", 10, 11, 20, 21, 0x30, -1, -1, -1);
            r.M.PpuWrite(0x2000, 1); r.M.PpuWrite(0x2800, 2);
            Eq("207 NT1", r.M.PpuPeek(0x2400), (byte)1);
            Eq("207 NT3", r.M.PpuPeek(0x2C00), (byte)2);
            Eq("207 NT2 differs from NT0", r.M.PpuPeek(0x2800), (byte)2);
        });
        Case("82 X1-017", 82, 32, 256, r =>
        {
            r.W(0x7EF0, 0x0A); r.W(0x7EF1, 0x14); r.W(0x7EF2, 0x30); r.W(0x7EF3, 0x31); r.W(0x7EF4, 0x32); r.W(0x7EF5, 0x33);
            r.W(0x7EFA, 0x14); r.W(0x7EFB, 0x18); r.W(0x7EFC, 0x1C);
            r.Prg("82", 5, 6, 7, 31);
            r.Chr("82", 10, 11, 20, 21, 0x30, 0x31, 0x32, 0x33);
            r.W(0x7EF6, 0); r.Mir("82 7EF6=0", H);
            r.W(0x7EF6, 3); r.Mir("82 7EF6=3", V);
            r.Chr("82 inverted", 0x30, 0x31, 0x32, 0x33, 10, 11, 20, 21);
            r.W(0x6000, 0x77); Eq("82 ram locked", r.M.CpuRead(0x6000), -1);
            r.W(0x7EF7, 0xCA); r.W(0x6000, 0x77); Eq("82 ram unlocked", r.M.CpuRead(0x6000), 0x77);
        });
        Case("210 Namco 340", 210, 64, 256, r =>
        {
            for (int i = 0; i < 8; i++) r.W(0x8000 + i * 0x800, 0x10 + i);
            r.W(0xE000, 0x45); r.W(0xE800, 0x86); r.W(0xF000, 0x07);
            r.Chr("210", 16, 17, 18, 19, 20, 21, 22, 23);
            r.Prg("210", 5, 6, 7, 63);
            r.Mir("210 340 mode 1", V);
            r.W(0xE000, 0xC5); r.Mir("340 mode 3", H);
            r.W(0xE000, 0x85); r.Mir("340 mode 2", B);
            r.W(0xE000, 0x05); r.Mir("340 mode 0", A);
        }, sub: 2);
        Case("210 Namco 175 keeps header mirroring", 210, 64, 256, r =>
        {
            r.W(0xE000, 0x45); r.Mir("175", H);
            r.Prg("175", 5, -1, -1, 63);
        }, sub: 1, mir: H);
    }

    static void DiscreteBoards()
    {
        Case("70", 70, 64, 256, r => { r.W(0x8000, 0x35); r.Prg("70", 6, 7, 62, 63); r.Chr("70", 40, 41, 42, 43, 44, 45, 46, 47); });
        Case("72 edge-triggered latch", 72, 64, 256, r =>
        {
            r.W(0x8000, 0x83); r.Prg("72", 6, 7, 62, 63);
            r.W(0x8000, 0x00); r.W(0x8000, 0x45); r.Chr("72 chr", 40, 41, 42, 43, 44, 45, 46, 47);
            r.W(0x8000, 0x00); r.W(0x8000, 0x87); r.Prg("72 prg 7", 14, 15, 62, 63);
            r.W(0x8000, 0x89); r.Prg("72 no new edge", 14, 15, 62, 63);
            r.W(0x8000, 0x00); r.W(0x8000, 0x89); r.Prg("72 edge", 18, 19, 62, 63);
        });
        Case("92 edge-triggered latch", 92, 64, 256, r =>
        {
            r.Prg("92 reset", 0, 1, 0, 1);
            r.W(0x8000, 0x83); r.Prg("92", 0, 1, 6, 7);
            r.W(0x8000, 0x00); r.W(0x8000, 0x45); r.Chr("92 chr", 40, 41, 42, 43, 44, 45, 46, 47);
        });
        Case("78 submapper 3 (Holy Diver)", 78, 64, 256, r =>
        {
            r.W(0x8000, 0xA9); r.Prg("78", 2, 3, 62, 63); r.Chr("78", 80, 81, 82, 83, 84, 85, 86, 87); r.Mir("78 M=1", V);
            r.W(0x8000, 0xA1); r.Mir("78 M=0", H);
        }, sub: 3);
        Case("78 submapper 1 (Cosmo Carrier)", 78, 64, 256, r =>
        {
            r.W(0x8000, 0x08); r.Mir("78s1 M=1", B);
            r.W(0x8000, 0x00); r.Mir("78s1 M=0", A);
        }, sub: 1);
        Case("86", 86, 16, 256, r =>
        {
            r.W(0x6000, 0x75); r.Prg("86", 12, 13, 14, 15); r.Chr("86", 40, 41, 42, 43, 44, 45, 46, 47);
        });
        Case("89", 89, 64, 256, r =>
        {
            r.W(0x8000, 0x95); r.Prg("89", 2, 3, 62, 63); r.Chr("89", 104, 105, 106, 107, 108, 109, 110, 111); r.Mir("89 M=0", A);
            r.W(0x8000, 0x9D); r.Mir("89 M=1", B);
        });
        Case("93", 93, 64, 256, r => { r.W(0x8000, 0x30); r.Prg("93", 6, 7, 62, 63); });
        Case("94", 94, 64, 256, r => { r.W(0x8000, 0x0C); r.Prg("94", 6, 7, 62, 63); });
        Case("97", 97, 64, 256, r =>
        {
            r.W(0x8000, 0xC5); r.Prg("97", 62, 63, 10, 11); r.Mir("97 3", B);
            r.W(0x8000, 0x45); r.Mir("97 1", H);
            r.W(0x8000, 0x85); r.Mir("97 2", V);
            r.W(0x8000, 0x05); r.Mir("97 0", A);
        });
        Case("152", 152, 64, 256, r =>
        {
            r.W(0x8000, 0xA5); r.Prg("152", 4, 5, 62, 63); r.Chr("152", 40, 41, 42, 43, 44, 45, 46, 47); r.Mir("152 M=1", B);
            r.W(0x8000, 0x25); r.Mir("152 M=0", A);
        });
        Case("185 submapper 4", 185, 4, 8, r =>
        {
            r.W(0x8000, 0x00); Eq("185 enabled (v&3==0)", r.M.PpuPeek(0), (byte)0);
            r.W(0x8000, 0x01); Eq("185 disabled", r.M.PpuPeek(0), (byte)0xFF);
        }, sub: 4);
        Case("185 default pattern", 185, 4, 8, r =>
        {
            Eq("185 initial", r.M.PpuPeek(0), (byte)0);
            r.W(0x8000, 0x13); Eq("185 $13 disables", r.M.PpuPeek(0), (byte)0xFF);
            r.W(0x8000, 0x21); Eq("185 $21 enables", r.M.PpuPeek(0), (byte)0);
            r.W(0x8000, 0x00); Eq("185 $00 disables", r.M.PpuPeek(0), (byte)0xFF);
        });
    }

    static void Multicarts()
    {
        Case("15", 15, 256, 8, r =>
        {
            r.W(0x8000, 0x05); r.Prg("15 m0", 10, 11, 12, 13); r.Mir("15 m0", V);
            r.W(0x8001, 0x03); r.Prg("15 m1", 6, 7, 14, 15);
            r.W(0x8002, 0x85); r.Prg("15 m2", 11, 11, 11, 11);
            r.W(0x8003, 0x44); r.Prg("15 m3", 8, 9, 8, 9); r.Mir("15 m3", H);
            r.W(0x8000, 0x82); r.Prg("15 m0 swap", 5, 4, 7, 6);
        }, chrRam: true);
        Case("41 Caltron", 41, 256, 1024, r =>
        {
            r.W(0x6035, 0); r.Prg("41", 20, 21, 22, 23); r.Chr("41 outer", 64, 65, 66, 67, 68, 69, 70, 71); r.Mir("41", H);
            r.W(0x8000, 0x02); r.Chr("41 inner", 80, 81, 82, 83, 84, 85, 86, 87);
            r.W(0x6001, 0); r.W(0x8000, 0x03); r.Chr("41 inner ignored (keeps old low bits)", 16, 17, 18, 19, 20, 21, 22, 23);
        });
        Case("46", 46, 256, 1024, r =>
        {
            r.W(0x6000, 0x23); r.W(0x8000, 0x51);
            r.Prg("46", 28, 29, 30, 31); r.Chr("46", 168, 169, 170, 171, 172, 173, 174, 175);
        });
        Case("58", 58, 256, 1024, r =>
        {
            r.W(0x80EB, 0); r.Prg("58 16K", 6, 7, 6, 7); r.Chr("58", 40, 41, 42, 43, 44, 45, 46, 47); r.Mir("58 H", H);
            r.W(0x8015, 0); r.Prg("58 32K", 8, 9, 10, 11); r.Chr("58", 16, 17, 18, 19, 20, 21, 22, 23); r.Mir("58 V", V);
        });
        Case("213 (= 58)", 213, 256, 1024, r => { r.W(0x80EB, 0); r.Prg("213", 6, 7, 6, 7); r.Mir("213", H); });
        Case("61", 61, 256, 8, r =>
        {
            r.W(0x80B7, 0); r.Prg("61 16K", 30, 31, 30, 31); r.Mir("61 H", H);
            r.W(0x8005, 0); r.Prg("61 32K", 20, 21, 22, 23); r.Mir("61 V", V);
        }, chrRam: true);
        Case("200", 200, 256, 1024, r =>
        {
            r.W(0x800D, 0); r.Prg("200", 10, 11, 10, 11); r.Chr("200", 40, 41, 42, 43, 44, 45, 46, 47); r.Mir("200", H);
        });
        Case("201", 201, 256, 1024, r =>
        {
            r.W(0x8023, 0); r.Prg("201", 140, 141, 142, 143); r.Chr("201", 280, 281, 282, 283, 284, 285, 286, 287);
        });
        Case("202", 202, 256, 1024, r =>
        {
            r.W(0x800B, 0); r.Prg("202 32K", 8, 9, 10, 11); r.Chr("202", 40, 41, 42, 43, 44, 45, 46, 47); r.Mir("202 H", H);
            r.W(0x8006, 0); r.Prg("202 16K", 6, 7, 6, 7); r.Chr("202", 24, 25, 26, 27, 28, 29, 30, 31); r.Mir("202 V", V);
        });
        Case("203", 203, 256, 1024, r =>
        {
            r.W(0x8000, 0x1E); r.Prg("203", 14, 15, 14, 15); r.Chr("203", 16, 17, 18, 19, 20, 21, 22, 23);
        });
        Case("204", 204, 256, 1024, r =>
        {
            r.W(0x8015, 0); r.Prg("204 a", 10, 11, 10, 11); r.Chr("204 a", 40, 41, 42, 43, 44, 45, 46, 47); r.Mir("204 H", H);
            r.W(0x8007, 0); r.Prg("204 b", 12, 13, 14, 15); r.Chr("204 b", 48, 49, 50, 51, 52, 53, 54, 55); r.Mir("204 V", V);
        });
        Case("212", 212, 256, 1024, r =>
        {
            r.W(0xC00C, 0); r.Prg("212 32K", 8, 9, 10, 11); r.Chr("212", 32, 33, 34, 35, 36, 37, 38, 39); r.Mir("212 H", H);
            r.W(0x8003, 0); r.Prg("212 16K", 6, 7, 6, 7); r.Chr("212", 24, 25, 26, 27, 28, 29, 30, 31); r.Mir("212 V", V);
        });
        Case("225", 225, 256, 1024, r =>
        {
            r.W(0xF14A, 0); r.Prg("225 16K", 138, 139, 138, 139); r.Chr("225", 592, 593, 594, 595, 596, 597, 598, 599); r.Mir("225 H", H);
            r.W(0x8183, 0); r.Prg("225 32K", 12, 13, 14, 15); r.Chr("225", 24, 25, 26, 27, 28, 29, 30, 31); r.Mir("225 V", V);
            r.W(0x5801, 0x3C); Eq("225 ram", r.M.CpuRead(0x5801), 0x0C);
        });
        Case("226", 226, 256, 8, r =>
        {
            r.W(0x8000, 0xA3); r.W(0x8001, 0x01);
            r.Prg("226 16K", 198, 199, 198, 199); r.Mir("226 H", H);
            r.W(0x8000, 0x05); r.W(0x8001, 0x00); r.Prg("226 32K", 8, 9, 10, 11);
            r.W(0x8000, 0x45); r.Mir("226 V", V);
        }, chrRam: true);
        Case("227", 227, 256, 8, r =>
        {
            r.W(0x80AF, 0); r.Prg("227 U1S1", 20, 21, 22, 23); r.Mir("227 H", H);
            r.W(0x80AC, 0); r.Prg("227 U1S0", 22, 23, 22, 23); r.Mir("227 V", V);
            r.W(0x802D, 0); r.Prg("227 U0S1L0", 20, 21, 16, 17);
            r.W(0x822C, 0); r.Prg("227 U0S0L1", 22, 23, 30, 31);
        }, chrRam: true);
        Case("228 Action 52", 228, 256, 1024, r =>
        {
            r.W(0xA9E5, 3); r.Prg("228 chip1 16K", 78, 79, 78, 79); r.Chr("228", 184, 185, 186, 187, 188, 189, 190, 191); r.Mir("228 H", H);
            r.W(0x9880, 0); r.Prg("228 chip3->rom2 32K", 132, 133, 134, 135); r.Mir("228 V", V);
        });
        Case("229", 229, 256, 1024, r =>
        {
            r.W(0x8025, 0); r.Prg("229 16K", 10, 11, 10, 11); r.Chr("229", 296, 297, 298, 299, 300, 301, 302, 303); r.Mir("229 H", H);
            r.W(0x8001, 0); r.Prg("229 32K bank 0", 0, 1, 2, 3); r.Chr("229", 8, 9, 10, 11, 12, 13, 14, 15); r.Mir("229 V", V);
        });
        Case("230 (Contra mode, then reset to 22-in-1)", 230, 256, 8, r =>
        {
            r.W(0x8000, 0x05); r.Prg("230 contra", 10, 11, 14, 15); r.Mir("230 contra", V);
            r.M.Reset(false);
            r.W(0x8000, 0x03); r.Prg("230 22in1 32K", 20, 21, 22, 23); r.Mir("230 H", H);
            r.W(0x8000, 0x63); r.Prg("230 22in1 16K", 22, 23, 22, 23); r.Mir("230 V", V);
        }, chrRam: true);
        Case("231", 231, 256, 8, r =>
        {
            r.W(0x80AA, 0); r.Prg("231", 20, 21, 22, 23); r.Mir("231 H", H);
        }, chrRam: true);
        Case("233 (reset-toggled outer bank)", 233, 256, 8, r =>
        {
            r.W(0x8000, 0x65); r.Prg("233 16K", 10, 11, 10, 11); r.Mir("233 V", V);
            r.M.Reset(false);
            r.W(0x8000, 0x65); r.Prg("233 16K outer", 74, 75, 74, 75);
            r.W(0x8000, 0x85); r.Prg("233 32K outer", 72, 73, 74, 75);
        }, chrRam: true);
        Case("235", 235, 256, 8, r =>
        {
            r.W(0xB815, 0); r.Prg("235 16K", 86, 87, 86, 87); r.Mir("235 H", H);
            r.W(0x8015, 0); r.Prg("235 32K", 84, 85, 86, 87); r.Mir("235 V", V);
            r.W(0x8415, 0); r.Mir("235 one-screen", A);
        }, chrRam: true);
        Case("242", 242, 256, 8, r =>
        {
            r.W(0x802A, 0); r.Prg("242", 20, 21, 22, 23); r.Mir("242 H", H);
        }, chrRam: true);
    }

    static void NewBoards()
    {
        Case("13 CPROM", 13, 4, 8, r =>
        {
            r.Prg("13", 0, 1, 2, 3);
            r.C.Prg[0x10] = 0xFF; // a bus-conflict-free write location
            r.W(0x8010, 2);
            r.Chr("13 bank 2", 0, 1, 2, 3, 8, 9, 10, 11);
            r.W(0x8000, 3);       // ROM byte there is 0 -> AND = 0
            r.Chr("13 bus conflict", 0, 1, 2, 3, 0, 1, 2, 3);
        }, chrRam: true);
        Case("47 MMC3 outer block via $6000", 47, 32, 256, r =>
        {
            M3(r, 6, 3); M3(r, 7, 4); M3(r, 0, 0x0A);
            r.Prg("47 block0", 3, 4, 14, 15);
            r.Chr("47 block0", 10, 11, -1, -1, -1, -1, -1, -1);
            r.W(0x6000, 1);
            r.Prg("47 block1", 19, 20, 30, 31);
            r.Chr("47 block1", 138, 139, -1, -1, -1, -1, -1, -1);
            r.W(0x6000, 0);
            r.Prg("47 block0 again", 3, 4, 14, 15);
        });
        Case("37 MMC3 outer register (SMB + Tetris + NWC)", 37, 32, 256, r =>
        {
            M3(r, 6, 3); M3(r, 7, 4); M3(r, 0, 0x0A);
            r.Prg("37 outer 0", 3, 4, 6, 7);
            r.Chr("37 outer 0", 10, 11, -1, -1, -1, -1, -1, -1);
            r.W(0x6000, 3);
            r.Prg("37 outer 3", 11, 12, 14, 15);
            r.W(0x6000, 4);
            r.Prg("37 outer 4", 19, 20, 30, 31);
            r.Chr("37 outer 4", 138, 139, -1, -1, -1, -1, -1, -1);
            r.W(0x6000, 7);
            r.Prg("37 outer 7", 27, 28, 30, 31);
            r.Chr("37 outer 7", 138, 139, -1, -1, -1, -1, -1, -1);
            r.W(0xA001, 0x40); // WRAM write-protected: the outer register ignores writes
            r.W(0x6000, 0);
            r.Prg("37 protected", 27, 28, 30, 31);
            r.W(0xA001, 0x80);
            r.W(0x6000, 1);
            r.Prg("37 outer 1", 3, 4, 6, 7);
            r.W(0x6000, 7);
            r.M.Reset(false); // the CIC reset line clears the register: back to the menu block
            r.Prg("37 after reset", 3, 4, 6, 7);
        });
        Case("105 NES-EVENT lock, 32K mode, MMC1 chip 2, timer", 105, 32, 0, r =>
        {
            void Mmc1(int addr, int v) { for (int i = 0; i < 5; i++) { r.N.CycleCount += 4; r.W(addr, (v >> i) & 1); } }
            r.Prg("105 power-on", 0, 1, 2, 3);
            r.N.CycleCount += 4; r.W(0x8000, 0x80);
            Mmc1(0xA000, 0x02);          // I=0, 32K bank 1 -- but still locked (I never went 0 -> 1 after init)
            r.Prg("105 locked", 0, 1, 2, 3);
            Mmc1(0xA000, 0x12);          // I=1 -> unlock, reset timer
            r.Prg("105 unlocked 32K bank 1", 4, 5, 6, 7);
            Mmc1(0xA000, 0x06);          // 32K bank 3 (bits 1-2), I=0 runs the timer
            r.Prg("105 32K bank 3", 12, 13, 14, 15);
            Mmc1(0xA000, 0x08);          // O=1: MMC1 over the second 128K
            Mmc1(0x8000, 0x0C);          // PRG mode 3: switchable $8000, fixed last
            Mmc1(0xE000, 0x02);
            r.Prg("105 chip 2 mode 3", 16 + 4, 16 + 5, 16 + 14, 16 + 15);
            Mmc1(0x8000, 0x08);          // PRG mode 2: first bank fixed at $8000
            r.Prg("105 chip 2 mode 2", 16, 17, 16 + 4, 16 + 5);
            Mmc1(0x8000, 0x00);          // mode 0/1: 32K
            Mmc1(0xE000, 0x02);
            r.Prg("105 chip 2 32K", 16 + 4, 16 + 5, 16 + 6, 16 + 7);
            Mmc1(0x8000, 0x0F);
            r.Mir("105 horizontal", H);
            // timer: dip 4 -> threshold $28000000; jump the counter just below it
            Mmc1(0xA000, 0x00);
            var m = (NesCore.Mappers.Mapper105)r.M;
            Eq("105 default dip", m.DipSwitches, 4);
            m.DipSwitches = 1;
            Eq("105 no irq yet", m.Irq, false);
            typeof(NesCore.Mappers.Mapper105).GetField("_counter", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(m, 0x22000000 - 3);
            for (int i = 0; i < 2; i++) m.CpuCycle();
            Eq("105 irq not before threshold", m.Irq, false);
            for (int i = 0; i < 3; i++) m.CpuCycle();
            Eq("105 irq at $22000000", m.Irq, true);
            Mmc1(0xA000, 0x10);          // I=1 acknowledges and resets
            Eq("105 irq acked", m.Irq, false);
        }, chrRam: true);
        Case("193 TC-112", 193, 16, 64, r =>
        {
            r.Prg("193 reset", 0, 13, 14, 15);
            r.W(0x6003, 5); r.Prg("193 prg", 5, 13, 14, 15);
            r.W(0x6000, 0x14); r.W(0x6001, 6); r.W(0x6002, 0x0A);
            r.Chr("193 chr", 20, 21, 22, 23, 6, 7, 10, 11);
            r.W(0x6004, 1); r.Mir("193 mirror", H);
        });
        Case("91 J.Y./Hummer", 91, 16, 256, r =>
        {
            r.W(0x6000, 3); r.W(0x6001, 0x10); r.W(0x6002, 1); r.W(0x6003, 0x20);
            r.Chr("91 chr", 6, 7, 32, 33, 2, 3, 64, 65);
            r.W(0x7000, 2); r.W(0x7001, 3);
            r.Prg("91 prg", 2, 3, 14, 15);
            r.W(0x7007, 0);
            for (int i = 0; i < 63; i++) { r.M.PpuAddressChanged(0x1000); r.M.PpuAddressChanged(0x0000); }
            Eq("91 irq before 64", r.M.Irq, false);
            r.M.PpuAddressChanged(0x1000);
            Eq("91 irq at 64", r.M.Irq, true);
            r.W(0x7006, 0);
            Eq("91 irq ack", r.M.Irq, false);
        });
        Case("18 Jaleco SS 88006", 18, 32, 256, r =>
        {
            r.W(0x8000, 5); r.W(0x8001, 0); r.W(0x8002, 0xA); r.W(0x8003, 1); r.W(0x9000, 3);
            r.Prg("18 prg", 5, 26, 3, 31);
            r.W(0xA000, 5); r.W(0xA001, 1); r.W(0xA002, 0xF); r.W(0xA003, 2); r.W(0xD002, 1); r.W(0xD003, 0xE);
            r.Chr("18 chr", 21, 47, -1, -1, -1, -1, -1, 225);
            r.W(0xF002, 2); r.Mir("18 mirror", A);
            r.W(0xE000, 3); r.W(0xF000, 0); r.W(0xF001, 9);   // reload 3, 4-bit counter, enabled
            r.M.CpuCycle(); r.M.CpuCycle();
            Eq("18 irq before", r.M.Irq, false);
            r.M.CpuCycle();
            Eq("18 irq at zero", r.M.Irq, true);
            r.W(0xF000, 0); Eq("18 irq ack", r.M.Irq, false);
        });
        Case("32 Irem G-101", 32, 32, 256, r =>
        {
            r.W(0x8000, 3); r.W(0xA000, 4); r.Prg("32 mode0", 3, 4, 30, 31);
            r.W(0x9000, 2); r.Prg("32 mode1", 30, 4, 3, 31);
            r.W(0xB003, 9); r.Chr("32 chr", -1, -1, -1, 9, -1, -1, -1, -1);
            r.W(0x9000, 1); r.Mir("32 H", H);
        });
        Case("67 Sunsoft-3", 67, 16, 256, r =>
        {
            r.W(0xF800, 3); r.Prg("67 prg", 6, 7, 14, 15);
            r.W(0x8800, 5); r.Chr("67 chr", 10, 11, -1, -1, -1, -1, -1, -1);
            r.W(0xE800, 1); r.Mir("67 H", H);
            r.W(0xC800, 0); r.W(0xC800, 2); r.W(0xD800, 0x10);
            r.M.CpuCycle(); r.M.CpuCycle();
            Eq("67 irq before", r.M.Irq, false);
            r.M.CpuCycle();
            Eq("67 irq on underflow", r.M.Irq, true);
            r.W(0xD800, 0); Eq("67 irq ack", r.M.Irq, false);
        });
        Case("45 MMC3 outer registers", 45, 64, 256, r =>
        {
            r.W(0x6000, 0); r.W(0x6000, 0x10); r.W(0x6000, 0); r.W(0x6000, 0x30);
            M3(r, 6, 0x25);
            r.Prg("45 prg", 21, -1, 30, 31);
        });
        Case("148 Sachen SA-008-A", 148, 8, 64, r =>
        {
            r.C.Prg[0x10] = 0xFF;
            r.W(0x8010, 0x0D);
            r.Prg("148 prg", 4, 5, 6, 7); r.Chr("148 chr", 40, 41, 42, 43, 44, 45, 46, 47);
        });
        Case("133 Sachen SA72008", 133, 8, 32, r =>
        {
            r.W(0x4100, 6);
            r.Prg("133 prg", 4, 5, 6, 7); r.Chr("133 chr", 16, 17, 18, 19, 20, 21, 22, 23);
        });
        Case("90 JY PRG modes", 90, 64, 256, r =>
        {
            for (int i = 0; i < 4; i++) r.W(0x8000 + i, 5 + i);
            r.W(0xD000, 0x06); r.Prg("90 8K, last=reg3", 5, 6, 7, 8);
            r.W(0xD000, 0x02); r.Prg("90 8K, fixed last", 5, 6, 7, 63);
            r.W(0xD000, 0x01); r.Prg("90 16K", 12, 13, 62, 63);
            r.W(0xD000, 0x05); r.Prg("90 16K last=reg3", 12, 13, 16, 17);
            r.W(0xD000, 0x04); r.Prg("90 32K last=reg3", 32, 33, 34, 35);
            r.W(0xD000, 0x00); r.Prg("90 32K fixed", 60, 61, 62, 63);
            r.W(0x8000, 3); r.W(0xD000, 0x03); r.Prg("90 8K reversed", 32, 48, 48, 63);   // rev7(3)=0x60 -> &0x3F=32, rev7(6)=0x30, rev7(7)=0x70 -> 0x30
        });
        Case("90 JY CHR modes", 90, 64, 256, r =>
        {
            r.W(0xD000, 0x18); for (int i = 0; i < 8; i++) r.W(0x9000 + i, 0x10 + i);
            r.Chr("90 1K", 16, 17, 18, 19, 20, 21, 22, 23);
            r.W(0xD000, 0x10); r.Chr("90 2K", 32, 33, 36, 37, 40, 41, 44, 45);
            r.W(0xD000, 0x08); r.Chr("90 4K", 64, 65, 66, 67, 80, 81, 82, 83);
            r.W(0xD000, 0x00); r.Chr("90 8K", 128, 129, 130, 131, 132, 133, 134, 135);
        });
        Case("90 JY 512KB CHR + mirroring + multiplier", 90, 64, 512, r =>
        {
            r.W(0xD000, 0x18); r.W(0xD003, 0x20);
            r.W(0x9001, 5); r.W(0xA001, 1); r.Chr("90 hi byte", -1, 261, -1, -1, -1, -1, -1, -1);
            r.W(0xD001, 0); r.Mir("jy V", V); r.W(0xD001, 1); r.Mir("jy H", H);
            r.W(0xD001, 2); r.Mir("jy A", A); r.W(0xD001, 3); r.Mir("jy B", B);
            r.W(0x5800, 13); r.W(0x5801, 20);
            Eq("mul lo", r.M.CpuRead(0x5800), 4); Eq("mul hi", r.M.CpuRead(0x5801), 1);
            r.W(0x5803, 0x5A); Eq("test reg", r.M.CpuRead(0x5803), 0x5A);
        });
        Case("209 JY ROM nametables", 209, 64, 256, r =>
        {
            r.W(0xD000, 0x20); r.W(0xD002, 0x80); r.W(0xB000, 7); r.W(0xB001, 0x81); r.W(0xB004, 0); r.W(0xB005, 0);
            Eq("209 nt0 ROM bank 7", r.M.PpuPeek(0x2000) | (r.M.PpuPeek(0x2001) << 8), 7);
            r.M.PpuWrite(0x2400, 0x42); Eq("209 nt1 CIRAM page 1", r.M.Ciram[0x400], (byte)0x42);
            r.W(0xD000, 0x60); r.W(0xB001, 9); Eq("209 all-ROM nt1", r.M.PpuPeek(0x2400) | (r.M.PpuPeek(0x2401) << 8), 9);
        });
        Case("211 JY always ROM nametables", 211, 64, 256, r =>
        {
            r.W(0xD002, 0x80); r.W(0xB000, 3);
            Eq("211 nt0 ROM", r.M.PpuPeek(0x2000) | (r.M.PpuPeek(0x2001) << 8), 3);
        });
        Case("90 JY IRQ (M2 source)", 90, 64, 256, r =>
        {
            r.W(0xC001, 0x40); r.W(0xC004, 0xFF); r.W(0xC005, 0xFF); r.W(0xC003, 0);
            Eq("irq before", r.M.Irq, false);
            r.M.CpuCycle();
            Eq("irq after one M2", r.M.Irq, true);
            r.W(0xC002, 0); Eq("irq ack", r.M.Irq, false);
            r.W(0xC006, 0x55); r.W(0xC001, 0x84); r.W(0xC004, 0x55 ^ 0x01); r.W(0xC005, 0x55 ^ 0x01); r.W(0xC003, 0);
            for (int i = 0; i < 2; i++) r.M.CpuCycle();   // 3-bit prescaler 1 -> 0 -> 7 (clocks the counter 1 -> 0)
            Eq("irq not yet", r.M.Irq, false);
            for (int i = 0; i < 8; i++) r.M.CpuCycle();   // counter wraps 0 -> $FF
            Eq("irq after counter wrap", r.M.Irq, true);
        });
    }

    static void Misc()
    {
        Case("243 Sachen SA-020A", 243, 16, 128, r =>
        {
            r.W(0x4100, 2); r.W(0x4101, 1);
            r.W(0x4100, 4); r.W(0x4101, 1);
            r.W(0x4100, 6); r.W(0x4101, 3);
            r.W(0x4100, 5); r.W(0x4101, 1);
            r.W(0x4100, 7); r.W(0x4101, 1);
            r.Prg("243", 4, 5, 6, 7); r.Chr("243", 120, 121, 122, 123, 124, 125, 126, 127); r.Mir("243", V);
        });
        Case("246", 246, 64, 256, r =>
        {
            r.W(0x6000, 5); r.W(0x6001, 6); r.W(0x6002, 7); r.W(0x6003, 8);
            r.W(0x6004, 3); r.W(0x6005, 4); r.W(0x6006, 5); r.W(0x6007, 6);
            r.Prg("246", 5, 6, 7, 8); r.Chr("246", 6, 7, 8, 9, 10, 11, 12, 13);
        });
        Case("77 Napoleon Senki", 77, 16, 32, r =>
        {
            r.W(0x8000, 0x31); r.Prg("77", 4, 5, 6, 7);
            Eq("77 chr rom 2K lo", r.ChrAt(0), 6); Eq("77 chr rom 2K hi", r.ChrAt(1), 7);
            r.M.ChrWrite(0x1000, 0x77); Eq("77 chr ram", r.M.PpuPeek(0x1000), (byte)0x77);
            r.Mir("77 four-screen", F);
        });
        Case("68.1 Sunsoft dual cartridge", 68, 18, 64, r =>
        {
            r.Prg("68.1 power on: the game's last bank fixed at $C000", 0, 1, 14, 15);
            r.W(0xF000, 0x0B); r.Prg("68.1 game bank", 6, 7, 14, 15);
            r.W(0xF000, 0x00); r.W(0x6000, 0); r.Prg("68.1 option ROM", 16, 17, 14, 15);
            r.W(0xF000, 0x03); r.Prg("68.1 option ROM mirrored", 16, 17, 14, 15);
            for (int i = 0; i < 107519; i++) r.M.CpuCycle();
            Eq("68.1 option ROM before the licence runs out", r.PrgAt(0), 16);
            r.M.CpuCycle();
            Eq("68.1 option ROM open bus after", r.M.CpuRead(0x8000), -1);
            Eq("68.1 game's fixed bank still readable", r.PrgAt(2), 14);
            r.W(0x6000, 0); Eq("68.1 a write to $6000 restarts the licence", r.PrgAt(0), 16);
        }, sub: 1);
        Case("68 plain", 68, 16, 64, r =>
        {
            r.Prg("68 power on", 0, 1, 14, 15);
            r.W(0xF000, 0x05); r.Prg("68 bank", 10, 11, 14, 15);
        });
        Case("96 Oeka Kids", 96, 16, 8, r =>
        {
            for (int p = 0; p < 8; p++) r.C.Chr[p * 0x1000] = (byte)p;
            r.W(0x8000, 0x06); r.Prg("96", 8, 9, 10, 11);
            r.M.PpuRead(0x2100);            // A9-A8 = 1 on a nametable (not attribute) fetch
            Eq("96 low 4K", r.M.PpuPeek(0x0000), (byte)5);
            Eq("96 high 4K fixed to 3", r.M.PpuPeek(0x1000), (byte)7);
            r.M.PpuRead(0x23C0);            // attribute fetch must not change the latch
            Eq("96 attr ignored", r.M.PpuPeek(0x0000), (byte)5);
            r.W(0x8000, 0x02);
            Eq("96 outer 0", r.M.PpuPeek(0x0000), (byte)1);
        }, chrRam: true);
    }

    /// <summary>An I2C master on the Bandai LZ93D50's $800D (bit 5 SCL, bit 6 SDA, bit 7 read) and $6000 bit 4 (the EEPROM's SDA),
    /// as the 24Cxx data sheets describe the bus: start, bytes MSB first with an acknowledge clock each, stop.</summary>
    sealed class I2c(Rig r, bool external = false)
    {
        // the Datach cartridge's EEPROM: SCL on $8000 bit 3, SDA on $800D (the main unit's SCL kept low); SCL goes low before SDA
        // changes and SDA changes before SCL rises, so only the changes meant as start and stop are seen as one
        void Lines(bool scl, bool sda, bool read = false)
        {
            if (!external) { r.W(0x800D, (scl ? 0x20 : 0) | (sda ? 0x40 : 0) | (read ? 0x80 : 0)); return; }
            if (!scl) r.W(0x8000, 0);
            r.W(0x800D, (sda ? 0x40 : 0) | (read ? 0x80 : 0));
            if (scl) r.W(0x8000, 0x08);
        }
        bool Sda => (r.M.CpuRead(0x6000) & 0x10) != 0;
        public void Start() { Lines(false, true); Lines(true, true); Lines(true, false); Lines(false, false); }
        public void Stop() { Lines(false, false); Lines(true, false); Lines(true, true); }
        /// <summary>Sends a byte; true when the EEPROM acknowledged it.</summary>
        public bool Send(int b)
        {
            for (int i = 7; i >= 0; i--) { bool bit = (b >> i & 1) != 0; Lines(false, bit); Lines(true, bit); Lines(false, bit); }
            Lines(false, true, true); Lines(true, true, true); bool ack = !Sda; Lines(false, true, true);
            return ack;
        }
        public int Receive(bool ack)
        {
            int b = 0;
            for (int i = 0; i < 8; i++) { Lines(false, true, true); Lines(true, true, true); b = b << 1 | (Sda ? 1 : 0); Lines(false, true, true); }
            Lines(false, !ack); Lines(true, !ack); Lines(false, !ack);
            return b;
        }
    }

    static void BandaiEeprom()
    {
        Case("159 X24C01", 159, 16, 128, r =>
        {
            var bus = new I2c(r);
            Eq("159 idle line high", r.M.CpuRead(0x6000) & 0x10, 0x10);
            bus.Start();
            Eq("159 address+write acked", bus.Send(0x10 << 1), true);
            Eq("159 data 1 acked", bus.Send(0x5A), true);
            Eq("159 data 2 acked", bus.Send(0xC3), true);
            bus.Stop();
            Eq("159 bytes kept in save RAM", (r.M.SaveRam[0x10], r.M.SaveRam[0x11]), ((byte)0x5A, (byte)0xC3));
            bus.Start();
            Eq("159 address+read acked", bus.Send(0x10 << 1 | 1), true);
            Eq("159 read 1", bus.Receive(true), 0x5A);
            Eq("159 read 2 (sequential)", bus.Receive(false), 0xC3);
            bus.Stop();
            Eq("159 released after stop", r.M.CpuRead(0x6000) & 0x10, 0x10);
        });
        Case("16.5 24C02", 16, 16, 128, r =>
        {
            var bus = new I2c(r);
            bus.Start();
            Eq("24C02 other device not acked", bus.Send(0x50), false);
            bus.Stop();
            bus.Start();
            Eq("24C02 device+write acked", bus.Send(0xA0), true);
            Eq("24C02 word address acked", bus.Send(0x87), true);
            Eq("24C02 data acked", bus.Send(0x11), true);
            Eq("24C02 data in the same page acked", bus.Send(0x22), true);
            bus.Stop();
            Eq("24C02 page write wraps", (r.M.SaveRam[0x87], r.M.SaveRam[0x80]), ((byte)0x11, (byte)0x22));
            bus.Start(); bus.Send(0xA0); bus.Send(0x87);
            bus.Start();                                      // repeated start: a random read
            Eq("24C02 device+read acked", bus.Send(0xA1), true);
            Eq("24C02 random read", bus.Receive(false), 0x11);
            bus.Stop();
        }, sub: 5, battery: true);
        Case("157 Datach", 157, 16, 8, r =>
        {
            r.W(0x8001, 5); r.Chr("157 CHR RAM is not banked", 0, 1, 2, 3, 4, 5, 6, 7);
            r.W(0x8008, 3); r.Prg("157 PRG", 6, 7, 14, 15);
            var bus = new I2c(r);
            bus.Start();
            Eq("157 main unit 24C02 answers", bus.Send(0xA0), true);
            bus.Stop();
        }, chrRam: true);
        Case("157 Battle Rush's second EEPROM", 157, 16, 8, r =>
        {
            // NESdev "INES Mapper 157": the cartridge's X24C01 has its own SCL ($8000-$8003 bit 3) and shares SDA ($800D bit 6);
            // $6000 bit 4 is the two outputs ANDed. It answers any start, so the main unit's clock stays low meanwhile.
            var ext = new I2c(r, external: true);
            Eq("157 idle line high", r.M.CpuRead(0x6000) & 0x10, 0x10);
            ext.Start();
            Eq("157 X24C01 address+write acked", ext.Send(0x21 << 1), true);
            Eq("157 X24C01 data acked", ext.Send(0x6B), true);
            ext.Stop();
            Eq("157 X24C01 byte after the main unit's 256", (r.M.SaveRam[Mapper016.ExternalEepromOffset + 0x21], r.M.SaveRam[0x21]), ((byte)0x6B, (byte)0));
            ext.Start();
            Eq("157 X24C01 address+read acked", ext.Send(0x21 << 1 | 1), true);
            Eq("157 X24C01 read", ext.Receive(false), 0x6B);
            ext.Stop();
            var main = new I2c(r);
            main.Start();
            Eq("157 main unit still answers", main.Send(0xA0), true);
            Eq("157 main unit word address", main.Send(0x21), true);
            Eq("157 main unit data", main.Send(0x99), true);
            main.Stop();
            Eq("157 main unit byte in its own place", (r.M.SaveRam[0x21], r.M.SaveRam[Mapper016.ExternalEepromOffset + 0x21]), ((byte)0x99, (byte)0x6B));
        }, chrRam: true, battery: true, byte10: 0x10);
        Case("157 without the second EEPROM", 157, 16, 8, r =>
        {
            var ext = new I2c(r, external: true);
            ext.Start();
            Eq("157 no X24C01 without PRG-NVRAM 128", ext.Send(0x21 << 1), false);
        }, chrRam: true, battery: true);
        Case("157 barcode reader", 157, 16, 8, r =>
        {
            var bc = ((Mapper016)r.M).Barcode!;
            int Bit() => r.M.CpuRead(0x6000) >> 3 & 1;
            Eq("157 reader idle reads 0 (no card)", Bit(), 0);
            Eq("157 other bits open bus", r.M.CpuRead(0x6000) & 0xE7, r.N.OpenBus & 0xE7);
            bc.Swipe("96385074");
            Eq("157 the quiet zone reads light (1) at once", Bit(), 1);
            // the modules as they pass (1 = dark here, the reader's 0), one every CyclesPerModule cycles, after the quiet zone
            var seen = new System.Text.StringBuilder();
            int total = (67 + 2 * DatachBarcode.QuietModules) * DatachBarcode.CyclesPerModule;
            int firstDark = -1;
            for (int c = 0; c < total; c++)
            {
                int b = Bit();
                if (b == 0 && firstDark < 0) firstDark = c;
                if (c % DatachBarcode.CyclesPerModule == DatachBarcode.CyclesPerModule / 2) seen.Append(b == 1 ? '0' : '1');
                r.M.CpuCycle();
            }
            Eq("157 the first bar after the quiet zone", firstDark, DatachBarcode.QuietModules * DatachBarcode.CyclesPerModule);
            string q = new('0', DatachBarcode.QuietModules);
            Eq("157 EAN-8 96385074 as it passes", seen.ToString(), q + "101" + "0001011" + "0101111" + "0111101" + "0110111" + "01010"
                + "1001110" + "1110010" + "1000100" + "1011100" + "101" + q);
            Eq("157 swipe over", bc.Busy, false);
            Eq("157 no card after it reads 0", Bit(), 0);
            // check digits: weights 3 and 1 from the right (4006381333931 is the usual EAN-13 example; 1 and 3 would give 7)
            Eq("157 check digit of 400638133393", DatachBarcode.CheckDigit("400638133393"), 1);
            Eq("157 EAN-8 5901234 made whole", DatachBarcode.Normalize("5901234"), "59012344");
            var ean13 = DatachBarcode.Encode("4901234567894");
            Eq("157 EAN-13 is 95 modules", ean13.Length, 95);
            Eq("157 EAN-13 4901234567894 left half (first digit 4: L G L L G G)", string.Concat(ean13.Skip(3).Take(42)),
                "0001011" + "0100111" + "0011001" + "0010011" + "0100001" + "0011101");
        }, chrRam: true);
        Case("153 Famicom Jump II", 153, 64, 8, r =>
        {
            r.Prg("153 power on", 0, 1, 30, 31);
            r.W(0x8008, 2); r.Prg("153 inner bank", 4, 5, 30, 31);
            for (int a = 0x8000; a <= 0x8003; a++) r.W(a, 1);
            r.Prg("153 second 256 KiB", 36, 37, 62, 63);
            Eq("153 new WRAM is 0xFF", r.M.SaveRam.All(x => x == 0xFF), true);
            r.C.HasPrgRam = true; // the rig header declares no PRG RAM
            r.W(0x6000, 0x42); Eq("153 WRAM disabled", r.M.CpuRead(0x6000), -1);
            r.W(0x800D, 0x20); r.W(0x6000, 0x42); Eq("153 WRAM enabled", r.M.CpuRead(0x6000), 0x42);
            r.W(0x800D, 0x00); Eq("153 WRAM disabled again", r.M.CpuRead(0x6000), -1);
            r.W(0x8001, 5); r.Chr("153 CHR RAM is not banked", 0, 1, 2, 3, 4, 5, 6, 7);
        }, chrRam: true, battery: true);
        Case("16.4 FCG has no EEPROM", 16, 16, 128, r =>
        {
            var bus = new I2c(r);
            bus.Start();
            Eq("FCG device not acked", bus.Send(0xA0), false);
        }, sub: 4, battery: true);
    }

    /// <summary>Every supported mapper: construct, hammer registers and bus reads with pseudo-random data, expect no exceptions.</summary>
    /// <summary>Bandai Karaoke Studio (188) and the Konami QTa adapter's VRC5 (547), from the NESdev wiki pages "INES Mapper 188"
    /// and "NES 2.0 Mapper 547".</summary>
    static void KaraokeAndQta()
    {
        Case("188 Karaoke Studio with a song cartridge", 188, 32, 0, r =>
        {
            r.Prg("power-on: cartridge bank 0, internal last", 16, 17, 14, 15);
            r.W(0x8000, 0x13); r.Prg("R=1 internal 3", 6, 7, 14, 15); r.Mir("X=0", V);
            r.W(0xC123, 0x22); r.Prg("R=0 cartridge 2", 20, 21, 14, 15); r.Mir("X=1", H);
            r.N.Pads[1].Buttons = Controller.A; r.N.OpenBus = 0xA8;
            Eq("$6000: unit A pressed (0), B released (1), D3-D7 open bus", r.M.CpuRead(0x6000), 0xA8 | 0x02);
            r.N.Pads[1].Buttons = Controller.B;
            Eq("$7FFF: unit B pressed", r.M.CpuRead(0x7FFF), 0xA8 | 0x01);
        }, chrRam: true);
        Case("188 Karaoke Studio alone", 188, 16, 0, r =>
        {
            Eq("power-on: the empty slot is open bus", r.M.CpuRead(0x8000), -1);
            Eq("$C000 internal last", r.PrgAt(2), 14);
            r.W(0x8000, 0x15); r.Prg("R=1 internal 5", 10, 11, 14, 15);
            r.W(0x8000, 0x01); Eq("R=0 open bus again", r.M.CpuRead(0xA000), -1);
        }, chrRam: true);
        Case("547 QTa banks, RAM, mirroring, QTRAM", 547, 80, 128, r =>
        {
            Eq("$E000 is the cartridge's last bank", r.PrgAt(3), 79);
            r.W(0xD200, 0x05); r.W(0xD3FF, 0x47); r.W(0xD400, 0x7F);
            r.Prg("adapter 5, cartridge 7 and 63", 5, 16 + 7, 16 + 63, 79);
            r.W(0xD000, 0x00); r.W(0x6000, 0x11);
            r.W(0xD000, 0x01); r.W(0x6000, 0x22);
            r.W(0xD000, 0x10); r.W(0x6000, 0x33);
            r.W(0xD100, 0x11); r.W(0x7001, 0x44);
            Eq("cartridge RAM 4 KB bank 0", r.M.SaveRam[0], (byte)0x11);
            Eq("cartridge RAM 4 KB bank 1", r.M.SaveRam[0x1000], (byte)0x22);
            Eq("adapter RAM bank 0", r.M.SaveRam[0x2000], (byte)0x33);
            Eq("$7000 window, adapter RAM bank 1", r.M.SaveRam[0x3001], (byte)0x44);
            r.W(0xD000, 0x01); Eq("$6000 reads its bank back", r.M.CpuRead(0x6000), 0x22);
            r.W(0xDA00, 0x02); r.Mir("M=1", H);
            r.W(0xDA00, 0x00); r.Mir("M=0", V);
            r.M.PpuWrite(0x2005, 0x77);
            r.W(0xDA00, 0x01); r.M.PpuWrite(0x2005, 0x99);
            Eq("Q=1 writes go to the QTRAM, not CIRAM", r.M.PpuPeek(0x2005), (byte)0x77);
            var q = (NesCore.Mappers.Mapper547)r.M;
            r.C.Chr[0x2800] = 0x11; r.C.Chr[0x2801] = 0x5A; r.C.Chr[0x2802] = 0x66; r.C.Chr[0x2810] = 0x3C;
            Eq("kanji bank 5, tile 0 row 0", q.BackgroundPattern(0x45, 0x0000), (byte)0x11);
            Eq("tile bit 0 to ROM A0", q.BackgroundPattern(0x45, 0x0010), (byte)0x5A);
            Eq("row bit 0 to ROM A1", q.BackgroundPattern(0x45, 0x0001), (byte)0x66);
            Eq("tile bit 1 to ROM A4", q.BackgroundPattern(0x45, 0x0020), (byte)0x3C);
            Eq("second plane, D7 = 0: zeros", q.BackgroundPattern(0x45, 0x0008), (byte)0x00);
            Eq("second plane, D7 = 1: ones", q.BackgroundPattern(0xC5, 0x0008), (byte)0xFF);
            r.M.ChrWrite(0x1004, 0xAB);
            Eq("D6 = 0: CHR RAM bank D0, A12 ignored", q.BackgroundPattern(0x01, 0x0004), (byte)0xAB);
            r.W(0xD500, 0x01); Eq("$D500 = 1: sprites' $0000 is CHR RAM bank 1", r.M.PpuPeek(0x0004), (byte)0xAB);
        });
        Case("547 QTa kanji translation and IRQ", 547, 80, 128, r =>
        {
            // $DC00 = column, $DD00 = row; the grid is counted from $20 (see Mapper547.KanjiTile)
            r.W(0xDC00, 0x21); r.W(0xDD00, 0x21); r.W(0xDB00, 0);
            // (1, 1): 1 + 1 x 32 = 33, page 0: glyph 33, tile $84
            Eq("JIS 2121: tile low", r.M.CpuRead(0xDC00), 0x84); Eq("JIS 2121: QTRAM byte", r.M.CpuRead(0xDD00), 0x40);
            // row $30 (16), column $49 (41): 9 + 0 x 32 + 1 x 512 + 1 x 1536 = 2057, page 8 -> 6: glyph $609, tile $1824 + quarter 3
            r.W(0xDD00, 0x30); r.W(0xDC00, 0x49); r.W(0xDB00, 7);
            Eq("JIS 3049 quarter 3: tile low", r.M.CpuRead(0xDC00), 0x27); Eq("JIS 3049 alternate: QTRAM byte", r.M.CpuRead(0xDDFF), 0xD8);
            // row $50 (48), column $7E (94): 30 + 0 + 2 x 512 + 3 x 1536 = 5662, page 22 -> 4: glyph $41E, tile $1078
            r.W(0xDD00, 0x50); r.W(0xDC00, 0x7E); r.W(0xDB00, 0);
            Eq("JIS 507E: tile low", r.M.CpuRead(0xDC00), 0x78); Eq("JIS 507E: QTRAM byte", r.M.CpuRead(0xDD00), 0x50);
            r.W(0xD600, 0xFE); r.W(0xD700, 0xFF); r.W(0xD900, 0x02);
            r.M.CpuCycle(); Eq("$FFFF: no IRQ yet", r.M.Irq, false);
            r.M.CpuCycle(); Eq("wrap: IRQ", r.M.Irq, true);
            r.M.CpuCycle(); r.M.CpuCycle(); Eq("reloaded from the latch: wraps again", r.M.Irq, true);
            r.W(0xD800, 0); Eq("$D800 acknowledges", r.M.Irq, false);
            r.M.CpuCycle(); r.M.CpuCycle(); Eq("E = A = 0: stopped", r.M.Irq, false);
        });
    }

    static void Smoke()
    {
        int[] all = { 0, 1, 2, 3, 4, 5, 7, 9, 10, 11, 15, 16, 19, 21, 22, 23, 24, 25, 26, 28, 33, 34, 41, 46, 48, 58, 61, 64, 65, 66, 68, 69, 70, 71, 72, 73, 75, 76, 77, 78, 79, 80,
            82, 85, 86, 87, 88, 89, 92, 93, 94, 95, 96, 97, 113, 118, 119, 140, 152, 154, 159, 180, 184, 185, 189, 191, 192, 194, 200, 201, 202, 203, 204, 205, 206, 207, 210, 212,
            213, 225, 226, 227, 228, 229, 230, 231, 232, 233, 235, 240, 242, 243, 246, 250, 13, 18, 32, 37, 45, 47, 67, 105, 90, 91, 133, 144, 148, 151, 146, 193, 209, 211, 188, 547 };
        _case = "smoke";
        int failBefore = _fail;
        foreach (int m in all)
        {
            foreach (bool chrRam in new[] { false, true })
            {
                try
                {
                    var r = new Rig(m, 64, 256, 0, V, chrRam);
                    var rnd = new Random(m);
                    for (int i = 0; i < 4000; i++)
                    {
                        ushort a = (ushort)(rnd.Next(2) == 0 ? rnd.Next(0x4020, 0x10000) : rnd.Next(0x8000, 0x10000));
                        r.M.CpuWrite(a, (byte)rnd.Next(256));
                        r.M.CpuRead((ushort)rnd.Next(0x4020, 0x10000));
                        r.M.CpuCycle();
                        ushort p = (ushort)rnd.Next(0x4000);
                        if (rnd.Next(4) == 0) r.M.PpuWrite(p, (byte)rnd.Next(256)); else r.M.PpuRead(p);
                        _ = r.M.PpuPeek(p);
                    }
                    _pass++;
                }
                catch (Exception e)
                {
                    _fail++;
                    Console.WriteLine($"FAIL  [smoke] mapper {m} chrRam={chrRam}: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                }
            }
        }
        if (_fail == failBefore) Console.WriteLine($"ok    smoke ({all.Length} mappers x 2)");
    }
}
