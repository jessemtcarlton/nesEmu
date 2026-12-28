using GbaCore;
using GbCore;
using MdCore;
using NesCore.Inspect.Cpu;
using NesCore.Inspect.Strict;
using SmsCore;
using SnesCore;

// Strict-hardware mode's rules as the strictsweep of real games corrected them (docs/site/tools/ide-debugging.md): each test is a
// crafted program or picture with what the hardware does at the edge of a rule.
static partial class IdeDebugTest
{
    /// <summary>Runs <paramref name="frames"/> frames of <paramref name="core"/> with strict mode on every processor (the observer
    /// may be wrapped to record more) and returns the warnings; <paramref name="setup"/> runs before the first frame.</summary>
    static List<StrictWarning> Watch(ICpuDebugger core, IStrictHardware hw, int frames, Action run, Func<StrictMonitor, ICpuObserver>? wrap = null, Action<StrictMonitor>? setup = null)
    {
        var session = new CpuDebugSession(core, null);
        var log = new StrictLog();
        var m = new StrictMonitor(hw.CreateStrictRules(), [.. session.Hooks.Select(h => h.Cpu)], log);
        try
        {
            session.Observer = wrap?.Invoke(m) ?? m;
            setup?.Invoke(m);
            for (int i = 0; i < frames; i++) { run(); m.EndFrame(); }
        }
        finally { m.Detach(); session.Release(); }
        return log.Since(0);
    }

    static string Show(List<StrictWarning> w) => w.Count == 0 ? "none" : string.Join("\n  ", w.Select(x => x.ToString()));

    static void StrictRules()
    {
        // NES: the 6502's dummy reads of indexed stores, page crossings and zp,X are bus cycles the program never sees
        var w = NesStrict("strict-dummy.s", 3);
        bool Uninit(long a) => w.Any(x => x.Kind == StrictKind.UninitialisedRead && x.Address == a);
        Check(!Uninit(0x610) && !Uninit(0x510) && !Uninit(0x40) && !w.Any(x => x.Kind == StrictKind.OpenBusRead),
            $"strict (NES): no warning for the dummy reads of STA abs,X, STA $4000,Y, a page crossing and zp,X:\n  {Show(w)}");
        Check(Uninit(0x45) && Uninit(0x520), $"strict (NES): the real reads of RAM nothing wrote are still warned ($45 by zp,X, $0520):\n  {Show(w)}");

        StrictGameBoy();
        StrictSnes();
        StrictSpriteTables();
        StrictGba();
    }

    // ------------------------------------------------------------------ Game Boy

    /// <summary>A Game Boy program: one write to each byte of 8000-8FFF with the LCD on, one read of each byte of 9000-9FFF, a write
    /// and a read of FEA0-FEFF; or (<paramref name="dma"/>) an OAM DMA from work RAM with the code running on in ROM.</summary>
    static byte[] GbStrictRom(byte cgbFlag, bool dma)
    {
        var rom = GbBootTest.TestCart(cgbFlag, 0, "00", "STRICT");
        rom[0x100] = 0x00; rom[0x101] = 0xC3; rom[0x102] = 0x50; rom[0x103] = 0x01; // nop; jp $0150
        byte[] code = dma ?
        [
            0x31, 0xFE, 0xFF,       // ld sp,$FFFE
            0x3E, 0xC0,             // ld a,$C0
            0xE0, 0x46,             // ldh [$46],a: OAM DMA from $C000
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, // nops in ROM while it runs (on the DMG the CPU sees the DMA's bytes)
            0x06, 0x3C,             // ld b,60
            0x05, 0x20, 0xFD,       // wait: dec b; jr nz,wait (240 M-cycles, past the DMA's 160)
            0xFA, 0xA1, 0xFE,       // ld a,[$FEA1]: a sign the program ran on past the DMA
            0x18, 0xFE,             // jr -2
        ] :
        [
            0x31, 0xFE, 0xFF,       // ld sp,$FFFE
            0x21, 0x00, 0x80,       // ld hl,$8000
            0x22,                   // loop: ld [hl+],a
            0x7C,                   // ld a,h
            0xFE, 0x90,             // cp $90
            0x20, 0xFA,             // jr nz,loop
            0x21, 0x00, 0x90,       // ld hl,$9000 (reads of other addresses: each address is warned once)
            0x2A,                   // reads: ld a,[hl+]
            0x7C,                   // ld a,h
            0xFE, 0xA0,             // cp $A0
            0x20, 0xFA,             // jr nz,reads
            0x3E, 0x01,             // ld a,1
            0xEA, 0xA0, 0xFE,       // ld [$FEA0],a: ignored (information)
            0xFA, 0xA1, 0xFE,       // ld a,[$FEA1]: models answer differently (a warning)
            0x18, 0xFE,             // jr -2
        ];
        code.CopyTo(rom, 0x150);
        return rom;
    }

