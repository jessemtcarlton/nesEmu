using NesCore;

namespace AtariCore;

/// <summary>
/// Tom (Technical Reference Manual, "Internal Memory Map", "Video timing", "Object Processor"; docs/cleanroom/JAGUAR.md): the
/// memory configuration registers, the video time base (HC, VC and the display window registers), the CPU interrupt controller
/// (INT1 / INT2), the programmable interrupt timer (PIT), the colour look-up table, the two line buffers, the Object Processor
/// (in Tom.Objects.cs), and the 16-bit doorway to the GPU's and the blitter's 32-bit registers and the GPU's RAM.
/// </summary>
public sealed partial class Tom
{
    [NonState] readonly Jaguar _j;

    /// <summary>The 16-bit registers at F00000h-F000FFh as last written (index = offset / 2).</summary>
    public readonly ushort[] Reg = new ushort[0x80];
    /// <summary>The colour look-up table (both copies hold the same data: a write goes to both).</summary>
    public readonly ushort[] Clut = new ushort[256];
    /// <summary>Line buffer A (words 0-719) and B (720-1439): 360 longs each, two 16-bit pixels or one 24-bit pixel a long.</summary>
    public readonly ushort[] LineBuffer = new ushort[1440];
    /// <summary>Line buffer B is the one the Object Processor writes (A is being displayed), else A.</summary>
    public bool WriteB;
    /// <summary>INT1: the enabled sources (bits 0-4) and the pending ones.</summary>
    public int IntEnable, IntPending;
    /// <summary>The half line VC holds during the current line (the frame loop sets it; bit 11 = the odd field).</summary>
    public int Vc;
    /// <summary>The clock the current line began at.</summary>
    public long LineStart;
    /// <summary>The PIT's next interrupt, in system clocks (long.MaxValue while off).</summary>
    public long PitNext = long.MaxValue;
    /// <summary>The Object Processor is stopped at a GPU object, waiting for the GPU to write OBF.</summary>
    public bool WaitingForGpu;
    /// <summary>The latch of a 16-bit access to a 32-bit register: the low word read with the high one, or the high word of a
    /// write, kept until the low word arrives.</summary>
    public uint ReadLatch, WriteLatch;
    /// <summary>The clock the Object Processor gives the bus back at on the current line.</summary>
    public long ObjectBusUntil;
    /// <summary>The 68000 is "under interrupt" (the manual: when an interrupt is applied to the CPU the GPU's and the blitter's
    /// bus priorities are reduced until INT2 is written): it then comes before them on the bus.</summary>
    public bool CpuPriority;

    public Tom(Jaguar j) => _j = j;

    public void PowerOn()
    {
        Array.Clear(Reg);
        Array.Clear(Clut);
        Array.Clear(LineBuffer);
        WriteB = false;
        IntEnable = IntPending = 0;
        Vc = 0;
        LineStart = 0;
        PitNext = long.MaxValue;
        WaitingForGpu = false;
        ReadLatch = WriteLatch = 0;
        ObjectBusUntil = 0;
        CpuPriority = false;
    }

    // ---------------------------------------------------------------- register names

    public int Memcon1 => Reg[0x00 >> 1];
    public int Hp => Reg[0x2E >> 1] & 0x3FF;
    public int Hbb => Reg[0x30 >> 1] & 0x7FF;
    public int Hbe => Reg[0x32 >> 1] & 0x7FF;
    public int Hdb1 => Reg[0x38 >> 1] & 0x7FF;
    public int Hdb2 => Reg[0x3A >> 1] & 0x7FF;
    public int Hde => Reg[0x3C >> 1] & 0x7FF;
    public int Vp => Reg[0x3E >> 1] & 0x7FF;
    public int Vbb => Reg[0x40 >> 1] & 0x7FF;
    public int Vbe => Reg[0x42 >> 1] & 0x7FF;
    public int Vdb => Reg[0x46 >> 1] & 0x7FF;
    public int Vde => Reg[0x48 >> 1];
    public int Vi => Reg[0x4E >> 1] & 0x7FF;
    public int Vmode => Reg[0x28 >> 1];
    public ushort Bg => Reg[0x58 >> 1];
    /// <summary>The object list pointer: F00020h holds the low word, F00022h the high word (the manual: "word-swapped").</summary>
    public uint Olp => ((uint)Reg[0x22 >> 1] << 16 | Reg[0x20 >> 1]) & 0xFFFFF8;

