using GbaCore;

/// <summary>gbatest's test ROMs, save types, save states and determinism.</summary>
static partial class GbaTest
{
    internal static uint FrameHash(uint[] fb)
    {
        uint h = 2166136261;
        foreach (uint p in fb) { h = (h ^ (p & 0xFFFFFF)) * 16777619; }
        return h;
    }

    static Gba Boot(string path, byte[]? bios = null)
    {
        var g = new Gba { RtcStartTime = 1700000000 };
        g.Apu.DiscardOutput = true;
        g.Load(File.ReadAllBytes(path), bios);
        return g;
    }

    /// <summary>The CPU sits in a branch-to-itself loop (ARM B . or THUMB B .).</summary>
    static bool AtIdle(Gba g)
    {
        uint pc = g.Cpu.NextPc;
        return g.Cpu.T ? (g.PeekByte(pc) | g.PeekByte(pc + 1) << 8) == 0xE7FE
            : (uint)(g.PeekByte(pc) | g.PeekByte(pc + 1) << 8 | g.PeekByte(pc + 2) << 16 | g.PeekByte(pc + 3) << 24) == 0xEAFFFFFE;
    }

    /// <summary>The picture FuzzARM shows when every test passed ("End of testing" on black).</summary>
    const uint FuzzArmPassHash = 0x9D65B55E;
    /// <summary>ARMWrestler's ARM pages (ALU 1, ALU 2 / misc, loads 1, loads 2, LDM/STM), each with every line "OK"
    /// (checked by eye once, then by hash).</summary>
    static readonly uint[] ArmWrestlerPages = [0x50D79D47, 0x70C7E0C6, 0x15F8E6C8, 0xFEDB25D1, 0xF6E33F8C];

    static int RunRoms(string dir, string? only, byte[]? bios, bool verbose)
    {
        int failed = 0;
        string label = bios == null ? "" : " (original BIOS)";
        foreach (var f in new[] { "arm/arm", "thumb/thumb", "memory/memory", "bios/bios", "unsafe/unsafe", "nes/nes", "save/none", "save/sram",
            "save/flash64", "save/flash128", "ppu/hello", "ppu/shades", "ppu/stripes" })
        {
            string path = Path.Combine(dir, "jsmolka", f + ".gba");
            if (only != null && !f.Contains(only, StringComparison.OrdinalIgnoreCase)) continue;
            if (!File.Exists(path)) { Console.WriteLine($"   missing {path}"); failed++; continue; }
            var g = Boot(path, bios);
            int frames = 0;
            while (frames < 600 && !(frames > 30 && AtIdle(g))) { g.RunFrame(); frames++; }
            for (int k = 0; k < 2; k++) g.RunFrame();
            bool ppu = f.StartsWith("ppu", StringComparison.Ordinal) || f == "nes/nes";
            bool ok = ppu ? AtIdle(g) || f == "nes/nes" : AtIdle(g) && g.Cpu.R[12] == 0;
            if (!ok) failed++;
            Console.WriteLine($"   jsmolka {f,-16} {(ok ? "pass" : "FAIL")}{label}  {(ppu ? $"picture {FrameHash(g.FrameBuffer):X8}" : $"r12 {g.Cpu.R[12]}")} after {frames} frames");
        }
        foreach (var f in new[] { "ARM_Any", "ARM_DataProcessing", "THUMB_Any", "THUMB_DataProcessing", "FuzzARM" })
        {
            string path = Path.Combine(dir, "fuzzarm", f + ".gba");
            if (only != null && !f.Contains(only, StringComparison.OrdinalIgnoreCase)) continue;
            if (!File.Exists(path)) { Console.WriteLine($"   missing {path}"); failed++; continue; }
            var g = Boot(path, bios);
            uint h = 0;
            for (int k = 0; k < 2400 && h != FuzzArmPassHash; k++) { g.RunFrame(); if (k % 60 == 59) h = FrameHash(g.FrameBuffer); }
            bool ok = h == FuzzArmPassHash;
            if (!ok) failed++;
            Console.WriteLine($"   fuzzarm {f,-20} {(ok ? "pass" : "FAIL")}{label}  picture {h:X8}");
        }
        {
            string path = Path.Combine(dir, "armwrestler", "armwrestler-gba-fixed.gba");
            if ((only == null || "armwrestler".Contains(only, StringComparison.OrdinalIgnoreCase)) && File.Exists(path))
            {
                var g = Boot(path, bios);
                // Start on the menu runs the ARM tests; Start again turns the page
                var seen = new List<uint>();
                for (int f = 0; f < 60 * 6; f++)
                {
                    g.Buttons = (ushort)(f % 60 < 4 && f > 0 ? 8 : 0);
                    g.RunFrame();
                    if (f % 60 == 55 && f > 60) seen.Add(FrameHash(g.FrameBuffer));
                }
                bool ok = seen.SequenceEqual(ArmWrestlerPages);
                if (!ok) failed++;
                Console.WriteLine($"   armwrestler ARM pages 1-5      {(ok ? "pass" : "FAIL")}{label}  pictures {string.Join(" ", seen.Select(x => x.ToString("X8", System.Globalization.CultureInfo.InvariantCulture)))}");
            }
        }
        return failed;
    }

