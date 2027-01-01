using System.Buffers.Binary;

namespace Ps1Core;

/// <summary>
/// The PlayStation board: 2 MB of RAM (mirrored over the first 8 MB), the 1 KB scratchpad, the 512 KB BIOS ROM, the I/O
/// ports and the chips on them, the interrupt controller (I_STAT / I_MASK, edge-set), and the event scheduler that drives
/// the chips from the CPU's clock (33.8688 MHz). The CPU runs until the next event; an event (a scanline, a timer reaching
/// its target, a CD-ROM response, a pad byte) runs and schedules its next time.
/// <para>Sources: psx-spx "Memory Map", "I/O Map", "Interrupts", "Memory Control". docs/cleanroom/PS1.md.</para>
/// </summary>
public sealed partial class Psx
{
    public const int RamSize = 0x200000, BiosSize = 0x80000, ScratchSize = 0x400;
    /// <summary>The CPU clock (44100 Hz x 768).</summary>
    public const int CpuClock = 33868800;

    public readonly byte[] Ram = new byte[RamSize];
    public readonly byte[] Scratch = new byte[ScratchSize];
    /// <summary>The BIOS ROM (not part of the state: it is the user's file).</summary>
    [NonState] public readonly byte[] Bios = new byte[BiosSize];

    /// <summary>CPU cycles since power on.</summary>
    public long Cycles;
    /// <summary>Set by a debugger hook to leave the CPU loop.</summary>
    [NonState] public bool StopCpu;

    public uint IStat, IMask;
    public readonly uint[] MemControl = new uint[9];
    public uint RamSizeReg = 0x00000B88, CacheControl;
    /// <summary>The last value written to the POST display (1F802041h), for the boot check.</summary>
    public byte Post;

    public R3000A Cpu { get; }
    public Dma Dma { get; }
    public Timers Timers { get; }
    public Gpu Gpu { get; }
    public CdRom Cd { get; }
    public Spu Spu { get; }
    public Mdec Mdec { get; }
    public Sio Sio { get; }

    // ------------------------------------------------------------------ scheduler

    public const int EvGpu = 0, EvTimers = 1, EvCd = 2, EvSio = 3, EvDma = 4, EvMdec = 5, EvGun = 6, EvCount = 7;
    /// <summary>When each event is due (long.MaxValue: not scheduled).</summary>
    public readonly long[] EventAt = new long[EvCount];
    /// <summary>The earliest of <see cref="EventAt"/>: the CPU runs until then.</summary>
    public long NextEvent = long.MaxValue;
    /// <summary>The time the running event was due (the CPU passes it by up to an instruction): periodic events count from it, so
    /// their period does not drift.</summary>
    [NonState] public long EventTime;
    /// <summary>The GPU finished a frame (the start of vertical blanking).</summary>
    public bool FrameDone;

    /// <summary>The TTY output of the BIOS's putchar (the boot check and the probe read it); null when unused.</summary>
    [NonState] public global::System.Text.StringBuilder? Tty;

    public Psx()
    {
        Cpu = new R3000A(this);
        Dma = new Dma(this);
        Timers = new Timers(this);
        Gpu = new Gpu(this);
        Cd = new CdRom(this);
        Spu = new Spu(this);
        Mdec = new Mdec(this);
        Sio = new Sio(this);
        Kernel = new Ps1Kernel(this);
        Array.Fill(EventAt, long.MaxValue);
    }

    /// <summary>Copies the BIOS image in (512 KB; a smaller image is mirrored, as the ROM socket would).</summary>
    public void SetBios(ReadOnlySpan<byte> image)
    {
        if (image.Length == 0) throw new ArgumentException("Empty BIOS image", nameof(image));
        for (int o = 0; o < BiosSize; o += image.Length) image[..Math.Min(image.Length, BiosSize - o)].CopyTo(Bios.AsSpan(o));
        Cpu.InvalidateDecode();
    }

    /// <summary>The power-on state: RAM cleared, every chip reset, the CPU at the reset vector.</summary>
    public void PowerOn()
    {
        Array.Clear(Ram);
        Array.Clear(Scratch);
        Cycles = 0;
        IStat = IMask = 0;
        Array.Clear(MemControl);
        RamSizeReg = 0x00000B88;
        CacheControl = 0;
        Post = 0;
        Array.Fill(EventAt, long.MaxValue);
        NextEvent = long.MaxValue;
        Cpu.Reset();
        Dma.Reset();
        Timers.Reset();
        Gpu.Reset();
        Cd.Reset();
        Spu.Reset();
        Mdec.Reset();
        Sio.Reset();
        Kernel.Reset();
        Timers.InVblank = Gpu.InVblank;
        Pgxp?.Clear();
    }

