using System.Text;
using MdCore;
using NesCore;
using NesCore.Inspect.Cpu;
using NesCore.Inspect.Strict;

// Strict-hardware mode on crafted programs: each warning the program is written to cause, and none on a clean one.
static partial class IdeDebugTest
{
    static List<StrictWarning> NesStrict(string source, int frames)
    {
        var (ines, _) = NesProgram(source);
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, ines, source + ".nes"));
        var d = new Debugger(nes);
        nes.AttachDebugger(d);
        var log = new StrictLog();
        var m = new StrictMonitor(((IStrictHardware)nes).CreateStrictRules(), [d.DebugCpu], log);
        d.Observer = m;
        for (int i = 0; i < frames; i++) { nes.RunFrame(); m.EndFrame(); }
        d.Observer = null;
        return log.Since(0);
    }

    static void Strict()
    {
        var (_, labels) = NesProgram("strict.s");
        var w = NesStrict("strict.s", 30);
        bool Has(StrictKind k, long address) => w.Any(x => x.Kind == k && x.Address == address);
        string all = string.Join("\n  ", w.Select(x => x.ToString()));
        Check(Has(StrictKind.UninitialisedRead, 0x11), "strict (NES): a read of RAM nothing wrote ($11)");
        Check(Has(StrictKind.RomWrite, 0x8000), "strict (NES): a write to ROM on NROM ($8000)");
        Check(Has(StrictKind.OpenBusRead, 0x2000), "strict (NES): a read of a write-only PPU register ($2000)");
        Check(w.Any(x => x.Kind == StrictKind.IllegalOpcode && x.Pc == labels["bad"]), $"strict (NES): the unofficial opcode $1A at ${labels["bad"]:X4}");
        Check(Has(StrictKind.VideoWriteWhileDrawing, 0x2007), "strict (NES): a $2007 write while the PPU draws");
        // the sprites are shown with OAM never written: at power-on every sprite sits on the same line (our OAM starts zeroed; a
        // real console's holds whatever it powers up with), so that is a sixth warning, and a fair one
        Check(w.Any(x => x.Kind == StrictKind.SpriteLimit && x.Pc == -1), "strict (NES): more than 8 sprites on a line, with sprites shown");
        Check(w.Count == 6 && w.First(x => x.Kind == StrictKind.VideoWriteWhileDrawing).Count > 100, $"strict (NES): one warning each, repeats counted, not listed again ({w.Count}):\n  {all}");
        var clean = NesStrict("ide.s", 10);
        Check(clean.Count == 1 && clean[0].Kind == StrictKind.UninitialisedRead && clean[0].Address == 0x11,
            $"strict (NES): the debugging program gets only its read of $11 (inc of RAM nothing wrote): not JSR's and RTS's dummy stack reads, no sprites with rendering off ({string.Join("; ", clean)})");

        // the Mega Drive: an odd word write, the Z80's RAM without its bus, a write to ROM
        const uint Entry = 0x200;
        var a = new Asm68k(Entry);
        a.Label("entry").Moveq(1, 1)
         .Move('w', Asm68k.Ea.Imm(0x100), Asm68k.Ea.AbsL(0xA11200)) // the Z80 out of reset
         .Label("z80").Move('b', Asm68k.Ea.D(1), Asm68k.Ea.AbsL(0xA00000))
         .Label("rom").Move('w', Asm68k.Ea.D(1), Asm68k.Ea.AbsL(0x000400))
         .Label("odd").Move('w', Asm68k.Ea.D(1), Asm68k.Ea.AbsL(0xFF0011))
         .Label("loop").B("ra", "loop");
        var code = a.Build();
        var rom = new byte[0x10000];
        void L(int at, uint v) { rom[at] = (byte)(v >> 24); rom[at + 1] = (byte)(v >> 16); rom[at + 2] = (byte)(v >> 8); rom[at + 3] = (byte)v; }
        L(0, 0x00FFFE00);
        for (int v = 1; v < 64; v++) L(v * 4, Entry);
        Encoding.ASCII.GetBytes("SEGA MEGA DRIVE ").CopyTo(rom, 0x100);
        code.CopyTo(rom, (int)Entry);
        var md = new Md();
        md.Load(rom, "strict.bin");
        var session = new CpuDebugSession(md, null);
        var log = new StrictLog();
        var mon = new StrictMonitor(((IStrictHardware)md).CreateStrictRules(), [.. session.Hooks.Select(h => h.Cpu)], log);
        session.Observer = mon;
        for (int i = 0; i < 5; i++) { md.RunFrame(); mon.EndFrame(); }
        session.Release();
        var mw = log.Since(0);
        bool MdHas(StrictKind k, long address, uint pc) => mw.Any(x => x.Kind == k && x.Address == address && x.Pc == pc);
        string mdAll = string.Join("\n  ", mw.Select(x => x.ToString()));
        Check(MdHas(StrictKind.MapperMisuse, 0xA00000, a.AddressOf("z80")), "strict (MD): the Z80's RAM without its bus");
        Check(MdHas(StrictKind.RomWrite, 0x400, a.AddressOf("rom")), "strict (MD): a write to ROM");
        Check(MdHas(StrictKind.Misaligned, 0xFF0011, a.AddressOf("odd")), $"strict (MD): a word write at an odd address (an address error):\n  {mdAll}");
        StrictRules(); // IdeDebugTest.StrictRules.cs
    }
}
