using NesCore;
using NesCore.Mappers;

// A console to call one BIOS routine on and look at what it did: the black box both BIOSes are compared through.
static partial class FdsBiosTest
{
    /// <summary>What a call left behind.</summary>
    sealed class Outcome
    {
        public byte A, X, Y, P;
        public long Cycles;
        public bool TimedOut;
        public byte[] Ram = [];
        public byte[] PrgRam = [];
        public byte[] Vram = [];          // $0000-$2FFF and the palette
        public byte[] Oam = [];
        public byte PpuCtrl, PpuMask;
        public List<string> Io = new();   // register traffic
        public byte[] Disk = [];          // compact image of every side
    }

    sealed class IoLog(Nes nes) : IBusHooks
    {
        public bool WantsAccess => true;
        public bool[]? ExecMask => null;
        public readonly List<string> Io = new();
        public bool DiskToo;
        public bool Timed;      // disk accesses carry the cycle count since the call
        public long Start;
        public byte OnAccess(ushort addr, byte value, bool write)
        {
            bool ppu = addr is >= 0x2000 and < 0x4000, pads = addr is 0x4016 or 0x4017, dma = addr == 0x4014;
            bool disk = addr is >= 0x4020 and <= 0x4033;
            if (ppu || pads || dma || (disk && DiskToo))
            {
                ushort a = ppu ? (ushort)(0x2000 | (addr & 7)) : addr;
                if (Io.Count < 20000) Io.Add($"{(write ? 'W' : 'R')}{a:X4}={value:X2}" + (disk && Timed ? $"@{nes.CycleCount - Start}" : ""));
            }
            return value;
        }
        public void OnExec(ushort pc) { }
    }

    /// <summary>A console with a BIOS and a disk, settled into an idle loop in PRG RAM, ready for calls.</summary>
    sealed class Rig
    {
        public readonly Nes Nes;
        public readonly FdsMapper Fds;
        const ushort Stub = 0x6000, Idle = 0x6FF0;
        public bool Timed;     // log disk register accesses with their cycle

        public Rig(byte[] bios, byte[][] sides)
        {
            Nes = new Nes();
            Nes.LoadCartridge(Cartridge.FromFds(Nes, FdsDisk.Join(sides, true), bios));
            Fds = (FdsMapper)Nes.Mapper;
            Poke(Idle, 0x4C, Idle & 0xFF, Idle >> 8);   // JMP Idle
            Nes.Cpu.PC = Idle;
            Nes.Cpu.P |= 0x04;
            // the state a BIOS reset leaves (documented power-on values): disk I/O on, drive control $2E, mirrors and selects
            Nes.CpuWrite(0x4023, 0x00); Nes.CpuWrite(0x4023, 0x83); Nes.CpuWrite(0x4025, 0x2E); Nes.CpuWrite(0x4026, 0xFF);
            Nes.CpuWrite(0x4010, 0x00); Nes.CpuWrite(0x4017, 0xC0); Nes.CpuWrite(0x4015, 0x0F);
            Poke(0xF9, 0xFF, 0x2E, 0x00, 0x00, 0x00, 0x06, 0x10);
            Poke(0x100, 0xC0, 0x80);
            for (int i = 0; i < 4; i++) Nes.RunFrame();    // past the PPU warm-up
        }

        public void Poke(int addr, params int[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++) Nes.Poke((ushort)(addr + i), (byte)bytes[i]);
        }

        public void PokeBytes(int addr, byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++) Nes.Poke((ushort)(addr + i), bytes[i]);
        }

        public void Vram(int addr, byte v)
        {
            var p = Nes.Ppu;
            if (addr < 0x2000) Nes.Mapper.ChrWrite((ushort)addr, v);
            else { Nes.CpuWrite(0x2006, (byte)(addr >> 8)); Nes.CpuWrite(0x2006, (byte)addr); Nes.CpuWrite(0x2007, v); }
            _ = p;
        }