    /// <summary>Schedules event <paramref name="ev"/> at <paramref name="at"/> (long.MaxValue cancels it).</summary>
    public void Schedule(int ev, long at)
    {
        EventAt[ev] = at;
        long n = long.MaxValue;
        foreach (long t in EventAt) if (t < n) n = t;
        NextEvent = n;
    }

    /// <summary>Runs until the GPU ends a frame. Returns false when a debugger hook stopped the CPU first.</summary>
    public bool RunFrame()
    {
        FrameDone = false;
        StopCpu = false;
        while (!FrameDone)
        {
            Cpu.Run(NextEvent);
            if (StopCpu) return false;
            RunEvents();
        }
        Spu.CatchUp();
        return true;
    }

    /// <summary>Runs every event that is due.</summary>
    public void RunEvents()
    {
        for (int ev = 0; ev < EvCount; ev++)
        {
            if (EventAt[ev] > Cycles) continue;
            EventTime = EventAt[ev];
            EventAt[ev] = long.MaxValue;
            switch (ev)
            {
                case EvGpu: Gpu.LineEvent(); Sio.LineStarted(); break;
                case EvTimers: Timers.Event(); break;
                case EvCd: Cd.Event(); break;
                case EvSio: Sio.Event(); break;
                case EvDma: Dma.Event(); break;
                case EvMdec: Mdec.Event(); break;
                case EvGun: Sio.GunEvent(); break; // a Justifier's IRQ10 (Sio.Devices.cs)
            }
        }
        long n = long.MaxValue;
        foreach (long t in EventAt) if (t < n) n = t;
        NextEvent = n;
    }

    // ------------------------------------------------------------------ interrupts

    public const int IrqVblank = 0, IrqGpu = 1, IrqCd = 2, IrqDma = 3, IrqTimer0 = 4, IrqTimer1 = 5, IrqTimer2 = 6, IrqSio = 7, IrqSpu = 9;

    /// <summary>Raises interrupt <paramref name="n"/> (I_STAT bits are set by a rising edge of their source).</summary>
    public void Irq(int n)
    {
        IStat |= 1u << n;
        UpdateIrq();
    }

    void UpdateIrq() => Cpu.SetInterruptLine((IStat & IMask & 0x7FF) != 0);

    /// <summary>Called when the CPU takes an exception: the BIOS's TTY (putchar through the A / B function tables) is caught
    /// here without changing the BIOS (the probe and the boot check print it).</summary>
    internal void ExceptionTaken(int code) { _ = code; }

    /// <summary>True while <see cref="Tty"/> or <see cref="ShellHook"/> is set: the CPU calls <see cref="Watch"/> per instruction.</summary>
    [NonState] public bool WatchPc;
    /// <summary>Called when the BIOS jumps to the shell (80030000h) with the CPU there; used to start a program in place of
    /// the shell (fast boot, test programs). Returns true when it changed the CPU's registers.</summary>
    [NonState] public Func<bool>? ShellHook;

    /// <summary>Turns the per-instruction watch on or off after <see cref="Tty"/> or <see cref="ShellHook"/> changed.</summary>
    public void UpdateWatch() => WatchPc = Tty != null || ShellHook != null;

    /// <summary>The BIOS's putchar calls (A(3Ch) and B(3Dh)) go to <see cref="Tty"/>; the jump to the shell goes to
    /// <see cref="ShellHook"/>.</summary>
    internal bool Watch(uint pc)
    {
        if (Tty != null)
        {
            uint fn = Cpu.R[9];
            if ((pc == 0xA0 && fn == 0x3C) || (pc == 0xB0 && fn == 0x3D)) Tty.Append((char)(Cpu.R[4] & 0xFF));
        }
        return pc == 0x80030000 && ShellHook != null && ShellHook();
    }

    // ------------------------------------------------------------------ bus (physical addresses; RAM, scratchpad and BIOS
    // fetches are handled in the CPU)