    /// <summary>The half-line period in clocks (HP + 1), with the console's own value when the register is still 0.</summary>
    public int HalfLine => Hp == 0 ? 845 : Hp + 1;

    /// <summary>A horizontal position register (bit 10 = the second half line) as clocks from the start of the line.</summary>
    public int HClock(int pos) => (pos & 0x3FF) + ((pos & 0x400) != 0 ? HalfLine : 0);

    // ---------------------------------------------------------------- interrupts to the 68000

    /// <summary>A CPU interrupt source (0 video, 1 GPU, 2 object, 3 timer, 4 Jerry) asks; pending while enabled.</summary>
    public void Interrupt(int source)
    {
        if ((IntEnable >> source & 1) == 0) return;
        IntPending |= 1 << source;
        CpuPriority = true;
    }

    /// <summary>The level Tom drives on the 68000's IPL lines.</summary>
    public int IrqLevel => (IntPending & IntEnable) != 0 ? Jaguar.CpuIrqLevel : 0;

    // ---------------------------------------------------------------- the PIT

    void RestartPit(long now)
    {
        int pre = Reg[0x50 >> 1], div = Reg[0x52 >> 1];
        PitNext = pre == 0 ? long.MaxValue : now + (long)(pre + 1) * (div + 1);
    }

    /// <summary>Fires the PIT if its time has come (the frame loop calls this between slices).</summary>
    public void Tick(long now)
    {
        while (now >= PitNext)
        {
            Interrupt(3);
            _j.Gpu.Raise(2);
            int pre = Reg[0x50 >> 1], div = Reg[0x52 >> 1];
            PitNext = pre == 0 ? long.MaxValue : PitNext + (long)(pre + 1) * (div + 1);
        }
    }

    // ---------------------------------------------------------------- the I/O bus

    /// <summary>HC as read now: the clocks into the current half line, bit 10 = the second half.</summary>
    public int HcNow()
    {
        long t = _j.Clock - LineStart;
        int half = HalfLine;
        return t >= half ? 0x400 | (int)Math.Min(t - half, 0x3FF) : (int)t;
    }

    /// <summary>A 16-bit read of Tom's space.</summary>
    public ushort Read16(uint a)
    {
        uint off = a & 0xFFFF;
        if (off >= 0x8000) off -= 0x8000; // the 32-bit window reads as the same space (BeamRacer's reading)
        if (off < 0x100)
        {
            switch (off)
            {
                case 0x04: return (ushort)HcNow();
                case 0x06: return (ushort)(Vc + ((_j.Clock - LineStart) >= HalfLine ? 1 : 0));
                case 0x10: case 0x12: case 0x14: case 0x16: return ObjectCode(off);
                case 0xE0: return (ushort)(IntPending & 0x1F);
                default: return Reg[off >> 1];
            }
        }
        if (off >= 0x400 && off < 0x800) return Clut[(off >> 1) & 0xFF];
        if (off >= 0x800 && off < 0x1E00) return LineBufferRead(off);
        if (off >= 0x3000 && off < 0x4000)
        {
            uint l = _j.Gpu.Ram[(off - 0x3000) >> 2];
            return (ushort)((off & 2) == 0 ? l >> 16 : l);
        }
        if (off >= 0x2000 && off < 0x3000)
        {
            if ((off & 2) != 0) return (ushort)ReadLatch;
            uint v = Read32(a);
            ReadLatch = v & 0xFFFF;
            return (ushort)(v >> 16);
        }
        return 0xFFFF;
    }