    static void StrictGameBoy()
    {
        foreach (bool cgb in new[] { false, true })
        {
            string sys = cgb ? "Game Boy Color" : "Game Boy";
            var gb = new GameBoy { RequestedModel = cgb ? GbModel.Cgb : GbModel.Dmg };
            gb.Load(GbStrictRom(cgb ? (byte)0x80 : (byte)0, dma: false), null);
            // the first access of each VRAM address, with the PPU's lock and the STAT mode at that moment
            var blocked = new HashSet<long>[2];
            var mode3 = new HashSet<long>[2];
            var first = new HashSet<long>[2];
            for (int k = 0; k < 2; k++) { blocked[k] = []; mode3[k] = []; first[k] = []; }
            int[] seen = new int[2];
            var w = Watch(gb, gb, 8, gb.RunFrame, m => new Recorder(m, (address, write) =>
            {
                if (address is < 0x8000 or >= 0xA000) return;
                int k = write ? 1 : 0;
                if (!first[k].Add(address)) return; // the rule warns of an address once: the first access decides
                seen[k]++;
                if (!(write ? gb.Ppu.VramWritable : gb.Ppu.VramReadable)) blocked[k].Add(address);
                if (gb.Ppu.Mode == 3) mode3[k].Add(address);
            }));
            HashSet<long> Warned(string what) => w.Where(x => x.Kind == StrictKind.VideoWriteWhileDrawing && x.Text.StartsWith(what, StringComparison.Ordinal)).Select(x => x.Address).ToHashSet();
            var writes = Warned("VRAM write");
            Check(seen[1] == 0x1000 && blocked[1].Count > 0 && writes.SetEquals(blocked[1]),
                $"strict ({sys}): a VRAM write is warned exactly when the PPU's lock drops it ({seen[1]} writes, {writes.Count} warned, {blocked[1].Count} dropped)");
            // the read lock starts an M-cycle before STAT shows mode 3 (Mooneye lcdon_timing): STAT's number is not the rule
            var reads = Warned("VRAM read");
            Check(seen[0] == 0x1000 && blocked[0].Count > 0 && reads.SetEquals(blocked[0]) && !mode3[0].SetEquals(blocked[0]),
                $"strict ({sys}): a VRAM read is warned exactly when the PPU's lock answers FF, not by STAT's mode ({seen[0]} reads, {reads.Count} warned, {blocked[0].Count} locked, {mode3[0].Count} in mode 3)");
            var fea = w.Where(x => x.Kind == StrictKind.OpenBusRead).ToList();
            Check(fea.Any(x => x.Address == 0xFEA0 && x.Info) && fea.Any(x => x.Address == 0xFEA1 && !x.Info),
                $"strict ({sys}): a write to FEA0-FEFF is information, a read a warning:\n  {Show(fea)}");
            gb = new GameBoy { RequestedModel = cgb ? GbModel.Cgb : GbModel.Dmg };
            gb.Load(GbStrictRom(cgb ? (byte)0x80 : (byte)0, dma: true), null);
            var after = Watch(gb, gb, 1, gb.RunFrame);
            var dma = after.Where(x => x.Kind == StrictKind.DmaRace).ToList();
            Check(cgb ? dma.Count == 0 && after.Any(x => x.Address == 0xFEA1) : dma.Any(x => x.Address is >= 0x150 and < 0x180),
                $"strict ({sys}): code running in ROM during an OAM DMA from work RAM {(cgb ? "is fine (separate buses)" : "is warned (only HRAM is reachable)")}:\n  {Show(dma)}");
        }
    }