        /// <summary>JSR <paramref name="target"/> with the inline bytes after it, from PRG RAM, until it comes back.</summary>
        public Outcome Call(int target, byte a = 0, byte x = 0, byte y = 0, byte[]? inline = null, long maxCycles = 40_000_000,
            bool irqOk = false, bool diskIo = false, byte? p = null)
        {
            inline ??= [];
            var code = new List<byte> { 0x20, (byte)target, (byte)(target >> 8) };
            code.AddRange(inline);
            int done = Stub + code.Count;
            code.AddRange([0x4C, (byte)done, (byte)(done >> 8)]);
            PokeBytes(Stub, code.ToArray());
            var cpu = Nes.Cpu;
            cpu.A = a; cpu.X = x; cpu.Y = y; cpu.PC = Stub; cpu.SP = 0xFF;
            cpu.P = p ?? (byte)(irqOk ? 0x20 : 0x24);
            var log = new IoLog(Nes) { DiskToo = diskIo, Timed = Timed, Start = Nes.CycleCount };
            Nes.Hooks = log;
            long start = Nes.CycleCount;
            var o = new Outcome();
            while (cpu.PC != done)
            {
                cpu.Step();
                if (Nes.CycleCount - start > maxCycles) { o.TimedOut = true; break; }
            }
            Nes.Hooks = null;
            o.Cycles = Nes.CycleCount - start;
            o.A = cpu.A; o.X = cpu.X; o.Y = cpu.Y; o.P = cpu.P;
            o.Ram = Nes.Ram.ToArray();
            o.PrgRam = Nes.Mapper.SaveRam.ToArray();
            o.Vram = new byte[0x3020];
            for (int i = 0; i < 0x2000; i++) o.Vram[i] = Nes.Mapper.PpuPeek((ushort)i);
            for (int i = 0x2000; i < 0x3000; i++) o.Vram[i] = Nes.Ppu.PeekVram((ushort)i);
            for (int i = 0; i < 0x20; i++) o.Vram[0x3000 + i] = Nes.Ppu.PeekVram((ushort)(0x3F00 + i));
            o.Oam = Nes.Ppu.Oam.ToArray();
            o.PpuCtrl = Nes.Ppu.Ctrl; o.PpuMask = Nes.Ppu.Mask;
            o.Io = log.Io;
            o.Disk = Fds.ExportImage();
            return o;
        }
    }

    /// <summary>Differences between two outcomes, as text (empty when the same). <paramref name="ignoreZp"/> lists zero-page bytes
    /// the call is documented to use as scratch.</summary>
    static List<string> Differences(Outcome s, Outcome o, string regs, IEnumerable<int>? ignoreZp = null, bool io = true, bool cycles = false)
    {
        var d = new List<string>();
        var skip = new HashSet<int>(ignoreZp ?? []);
        if (s.TimedOut != o.TimedOut) d.Add($"timeout original={s.TimedOut} ours={o.TimedOut}");
        foreach (char r in regs)
        {
            (int sv, int ov) = r switch { 'A' => (s.A, o.A), 'X' => (s.X, o.X), 'Y' => (s.Y, o.Y), 'C' => (s.P & 1, o.P & 1),
                'Z' => (s.P & 2, o.P & 2), 'I' => (s.P & 4, o.P & 4), 'N' => (s.P & 0x80, o.P & 0x80), _ => (0, 0) };
            if (sv != ov) d.Add($"{r}: original {sv:X2} ours {ov:X2}");
        }
        void Mem(string name, byte[] a, byte[] b, Func<int, bool> include)
        {
            int n = 0; var first = new List<string>();
            for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
                if (a[i] != b[i] && include(i)) { if (n++ < 6) first.Add($"{i:X4}:{a[i]:X2}/{b[i]:X2}"); }
            if (n > 0) d.Add($"{name}: {n} bytes differ (original/ours) {string.Join(" ", first)}");
        }
        Mem("RAM", s.Ram, o.Ram, i => !skip.Contains(i) && (i < 0x100 || i > 0x1FF || i <= 0x103));
        Mem("PRG RAM", s.PrgRam, o.PrgRam, i => i < 0x0FF0);   // the stub's own bytes excepted
        Mem("VRAM", s.Vram, o.Vram, _ => true);
        Mem("OAM", s.Oam, o.Oam, _ => true);
        Mem("disk", s.Disk, o.Disk, _ => true);
        if (s.PpuCtrl != o.PpuCtrl) d.Add($"PPUCTRL original {s.PpuCtrl:X2} ours {o.PpuCtrl:X2}");
        if (s.PpuMask != o.PpuMask) d.Add($"PPUMASK original {s.PpuMask:X2} ours {o.PpuMask:X2}");
        if (io && !s.Io.SequenceEqual(o.Io))
        {
            int i = 0; while (i < Math.Min(s.Io.Count, o.Io.Count) && s.Io[i] == o.Io[i]) i++;
            d.Add($"register traffic differs at access {i} of {s.Io.Count}/{o.Io.Count}: original {string.Join(" ", s.Io.Skip(i).Take(6))} | ours {string.Join(" ", o.Io.Skip(i).Take(6))}");
        }
        if (cycles && s.Cycles != o.Cycles) d.Add($"cycles original {s.Cycles} ours {o.Cycles}");
        return d;
    }
}
