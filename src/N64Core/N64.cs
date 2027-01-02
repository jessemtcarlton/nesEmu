using System.Buffers.Binary;

namespace N64Core;

/// <summary>
/// The Nintendo 64 board: RDRAM (4 MB, 8 MB with the Expansion Pak), the RCP's interfaces (MI interrupts, VI video, AI
/// audio, PI cartridge DMA, SI and the PIF's joybus, RI and the RDRAM registers), the RSP and RDP, the cartridge, and the
/// event scheduler that drives the chips from the CPU's clock (93.75 MHz). The CPU runs until the next event; an event (a
/// video line, the end of a DMA, Count reaching Compare, a slice of RSP time) runs and schedules its next time.
/// <para>Sources: n64brew "Memory map", "MIPS Interface", "RDRAM Interface", "RDRAM". docs/cleanroom/N64.md.</para>
/// </summary>
public sealed partial class N64
{
    /// <summary>The largest RDRAM (with the Expansion Pak).</summary>
    public const int RdramMax = 8 << 20;
    /// <summary>The CPU clock, and the RCP's (the RSP, RDP and the interfaces run at 2/3 of the CPU).</summary>
    public const int CpuClock = 93750000, RcpClock = 62500000;

    /// <summary>RDRAM, in the console's byte order (big-endian words).</summary>
    public readonly byte[] Rdram = new byte[RdramMax];
    /// <summary>The installed RDRAM: 4 MB, or 8 MB with the Expansion Pak.</summary>
    public uint RdramSize = RdramMax;

    /// <summary>The RDRAM pages the RDP worker's commands in flight still write or read (created first: the chips hold it).</summary>
    [NonState] internal readonly RdpFence Fence = new();

    /// <summary>CPU cycles since power on.</summary>
    public long Cycles;
    /// <summary>For n64test's trace (a diagnosis): told of the SP's DMAs, status and PC writes, PI DMAs and exceptions (null:
    /// nothing is traced).</summary>
    [NonState] public Action<string>? Trace;
    /// <summary>Set by a debugger hook to leave the CPU loop.</summary>
    [NonState] public bool StopCpu;

    public Vr4300 Cpu { get; }
    public Vi Vi { get; }
    public Ai Ai { get; }
    public Pi Pi { get; }
    public Si Si { get; }
    public Pif Pif { get; }
    public Rsp Rsp { get; }
    public Rdp Rdp { get; }
    public Cartridge Cart { get; }

    // ------------------------------------------------------------------ scheduler

    public const int EvVi = 0, EvAi = 1, EvPi = 2, EvSi = 3, EvSpDma = 4, EvCompare = 5, EvRsp = 6, EvDp = 7, EvCount = 8;
    /// <summary>When each event is due (long.MaxValue: not scheduled).</summary>
    public readonly long[] EventAt = new long[EvCount];
    /// <summary>The earliest of <see cref="EventAt"/>: the CPU runs until then.</summary>
    public long NextEvent = long.MaxValue;
    /// <summary>The time the running event was due (periodic events count from it, so they do not drift).</summary>
    [NonState] public long EventTime;
    /// <summary>The VI finished a frame (its line counter wrapped).</summary>
    public bool FrameDone;

    public N64()
    {
        Cpu = new Vr4300(this);
        Vi = new Vi(this);
        Ai = new Ai(this);
        Pi = new Pi(this);
        Si = new Si(this);
        Pif = new Pif(this);
        Rsp = new Rsp(this);
        Rdp = new Rdp(this);
        Cart = new Cartridge();
        Array.Fill(EventAt, long.MaxValue);
    }

    /// <summary>The power-on state: RDRAM cleared, every chip reset, the CPU at the reset vector.</summary>
    public void PowerOn()
    {
        Rdp.WaitIdle();
        Array.Clear(Rdram);
        Cycles = 0;
        Array.Fill(EventAt, long.MaxValue);
        NextEvent = long.MaxValue;
        MiMode = 0; MiIntr = 0; MiMask = 0;
        Ipl3Running = false;
        Array.Clear(RiRegs);
        Array.Clear(RdramRegs);
        Cpu.Reset();
        Vi.Reset();
        Ai.Reset();
        Pi.Reset();
        Si.Reset();
        Pif.Reset();
        Rsp.Reset();
        Rdp.Reset();
        UpdateIrq();
        ScheduleCompare();
    }

    /// <summary>Schedules event <paramref name="ev"/> at <paramref name="at"/> (long.MaxValue cancels it).</summary>
    public void Schedule(int ev, long at)
    {
        EventAt[ev] = at;
        long n = long.MaxValue;
        foreach (long t in EventAt) if (t < n) n = t;
        NextEvent = n;
    }

    /// <summary>Count / Compare changed: the timer event moves.</summary>
    internal void ScheduleCompare() => Schedule(EvCompare, Cpu.NextCompareCycle());