    /// <summary>Passes everything to the monitor and tells <c>seen</c> of every access first.</summary>
    sealed class Recorder(StrictMonitor inner, Action<long, bool> seen) : ICpuObserver
    {
        public bool WantsAccess => true;
        public void Exec(int index, DebugCpu cpu, long pc) => inner.Exec(index, cpu, pc);
        public void Access(int index, DebugCpu cpu, long address, int value, bool write, int size)
        {
            seen(address, write);
            inner.Access(index, cpu, address, value, write, size);
        }
    }

    // ------------------------------------------------------------------ Super NES

    static void StrictSnes()
    {
        byte[] program =
        [
            0x78, 0x18, 0xFB,       // SEI; CLC; XCE (native, 8-bit A and X)
            0xA9, 0x00, 0x8D, 0x81, 0x21, // LDA #0; STA $2181
            0xA9, 0x01, 0x8D, 0x82, 0x21, // LDA #1; STA $2182
            0x9C, 0x83, 0x21,       // STZ $2183: WRAM port at $000100
            0xA2, 0x10,             // LDX #16
            0x8D, 0x80, 0x21,       // port: STA $2180
            0xCA, 0xD0, 0xFA,       // DEX; BNE port
            0xAD, 0x05, 0x01,       // LDA $0105: written through the port
            0xAD, 0x20, 0x02,       // LDA $0220: nothing wrote it
            0xA9, 0x00, 0x8D, 0x81, 0x21, // LDA #0; STA $2181
            0xA9, 0x03, 0x8D, 0x82, 0x21, // LDA #3; STA $2182: WRAM port at $000300
            0xA9, 0x08, 0x8D, 0x00, 0x43, // LDA #$08; STA $4300: A to B, fixed A address, one register
            0xA9, 0x80, 0x8D, 0x01, 0x43, // LDA #$80; STA $4301: to $2180
            0x9C, 0x02, 0x43, 0xA9, 0x80, 0x8D, 0x03, 0x43, 0x9C, 0x04, 0x43, // A address $00:8000 (a ROM byte)
            0xA9, 0x10, 0x8D, 0x05, 0x43, 0x9C, 0x06, 0x43, // 16 bytes
            0xA9, 0x01, 0x8D, 0x0B, 0x42, // LDA #1; STA $420B: the DMA fills $0300-$030F
            0xAD, 0x08, 0x03,       // LDA $0308: written by the DMA
            0xA9, 0x80, 0x8D, 0x00, 0x43, // LDA #$80; STA $4300: B to A, one register
            0xA9, 0x34, 0x8D, 0x01, 0x43, // LDA #$34; STA $4301: from $2134 (the multiplication result)
            0x9C, 0x02, 0x43, 0xA9, 0x04, 0x8D, 0x03, 0x43, // A address $00:0400 (work RAM)
            0xA9, 0x04, 0x8D, 0x05, 0x43, // 4 bytes
            0xA9, 0x01, 0x8D, 0x0B, 0x42, // LDA #1; STA $420B: the DMA writes $0400-$0403 on the A bus
            0xAD, 0x02, 0x04,       // LDA $0402: written by the DMA
            0xA9, 0x0F, 0x8D, 0x00, 0x21, // LDA #$0F; STA $2100: the display on
            0xAD, 0x12, 0x42, 0x30, 0xFB, // vblank: LDA $4212; BMI vblank
            0xAD, 0x12, 0x42, 0x29, 0x40, 0xF0, 0xF9, // hblank: LDA $4212; AND #$40; BEQ hblank
            0x8D, 0x22, 0x21,       // STA $2122: CGRAM takes it in hblank
            0x8D, 0x18, 0x21,       // STA $2118: VRAM does not
            0x80, 0xFE,             // BRA *
        ];
        var s = new Snes();
        s.Apu.DiscardOutput = true;
        s.Load(SnesTest.TimingRom(program));
        var w = Watch(s, s, 3, s.RunFrame);
        bool Uninit(long a) => w.Any(x => x.Kind == StrictKind.UninitialisedRead && (x.Address & 0xFFFF) == a);
        Check(!Uninit(0x105) && !Uninit(0x308) && Uninit(0x220),
            $"strict (Super NES): work RAM written through $2180, by the CPU or a DMA, is written; RAM nothing wrote is warned:\n  {Show(w)}");
        Check(!Uninit(0x402), $"strict (Super NES): work RAM written by a DMA from the B bus is written:\n  {Show(w)}");
        var video = w.Where(x => x.Kind == StrictKind.VideoWriteWhileDrawing).ToList();
        Check(!video.Any(x => x.Address == 0x2122) && video.Any(x => x.Address == 0x2118),
            $"strict (Super NES): CGRAM written in hblank is fine, VRAM written in hblank is warned:\n  {Show(video)}");

        // the range rule: 40 small sprites on one line, wholly left of the screen (do not count), then at X = -256 (count)
        List<StrictWarning> Sprites(int xLow, int x9)
        {
            for (int n = 0; n < 128; n++)
            {
                s.Ppu.Oam[n * 4] = (byte)(n < 40 ? xLow : 0); s.Ppu.Oam[n * 4 + 1] = (byte)(n < 40 ? 100 : 0xF0);
                int hi = 0x200 + (n >> 2), shift = (n & 3) * 2;
                s.Ppu.Oam[hi] = (byte)((s.Ppu.Oam[hi] & ~(3 << shift)) | (n < 40 ? x9 : 0) << shift);
            }
            return Watch(s, s, 1, () => { });
        }
        var left = Sprites(0xC0, 1); // X = -64: 8 pixels wide, off the screen
        var edge = Sprites(0x00, 1); // X = -256
        Check(!left.Any(x => x.Kind == StrictKind.SpriteLimit) && edge.Any(x => x.Kind == StrictKind.SpriteLimit && x.Address == 100 && x.Info),
            $"strict (Super NES): sprites wholly left of the screen are not in range, sprites at X = -256 are (information):\n  {Show(left)}\n  {Show(edge)}");
    }