    // ---------------------------------------------------------------- save types

    static int RunSave()
    {
        int failed = 0;
        void C(bool ok, string what) { if (!ok) failed++; Console.WriteLine($"   {(ok ? "ok  " : "FAIL")} {what}"); }
        foreach (var (id, kind) in new (string, GbaSaveKind)[]
        {
            ("EEPROM_V124", GbaSaveKind.Eeprom), ("SRAM_V113", GbaSaveKind.Sram), ("SRAM_F_V100", GbaSaveKind.Sram),
            ("FLASH_V126", GbaSaveKind.Flash64), ("FLASH512_V131", GbaSaveKind.Flash64), ("FLASH1M_V103", GbaSaveKind.Flash128),
        })
        {
            var c = GbaCartridge.Parse(SyntheticRom(id));
            C(c.SaveKind == kind && !c.DetectSaveByAccess, $"ID string {id} -> {c.SaveKind}");
        }
        var none = GbaCartridge.Parse(SyntheticRom());
        C(none.SaveKind == GbaSaveKind.None && none.DetectSaveByAccess, "no ID string: learnt from access");

        // past the ROM's end: open bus (the halfword address) on an ordinary cartridge, the ROM again on a Famicom Mini /
        // Classic NES Series one (game code F...; Classic NES Series - Metroid compares a ROM byte with the one 3 MB above it
        // before it takes the pad)
        var mirror = SyntheticRom(size: 0x1000);
        mirror[0x100] = 0x5A;
        var g = new Gba(); g.Load(mirror);
        uint open = g.Read16(0x08301100, false);
        var fam = SyntheticRom(size: 0x1000);
        "FMRE"u8.CopyTo(fam.AsSpan(0xAC));
        fam[0x100] = 0x5A;
        g = new Gba(); g.Load(fam);
        uint mirrored = g.Read16(0x08301100, false), mirrored8 = g.Read8(0x08300100, false);
        C(open == (0x301100u >> 1 & 0xFFFF) && mirrored == 0x5A && mirrored8 == 0x5A,
            $"past the ROM's end: open bus {open:X4} on an ordinary cartridge, the ROM's mirror {mirrored:X4} on a Classic NES Series one");
        // the memory viewer and the BIOS read through PeekByte: the same bytes as the CPU on the Classic NES Series, the open bus elsewhere
        var plain = new Gba(); plain.Load(mirror);
        byte peeked = g.PeekByte(0x08300100), peekedOpen = plain.PeekByte(0x08300100);
        C(peeked == 0x5A && peeked == mirrored8 && peekedOpen == 0x80,
            $"PeekByte past the ROM's end: the mirror {peeked:X2} on a Classic NES Series cartridge (the CPU reads {mirrored8:X2}), open bus {peekedOpen:X2} on an ordinary one");

        // learnt from access: a plain write makes SRAM, the flash command sequence makes flash
        g = new Gba(); g.Load(SyntheticRom());
        g.Write8(0x0E000010, 0x42, false);
        C(g.Save.Kind == GbaSaveKind.Sram && g.Read8(0x0E000010, false) == 0x42, "first write to 0E000010h makes 32 KiB SRAM");
        g = new Gba(); g.Load(SyntheticRom());
        g.Write8(0x0E005555, 0xAA, false); g.Write8(0x0E002AAA, 0x55, false); g.Write8(0x0E005555, 0x90, false);
        uint idLo = g.Read8(0x0E000000, false), idHi = g.Read8(0x0E000001, false);
        C(g.Save.Kind == GbaSaveKind.Flash64 && idLo == 0x32 && idHi == 0x1B, $"flash command sequence makes 64 KiB flash, ID {idHi:X2}{idLo:X2}");

        // flash 128K: ID, program, bank switch, sector erase
        g = new Gba(); g.Load(SyntheticRom("FLASH1M_V103"));
        void Cmd(byte v) { g.Write8(0x0E005555, 0xAA, false); g.Write8(0x0E002AAA, 0x55, false); g.Write8(0x0E005555, v, false); }
        Cmd(0x90);
        C(g.Read8(0x0E000000, false) == 0x62 && g.Read8(0x0E000001, false) == 0x13, "flash 128K ID 1362h (Sanyo)");
        Cmd(0xF0);
        Cmd(0xA0); g.Write8(0x0E000123, 0x5A, false);
        Cmd(0xB0); g.Write8(0x0E000000, 1, false);
        Cmd(0xA0); g.Write8(0x0E000123, 0xA5, false);
        bool bank1 = g.Read8(0x0E000123, false) == 0xA5;
        Cmd(0xB0); g.Write8(0x0E000000, 0, false);
        bool bank0 = g.Read8(0x0E000123, false) == 0x5A;
        C(bank0 && bank1 && g.Save.Data[0x123] == 0x5A && g.Save.Data[0x10123] == 0xA5, "flash program and bank switch");
        Cmd(0x80); g.Write8(0x0E005555, 0xAA, false); g.Write8(0x0E002AAA, 0x55, false); g.Write8(0x0E000000, 0x30, false);
        C(g.Read8(0x0E000123, false) == 0xFF, "flash sector erase");
        var sav = g.GetBatteryRam()!;
        var g2 = new Gba(); g2.Load(SyntheticRom("FLASH1M_V103")); g2.LoadBatteryRam(sav);
        C(sav.Length == 0x20000 && g2.Save.Data[0x10123] == 0xA5, ".sav round trip (128 KiB)");

        // EEPROM through DMA 3: 8 KiB size learnt from a 81-bit write, then read back
        g = new Gba(); g.Load(SyntheticRom("EEPROM_V124", 0x100000));
        var bits = new List<int> { 1, 0 };
        for (int i = 13; i >= 0; i--) bits.Add(5 >> i & 1);          // block 5
        ulong value = 0x0123456789ABCDEF;
        for (int i = 63; i >= 0; i--) bits.Add((int)(value >> i & 1));
        bits.Add(0);
        for (int i = 0; i < bits.Count; i++) g.Write16(0x02000000 + (uint)i * 2, (ushort)bits[i], false);
        DmaToEeprom(g, 0x02000000, 0x0D000000, bits.Count);
        C(g.Save.Kind == GbaSaveKind.Eeprom8K && g.Save.Data[40] == 0x01 && g.Save.Data[47] == 0xEF, $"EEPROM 8 KiB from a {bits.Count}-bit DMA write");
        var rd = new List<int> { 1, 1 };
        for (int i = 13; i >= 0; i--) rd.Add(5 >> i & 1);
        rd.Add(0);
        for (int i = 0; i < rd.Count; i++) g.Write16(0x02000000 + (uint)i * 2, (ushort)rd[i], false);
        DmaToEeprom(g, 0x02000000, 0x0D000000, rd.Count);
        DmaToEeprom(g, 0x0D000000, 0x02001000, 68);
        ulong back = 0;
        for (int i = 4; i < 68; i++) back = back << 1 | (g.Read16(0x02001000 + (uint)i * 2, false) & 1u);
        C(back == value, $"EEPROM read back {back:X16}");
        return failed;
    }