    /// <summary>A 16-bit write of Tom's space.</summary>
    public void Write16(uint a, ushort v)
    {
        uint off = a & 0xFFFF;
        if (off >= 0x8000) off -= 0x8000;
        if (off < 0x100) { WriteRegister(off, v); return; }
        if (off >= 0x400 && off < 0x800) { Clut[(off >> 1) & 0xFF] = v; return; }
        if (off >= 0x800 && off < 0x1E00) { LineBufferWrite(off, v); return; }
        if (off >= 0x3000 && off < 0x4000)
        {
            // GPU RAM: each half written in place
            ref uint l = ref _j.Gpu.Ram[(off - 0x3000) >> 2];
            l = (off & 2) == 0 ? (l & 0xFFFF) | (uint)v << 16 : (l & 0xFFFF0000) | v;
            return;
        }
        if (off >= 0x2000 && off < 0x3000)
        {
            if ((off & 2) == 0) { WriteLatch = v; return; }
            Write32(0xF00000 | (off & ~3u), WriteLatch << 16 | v);
        }
    }

    /// <summary>A 32-bit read of Tom's space (the GPU's local bus, the other masters' 32-bit accesses).</summary>
    public uint Read32(uint a)
    {
        uint off = a & 0xFFFC;
        if (off >= 0x8000) off -= 0x8000;
        if (off >= 0x3000 && off < 0x4000) return _j.Gpu.Ram[(off - 0x3000) >> 2];
        if (off >= 0x2100 && off < 0x2200) return _j.Gpu.ReadRegister(0xF00000 | off);
        if (off >= 0x2200 && off < 0x2300) return _j.Blitter.ReadRegister(off - 0x2200);
        if (off < 0x2000) return (uint)Read16(0xF00000 | off) << 16 | Read16(0xF00000 | (off + 2));
        return 0;
    }

    /// <summary>A 32-bit write of Tom's space (also at the +8000h 32-bit window).</summary>
    public void Write32(uint a, uint v)
    {
        uint off = a & 0xFFFC;
        if (off >= 0x8000) off -= 0x8000;
        if (off >= 0x3000 && off < 0x4000) { _j.Gpu.Ram[(off - 0x3000) >> 2] = v; return; }
        if (off >= 0x2100 && off < 0x2200) { _j.Gpu.WriteRegister(0xF00000 | off, v); return; }
        if (off >= 0x2200 && off < 0x2300) { _j.Blitter.WriteRegister(off - 0x2200, v); return; }
        if (off < 0x2000)
        {
            Write16(0xF00000 | off, (ushort)(v >> 16));
            Write16(0xF00000 | (off + 2), (ushort)v);
        }
    }

    void WriteRegister(uint off, ushort v)
    {
        switch (off)
        {
            case 0x00:
                Reg[0] = v;
                _j.MemoryConfigured = true;
                return;
            case 0x26: // OBF: bit 0 for branch objects; any write restarts the Object Processor after a GPU object
                Reg[off >> 1] = v;
                WaitingForGpu = false;
                return;
            case 0x50: case 0x52:
                Reg[off >> 1] = v;
                RestartPit(_j.Clock);
                return;
            case 0xE0:
                IntEnable = v & 0x1F;
                IntPending &= ~(v >> 8 & 0x1F);
                IntPending &= IntEnable;
                return;
            case 0xE2: CpuPriority = false; return; // INT2: restores the GPU's and blitter's bus priority
            default:
                Reg[off >> 1] = v;
                return;
        }
    }

    int LineBufferIndex(uint off)
    {
        int w = (int)((off & 0x7FF) >> 1);
        int buf = off < 0x1000 ? 0 : off < 0x1800 ? 1 : (WriteB ? 1 : 0);
        return w < 720 ? buf * 720 + w : -1;
    }

    ushort LineBufferRead(uint off)
    {
        int i = LineBufferIndex(off);
        return i < 0 ? (ushort)0 : LineBuffer[i];
    }

    void LineBufferWrite(uint off, ushort v)
    {
        int i = LineBufferIndex(off);
        if (i >= 0) LineBuffer[i] = v;
    }
}