    /// <summary>Runs until the VI ends a frame. Returns false when a debugger hook stopped the CPU first.</summary>
    public bool RunFrame()
    {
        FrameDone = false;
        StopCpu = false;
        long guard = Cycles + 40L * CpuClock / 60; // a VI that never wraps still ends the frame (a crashed game)
        while (!FrameDone)
        {
            long until = Math.Min(NextEvent, guard);
            // while the cartridge's IPL3 runs, the CPU is stopped often enough to see it hand over to the game (Ipl3Done)
            if (Ipl3Running) until = Math.Min(until, Cycles + 256);
            Cpu.Run(until);
            if (Ipl3Running) Ipl3Done();
            if (StopCpu) return false;
            RunEvents();
            if (Cycles >= guard && !FrameDone) { Vi.ForceFrame(); guard = Cycles + 40L * CpuClock / 60; }
        }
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
                case EvVi: Vi.LineEvent(); break;
                case EvAi: Ai.Event(); break;
                case EvPi: Pi.Event(); break;
                case EvSi: Si.Event(); break;
                case EvSpDma: Rsp.DmaEvent(); break;
                case EvCompare: Cpu.CompareReached(); ScheduleCompare(); break;
                case EvRsp: Rsp.SliceEvent(); break;
                case EvDp: Rdp.Event(); break;
            }
        }
        long n = long.MaxValue;
        foreach (long t in EventAt) if (t < n) n = t;
        NextEvent = n;
    }

    // ------------------------------------------------------------------ MI: the interrupts

    public const int IntrSp = 0, IntrSi = 1, IntrAi = 2, IntrVi = 3, IntrPi = 4, IntrDp = 5;
    public uint MiMode, MiIntr, MiMask;

    /// <summary>Raises RCP interrupt <paramref name="n"/> (MI_INTR bit).</summary>
    public void Irq(int n)
    {
        Trace?.Invoke($"interrupt {n}");
        MiIntr |= 1u << n;
        UpdateIrq();
    }

    /// <summary>Acknowledges RCP interrupt <paramref name="n"/>.</summary>
    public void ClearIrq(int n)
    {
        MiIntr &= ~(1u << n);
        UpdateIrq();
    }

    void UpdateIrq() => Cpu.SetIp(2, (MiIntr & MiMask & 0x3F) != 0);

    uint MiRead(uint o) => (o & 0xF) switch
    {
        0x0 => MiMode,
        0x4 => 0x02020102, // MI_VERSION: RSP, RDP, RAC, IO revisions of a retail RCP
        0x8 => MiIntr,
        _ => MiMask,
    };

    void MiWrite(uint o, uint v)
    {
        switch (o & 0xF)
        {
            case 0x0:
                MiMode = (MiMode & ~0x7Fu) | (v & 0x7F);
                if ((v & 0x80) != 0) MiMode &= ~0x80u;
                if ((v & 0x100) != 0) MiMode |= 0x80;
                if ((v & 0x200) != 0) MiMode &= ~0x100u;
                if ((v & 0x400) != 0) MiMode |= 0x100;
                if ((v & 0x800) != 0) ClearIrq(IntrDp);
                if ((v & 0x1000) != 0) MiMode &= ~0x200u;
                if ((v & 0x2000) != 0) MiMode |= 0x200;
                break;
            case 0xC:
                for (int i = 0; i < 6; i++)
                {
                    if ((v & (1u << (i * 2))) != 0) MiMask &= ~(1u << i);
                    if ((v & (2u << (i * 2))) != 0) MiMask |= 1u << i;
                }
                UpdateIrq();
                break;
        }
    }

    // ------------------------------------------------------------------ RI and the RDRAM registers

    /// <summary>The RI registers (mode, config, current load, select, refresh, latency, error, bank status).</summary>
    public readonly uint[] RiRegs = new uint[8];
    /// <summary>The RDRAM modules' registers as last written (one set: the modules answer alike).</summary>
    public readonly uint[] RdramRegs = new uint[16];

    uint RdramRegRead(uint o)
    {
        int r = (int)((o >> 2) & 15);
        return r switch
        {
            0 => 0xB4190010, // DeviceType: an RDRAM, 2 MB geometry (unverified value)
            9 => 0x00000500, // DeviceManufacturer (unverified value)
            3 => RdramRegs[3] ^ 0xC0C0C0C0, // Mode: the current-control bits read back inverted (n64brew "RDRAM")
            >= 10 => 0,
            _ => RdramRegs[r],
        };
    }

    // ------------------------------------------------------------------ bus (physical addresses)

    /// <summary>Reads a word at a physical address (the CPU's RDRAM fast path is in the CPU).</summary>
    public uint Read32(uint p)
    {
        if (p < RdramMax)
        {
            if (p >= RdramSize) return 0;
            Fence.BeforeRead(p);
            return BinaryPrimitives.ReadUInt32BigEndian(Rdram.AsSpan((int)(p & ~3u)));
        }
        if (p < 0x04000000)
        {
            if (p >= 0x03F00000) return RdramRegRead(p);
            return 0;
        }
        if (p < 0x04040000) return Rsp.ReadMem(p);
        if (p < 0x04100000) { Cycles += 3; return Rsp.ReadReg(p); }
        if (p < 0x04300000) { Cycles += 3; return Rdp.ReadReg(p); }
        if (p < 0x04400000) { Cycles += 3; return MiRead(p); }
        if (p < 0x04500000) { Cycles += 3; return Vi.Read(p); }
        if (p < 0x04600000) { Cycles += 3; return Ai.Read(p); }
        if (p < 0x04700000) { Cycles += 3; return Pi.Read(p); }
        if (p < 0x04800000) { Cycles += 3; return RiRegs[(p >> 2) & 7]; }
        if (p < 0x04900000) { Cycles += 3; return Si.Read(p); }
        if (p < 0x05000000) return 0;
        if (p < 0x08000000) { Cycles += 30; return 0; } // the 64DD's domain: no drive
        if (p < 0x10000000) { Cycles += 30; return Cart.ReadSave32(p); }
        if (p < 0x1FC00000) { Cycles += 30; return Cart.ReadRom32(p - 0x10000000); }
        if (p < 0x1FC007C0) return 0; // the PIF ROM: never shipped (the boot is done without it)
        if (p < 0x1FC00800) { Cycles += 30; return Pif.ReadRam32(p & 0x3F); }
        return 0;
    }

    /// <summary>Writes the bytes of <paramref name="v"/> chosen by <paramref name="mask"/> at a physical word address. The
    /// RCP registers take the whole word (a byte or halfword store puts the register shifted into its lane on the bus).</summary>
    public void Write32(uint p, uint v, uint mask)
    {
        if (p < RdramMax)
        {
            if (p >= RdramSize) return;
            Fence.BeforeWrite(p);
            var span = Rdram.AsSpan((int)(p & ~3u), 4);
            BinaryPrimitives.WriteUInt32BigEndian(span, (BinaryPrimitives.ReadUInt32BigEndian(span) & ~mask) | (v & mask));
            Cpu.RamWritten(p);
            return;
        }
        if (p < 0x04000000)
        {
            if (p >= 0x03F00000) RdramRegs[(p >> 2) & 15] = v;
            return;
        }
        if (p < 0x04040000) { Rsp.WriteMem(p, v, mask); return; }
        if (p < 0x04100000) { Rsp.WriteReg(p, v); return; }
        if (p < 0x04300000) { Rdp.WriteReg(p, v); return; }
        if (p < 0x04400000) { MiWrite(p, v); return; }
        if (p < 0x04500000) { Vi.Write(p, v); return; }
        if (p < 0x04600000) { Ai.Write(p, v); return; }
        if (p < 0x04700000) { Pi.Write(p, v); return; }
        if (p < 0x04800000) { RiRegs[(p >> 2) & 7] = v; return; }
        if (p < 0x04900000) { Si.Write(p, v); return; }
        if (p >= 0x08000000 && p < 0x10000000) { Cart.WriteSave32(p, v); return; }
        if (p >= 0x1FC007C0 && p < 0x1FC00800) Pif.WriteRam32(p & 0x3F, v, mask);
    }

    /// <summary>A byte for the debugger's bus view (CPU addresses, KSEG0 / KSEG1 only; registers read as 0, nothing is touched).</summary>
    public byte Peek8(uint a)
    {
        uint p = a & 0x1FFFFFFF;
        if (p < RdramSize) { Fence.BeforeRead(p); return Rdram[p]; }
        if (p >= 0x04000000 && p < 0x04002000) return Rsp.Mem[p & 0x1FFF];
        if (p >= 0x10000000 && p < 0x1FC00000) return Cart.PeekRom(p - 0x10000000);
        if (p >= 0x1FC007C0 && p < 0x1FC00800) return Pif.Ram[p & 0x3F];
        return 0;
    }

    /// <summary>A byte from the debugger into RDRAM or SP memory (other addresses are left alone).</summary>
    public void Poke8(uint a, byte v)
    {
        uint p = a & 0x1FFFFFFF;
        if (p < RdramSize) { Fence.BeforeWrite(p); Rdram[p] = v; Cpu.RamWritten(p); }
        else if (p >= 0x04000000 && p < 0x04002000) Rsp.PokeMem(p & 0x1FFF, v);
    }

    /// <summary>A block of RDRAM was written by DMA: the CPU's decoded instructions there are dropped.</summary>
    internal void RdramWritten(uint offset, int bytes) => Cpu.RamWritten(offset, bytes);

    /// <summary>After a state load: decoded instructions and translations are dropped and the next event is found again.</summary>
    public void AfterStateLoad()
    {
        Cpu.InvalidateDecode();
        Cpu.FlushTlbCache();
        Rsp.AfterStateLoad();
        Rdp.AfterStateLoad();
        long n = long.MaxValue;
        foreach (long t in EventAt) if (t < n) n = t;
        NextEvent = n;
        UpdateIrq();
    }
}