    // ------------------------------------------------------------------ Mega Drive and Master System sprite tables

    static void StrictSpriteTables()
    {
        // the Mega Drive: 21 sprites on one line, only sprite 0 in the link list, then all 21 linked
        var rom = new byte[0x10000];
        rom[0] = 0x00; rom[1] = 0xFF; rom[2] = 0xFE; // SSP $00FFFE00
        rom[4] = 0; rom[5] = 0; rom[6] = 0x02; rom[7] = 0x00; // PC $200
        System.Text.Encoding.ASCII.GetBytes("SEGA MEGA DRIVE ").CopyTo(rom, 0x100);
        rom[0x200] = 0x60; rom[0x201] = 0xFE; // bra *
        List<StrictWarning> Md(bool linked)
        {
            var md = new Md();
            md.Load(rom, "strict.bin");
            foreach (ushort r in new ushort[] { 0x8144, 0x8C81, 0x8578, 0x8F02 }) md.Vdp.WriteControl(r, 0); // display on, H40, table $F000
            md.Vdp.WriteControl(0x7000, 0); md.Vdp.WriteControl(0x0003, 0); // VRAM write at $F000
            for (int n = 0; n < 21; n++)
            {
                _ = md.Vdp.WriteData(0x80 + 100, 0);
                _ = md.Vdp.WriteData((ushort)(linked && n < 20 ? n + 1 : 0), 0); // 8x8, link
                _ = md.Vdp.WriteData(0, 0);
                _ = md.Vdp.WriteData((ushort)(0x80 + 10 * n), 0);
            }
            return Watch(md, md, 1, md.RunFrame);
        }
        var alone = Md(false);
        var chain = Md(true);
        Check(!alone.Any(x => x.Kind == StrictKind.SpriteLimit) && chain.Any(x => x.Kind == StrictKind.SpriteLimit && x.Info),
            $"strict (Mega Drive): only the sprites of the link list count:\n  {Show(alone)}\n  {Show(chain)}");

        // the Master System (mode 4, the table ends at Y = $D0) and the SG-1000 (TMS9918A modes: four sprites a line)
        List<StrictWarning> Sms(SmsModel model, byte reg0, byte reg5, int sprites, int stride)
        {
            var sms = new Sms();
            sms.Load(new byte[0x8000], model, "strict.sms");
            void Reg(int r, byte v) { sms.Vdp.WriteControl(v); sms.Vdp.WriteControl((byte)(0x80 | r)); }
            Reg(0, reg0); Reg(1, 0x40); Reg(5, reg5);
            sms.Vdp.WriteControl(0x00); sms.Vdp.WriteControl(0x7F); // VRAM write at $3F00
            for (int n = 0; n < 64; n++)
                for (int b = 0; b < stride; b++) sms.Vdp.WriteData(b == 0 ? (byte)(n < sprites ? 100 : n == sprites ? 0xD0 : 0) : (byte)0);
            return Watch(sms, sms, 1, () => { });
        }
        var ended = Sms(SmsModel.MasterSystem, 0x04, 0xFF, 0, 1); // sprite 0 ends the table: the 63 after it at Y = 0 are not looked at
        var nine = Sms(SmsModel.MasterSystem, 0x04, 0xFF, 9, 1);
        Check(!ended.Any(x => x.Kind == StrictKind.SpriteLimit) && nine.Any(x => x.Kind == StrictKind.SpriteLimit && x.Address == 101),
            $"strict (Master System): sprites after the table's end (Y = $D0) do not count:\n  {Show(ended)}\n  {Show(nine)}");
        var five = Sms(SmsModel.Sg1000, 0x00, 0x7E, 5, 4);
        Check(five.Any(x => x.Kind == StrictKind.SpriteLimit && x.Text.Contains("draws 4", StringComparison.Ordinal)),
            $"strict (SG-1000): five sprites on a line are over the TMS9918A's four:\n  {Show(five)}");
    }