    static void DmaToEeprom(Gba g, uint src, uint dst, int count)
    {
        g.Write32(0x040000D4, src, false);
        g.Write32(0x040000D8, dst, false);
        g.Write16(0x040000DC, (ushort)count, false);
        g.Write16(0x040000DE, 0x8000, false);
        for (int i = 0; i < 4; i++) g.StepInstruction();
    }

    // ---------------------------------------------------------------- states and determinism

    static int RunState(string dir)
    {
        int failed = 0;
        void C(bool ok, string what) { if (!ok) failed++; Console.WriteLine($"   {(ok ? "ok  " : "FAIL")} {what}"); }
        string path = Path.Combine(dir, "jsmolka", "nes", "nes.gba");
        if (!File.Exists(path)) { Console.WriteLine($"   missing {path}"); return 1; }
        var a = Boot(path);
        for (int k = 0; k < 90; k++) { a.Buttons = (ushort)(k % 7 == 0 ? 1 : 0); a.RunFrame(); }
        var state = a.SaveState();
        for (int k = 0; k < 60; k++) { a.Buttons = (ushort)(k % 5 == 0 ? 8 : 0); a.RunFrame(); }
        uint h1 = a.StateHash(), f1 = FrameHash(a.FrameBuffer);
        var b = Boot(path);
        b.LoadState(state);
        for (int k = 0; k < 60; k++) { b.Buttons = (ushort)(k % 5 == 0 ? 8 : 0); b.RunFrame(); }
        C(b.StateHash() == h1 && FrameHash(b.FrameBuffer) == f1, $"save state round trip ({state.Length} bytes): same state and picture 60 frames later");

        uint before = b.StateHash();
        var damaged = (byte[])state.Clone();
        for (int i = 20; i < damaged.Length; i += 7) damaged[i] ^= 0x5A;
        bool refused = false;
        try { b.LoadState(damaged); } catch (InvalidDataException) { refused = true; }
        C(refused && b.StateHash() == before, "damaged state file refused, console unchanged");
        refused = false;
        try { b.LoadState(state[..(state.Length / 2)]); } catch (InvalidDataException) { refused = true; }
        C(refused && b.StateHash() == before, "truncated state file refused");
        var other = new Gba(); other.Load(SyntheticRom());
        refused = false;
        try { other.LoadState(state); } catch (InvalidDataException) { refused = true; }
        C(refused, "state of another game refused");

        var x = Boot(path); var y = Boot(path);
        for (int k = 0; k < 300; k++)
        {
            ushort btn = (ushort)((k * 7919 >> 3) & 0x3FF);
            x.Buttons = btn; y.Buttons = btn;
            x.RunFrame(); y.RunFrame();
        }
        C(x.StateHash() == y.StateHash() && FrameHash(x.FrameBuffer) == FrameHash(y.FrameBuffer), "determinism: two consoles, same input, same state after 300 frames");
        return failed;
    }
}