    /// <summary>Reads a word at a physical address with its wait states.</summary>
    public uint Read32(uint p)
    {
        if (p < 0x00800000) { Cycles += 4; return BinaryPrimitives.ReadUInt32LittleEndian(Ram.AsSpan((int)(p & 0x1FFFFC))); }
        if ((p & 0xFFF80000) == 0x1FC00000) { Cycles += 22; return BinaryPrimitives.ReadUInt32LittleEndian(Bios.AsSpan((int)(p & 0x7FFFC))); }
        if ((p & 0xFFFFF000) == 0x1F801000) { Cycles += 2; return IoRead(p & ~3u, 4); }
        if (p == 0xFFFE0130) return CacheControl;
        if ((p & 0xFFFFFC00) == 0x1F800000) return BinaryPrimitives.ReadUInt32LittleEndian(Scratch.AsSpan((int)(p & 0x3FC)));
        Cycles += 6;
        return 0xFFFFFFFF; // no expansion hardware: the bus floats high
    }

    public uint Read16(uint p)
    {
        if (p < 0x00800000) { Cycles += 4; return BinaryPrimitives.ReadUInt16LittleEndian(Ram.AsSpan((int)(p & 0x1FFFFE))); }
        if ((p & 0xFFF80000) == 0x1FC00000) { Cycles += 12; return BinaryPrimitives.ReadUInt16LittleEndian(Bios.AsSpan((int)(p & 0x7FFFE))); }
        if ((p & 0xFFFFF000) == 0x1F801000) { Cycles += 2; return IoRead(p & ~1u, 2); }
        if ((p & 0xFFFFFC00) == 0x1F800000) return BinaryPrimitives.ReadUInt16LittleEndian(Scratch.AsSpan((int)(p & 0x3FE)));
        Cycles += 6;
        return 0xFFFF;
    }

    public uint Read8(uint p)
    {
        if (p < 0x00800000) { Cycles += 4; return Ram[p & 0x1FFFFF]; }
        if ((p & 0xFFF80000) == 0x1FC00000) { Cycles += 6; return Bios[p & 0x7FFFF]; }
        if ((p & 0xFFFFF000) == 0x1F801000) { Cycles += 2; return IoRead(p, 1); }
        if ((p & 0xFFFFFC00) == 0x1F800000) return Scratch[p & 0x3FF];
        Cycles += 6;
        return 0xFF;
    }

    /// <summary>A word as the debugger and SWL / SWR see it, without side effects (I/O reads give 0).</summary>
    public uint Peek32(uint p)
    {
        if (p < 0x00800000) return BinaryPrimitives.ReadUInt32LittleEndian(Ram.AsSpan((int)(p & 0x1FFFFC)));
        if ((p & 0xFFF80000) == 0x1FC00000) return BinaryPrimitives.ReadUInt32LittleEndian(Bios.AsSpan((int)(p & 0x7FFFC)));
        if ((p & 0xFFFFFC00) == 0x1F800000) return BinaryPrimitives.ReadUInt32LittleEndian(Scratch.AsSpan((int)(p & 0x3FC)));
        return 0;
    }

    /// <summary>A byte for the debugger's bus view (CPU addresses; I/O reads give 0, nothing is touched).</summary>
    public byte Peek8(uint a)
    {
        uint p = R3000A.Physical(a);
        return (byte)(Peek32(p & ~3u) >> (int)((p & 3) * 8));
    }

    /// <summary>A byte from the debugger into RAM or the scratchpad (other addresses are left alone).</summary>
    public void Poke8(uint a, byte v)
    {
        uint p = R3000A.Physical(a);
        if (p < 0x00800000) { Ram[p & 0x1FFFFF] = v; Cpu.RamWritten(p & 0x1FFFFF); }
        else if ((p & 0xFFFFFC00) == 0x1F800000) Scratch[p & 0x3FF] = v;
    }

    /// <summary>After a state load: decoded instructions are dropped and the next event is found again.</summary>
    public void AfterStateLoad()
    {
        Cpu.InvalidateDecode();
        long n = long.MaxValue;
        foreach (long t in EventAt) if (t < n) n = t;
        NextEvent = n;
        Cpu.SetInterruptLine((IStat & IMask & 0x7FF) != 0);
        Pgxp?.Clear(); // the tags are not in states: the next frame's vertices are tracked again
        Gpu.AfterStateLoad(Cycles);
    }