    // ------------------------------------------------------------------ Game Boy Advance

    static void StrictGba()
    {
        var rom = GbaTest.SyntheticRom();
        uint[] code =
        [
            0xE3A00301, // mov r0, #0x04000000
            0xE28000D4, // add r0, r0, #0xD4 (DMA3SAD)
            0xE3A01302, // mov r1, #0x08000000
            0xE5801000, // str r1, [r0]
            0xE3A02402, // mov r2, #0x02000000
            0xE5802004, // str r2, [r0, #4]
            0xE3A03321, // mov r3, #0x84000000 (enabled, 32-bit, at once)
            0xE3833010, // orr r3, r3, #16 (words)
            0xE5803008, // str r3, [r0, #8]: the DMA fills 02000000-0200003F
            0xE5924020, // ldr r4, [r2, #0x20]: written by the DMA
            0xE5925100, // ldr r5, [r2, #0x100]: nothing wrote it
            0xEF020000, // swi 2 (Halt): the built-in BIOS's trap is no undefined opcode of the game
            0xEAFFFFFE, // b .
        ];
        for (int i = 0; i < code.Length; i++) BitConverter.GetBytes(code[i]).CopyTo(rom, 0xC0 + i * 4);
        var g = new Gba { RtcStartTime = 1700000000 };
        g.Apu.DiscardOutput = true;
        g.Load(rom);
        var w = Watch(g, g, 4, g.RunFrame);
        bool Uninit(long a) => w.Any(x => x.Kind == StrictKind.UninitialisedRead && x.Address == a);
        Check(!Uninit(0x02000020) && Uninit(0x02000100), $"strict (GBA): work RAM written by a DMA is written; RAM nothing wrote is warned:\n  {Show(w)}");
        Check(!w.Any(x => x.Kind == StrictKind.IllegalOpcode), $"strict (GBA): the built-in BIOS's traps are not undefined opcodes:\n  {Show(w)}");
    }
}