    public void Write32(uint p, uint v)
    {
        if (p < 0x00800000) { WriteRam32(p & 0x1FFFFC, v); return; }
        if ((p & 0xFFFFF000) == 0x1F801000) { IoWrite(p & ~3u, v, 4); return; }
        if (p == 0xFFFE0130) { CacheControl = v; return; }
        if ((p & 0xFFFFFC00) == 0x1F800000) { BinaryPrimitives.WriteUInt32LittleEndian(Scratch.AsSpan((int)(p & 0x3FC)), v); return; }
        if ((p & 0xFFFFE000) == 0x1F802000) ExpansionWrite(p, v);
    }

    public void Write16(uint p, uint v)
    {
        if (p < 0x00800000) { uint o = p & 0x1FFFFE; BinaryPrimitives.WriteUInt16LittleEndian(Ram.AsSpan((int)o), (ushort)v); Cpu.RamWritten(o); return; }
        if ((p & 0xFFFFF000) == 0x1F801000) { IoWrite(p & ~1u, v, 2); return; }
        if ((p & 0xFFFFFC00) == 0x1F800000) { BinaryPrimitives.WriteUInt16LittleEndian(Scratch.AsSpan((int)(p & 0x3FE)), (ushort)v); return; }
        if ((p & 0xFFFFE000) == 0x1F802000) ExpansionWrite(p, v);
    }

    public void Write8(uint p, uint v)
    {
        if (p < 0x00800000) { uint o = p & 0x1FFFFF; Ram[o] = (byte)v; Cpu.RamWritten(o); return; }
        if ((p & 0xFFFFF000) == 0x1F801000) { IoWrite(p, v, 1); return; }
        if ((p & 0xFFFFFC00) == 0x1F800000) { Scratch[p & 0x3FF] = (byte)v; return; }
        if ((p & 0xFFFFE000) == 0x1F802000) ExpansionWrite(p, v);
    }

    void ExpansionWrite(uint p, uint v)
    {
        if (p == 0x1F802041) Post = (byte)v; // the boot progress display (POST)
    }

    /// <summary>A word of RAM written by the bus or DMA (its decoded instruction is dropped).</summary>
    internal void WriteRam32(uint offset, uint v)
    {
        offset &= 0x1FFFFC;
        BinaryPrimitives.WriteUInt32LittleEndian(Ram.AsSpan((int)offset), v);
        Cpu.RamWritten(offset);
    }

    internal uint ReadRam32(uint offset) => BinaryPrimitives.ReadUInt32LittleEndian(Ram.AsSpan((int)(offset & 0x1FFFFC)));

    // ------------------------------------------------------------------ I/O ports

    /// <summary>Reads an I/O port (<paramref name="size"/> 1, 2 or 4 bytes at an address aligned to it).</summary>
    uint IoRead(uint p, int size)
    {
        if (IoTrace == null) return IoReadPort(p, size);
        uint r = IoReadPort(p, size);
        IoTrace(p, r, size, false);
        return r;
    }

    uint IoReadPort(uint p, int size)
    {
        uint o = p & 0xFFF;
        if (o < 0x040)
        {
            uint w = o < 0x024 ? MemControl[o >> 2] : 0;
            return Narrow(w, o, size);
        }
        if (o < 0x050) return Sio.Read(o, size);
        if (o < 0x060) return o == 0x054 ? 0x805u : 0; // no serial port: transmit ready
        if (o < 0x070) return Narrow(RamSizeReg, o, size);
        if (o < 0x080)
        {
            uint w = o < 0x074 ? IStat : o < 0x078 ? IMask : 0;
            return Narrow(w, o, size);
        }
        if (o < 0x100) return Narrow(Dma.Read(o & ~3u), o, size);
        if (o < 0x130) return Narrow(Timers.Read(o & ~3u), o, size);
        if (o >= 0x800 && o < 0x804)
        {
            uint v = Cd.Read((int)(o & 3));
            if (size >= 2) v |= Cd.Read((int)((o + 1) & 3)) << 8; // wider reads see the neighbouring ports (unverified)
            if (size == 4) v |= Cd.Read((int)((o + 2) & 3)) << 16 | Cd.Read((int)((o + 3) & 3)) << 24;
            return v;
        }
        if (o >= 0x810 && o < 0x818) return Narrow(o < 0x814 ? Gpu.ReadData() : Gpu.Status, o, size);
        if (o >= 0x820 && o < 0x828) return Narrow(o < 0x824 ? Mdec.ReadData() : Mdec.Status, o, size);
        if (o >= 0xC00)
        {
            uint v = Spu.Read(o & ~1u);
            if (size == 4) v |= Spu.Read((o & ~1u) + 2) << 16;
            else if (size == 1 && (o & 1) != 0) v >>= 8;
            return size == 1 ? v & 0xFF : v;
        }
        return 0;
    }

    static uint Narrow(uint w, uint o, int size) => size switch
    {
        4 => w,
        2 => (w >> (int)((o & 2) * 8)) & 0xFFFF,
        _ => (w >> (int)((o & 3) * 8)) & 0xFF,
    };

    /// <summary>Sees every I/O port access (address, value, size, write) for the probes; null in normal running.</summary>
    [NonState] public Action<uint, uint, int, bool>? IoTrace;

    /// <summary>Writes an I/O port. An 8- or 16-bit store puts the whole register on the bus (psx-spx), so 32-bit ports take
    /// <paramref name="v"/> as it is.</summary>
    void IoWrite(uint p, uint v, int size)
    {
        IoTrace?.Invoke(p, v, size, true);
        uint o = p & 0xFFF;
        // the 32-bit ports take an 8- or 16-bit store as the whole register shifted to the address's lane (psx-spx,
        // "Unpredictable Things", I/O write datasize: "(w32)"); a DMA channel's length register takes the lanes as written.
        // DICR (F4h) is not a length register: a byte store to its enable byte (F6h) writes zero to the flag bits, so the
        // flags that are pending stay pending (merging the lane with the register acknowledged them: Tail Concerto's movie
        // player sets and clears the enable bits this way and lost the MDEC-out interrupt)
        bool lengthRegister = o >= 0x080 && o < 0x0F0 && (o & 0xC) == 0x4;
        if (size == 1 && o >= 0x040 && o < 0x060 && (o & 1) != 0)
        {
            // the serial ports are "(w16)": a byte store to an odd address is the register shifted into the halfword
            v <<= 8;
            o &= ~1u;
            size = 2;
        }
        else if (size < 4 && ((o < 0x080 && (o < 0x040 || o >= 0x060)) || (o >= 0x080 && o < 0x100 && !lengthRegister) || (o >= 0x100 && o < 0x130)))
        {
            v <<= (int)((o & 3) * 8);
            o &= ~3u;
            size = 4;
        }
        else if (size < 4 && lengthRegister)
        {
            int sh = (int)((o & 3) * 8);
            uint lane = (size == 1 ? 0xFFu : 0xFFFFu) << sh;
            o &= ~3u;
            v = (Dma.Read(o) & ~lane) | ((v << sh) & lane);
            size = 4;
        }
        if (o < 0x040)
        {
            if (o < 0x024) MemControl[o >> 2] = v;
            return;
        }
        if (o < 0x050) { Sio.Write(o, v, size); return; }
        if (o < 0x060) return;
        if (o < 0x070) { RamSizeReg = v; return; }
        if (o < 0x080)
        {
            if (o < 0x074) IStat &= v;
            else if (o < 0x078) IMask = v & 0x7FF;
            UpdateIrq();
            return;
        }
        if (o < 0x100) { Dma.Write(o & ~3u, v); return; }
        if (o < 0x130) { Timers.Write(o & ~3u, v); return; }
        if (o >= 0x800 && o < 0x804) { Cd.Write((int)(o & 3), (byte)v); return; }
        if (o >= 0x810 && o < 0x818)
        {
            if (o < 0x814) Gpu.WriteGp0(v);
            else Gpu.WriteGp1(v);
            return;
        }
        if (o >= 0x820 && o < 0x828)
        {
            if (o < 0x824) Mdec.WriteCommand(v);
            else Mdec.WriteControl(v);
            return;
        }
        if (o >= 0xC00)
        {
            if (size == 4) { Spu.Write(o, (ushort)v); Spu.Write(o + 2, (ushort)(v >> 16)); }
            else if (size == 2 || (o & 1) == 0) Spu.Write(o & ~1u, (ushort)v); // an 8-bit write to an odd port is ignored
        }
    }
}
