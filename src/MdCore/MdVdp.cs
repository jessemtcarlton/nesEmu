using NesCore;

namespace MdCore;

/// <summary>
/// The Mega Drive's video chip (Sega 315-5313) in mode 5: 64 KB VRAM, 64 colours of CRAM, 40 words of VSRAM, the 24 registers,
/// the two-word command / address protocol of the control port, the data port with its 4-entry write FIFO, DMA (68000 to VRAM /
/// CRAM / VSRAM, VRAM fill, VRAM copy) at the documented slot rates, the status register and the H / V interrupt logic. Time is
/// counted in master clocks (53.69 MHz NTSC; a line is 3420); <see cref="Md"/> drives the lines and asks for each active line's
/// picture (<c>MdVdp.Render.cs</c>). Sources: Charles MacDonald's "Sega Genesis VDP documentation", Sega's Genesis software
/// manual, plutiedev.com's VDP pages (docs/cleanroom/MDCORE.md).
/// </summary>
public sealed partial class MdVdp
{
    /// <summary>Master clocks in a line.</summary>
    public const int LineClocks = 3420;

    public readonly byte[] Vram = new byte[0x10000];
    /// <summary>64 colours, 0000BBB0GGG0RRR0 as the 68000 writes them.</summary>
    public readonly ushort[] Cram = new ushort[64];
    /// <summary>Vertical scroll: 40 words (20 two-cell columns x planes A, B).</summary>
    public readonly ushort[] Vsram = new ushort[40];
    public readonly byte[] Regs = new byte[24];
    /// <summary>The sprite attribute cache: the first word pair (Y, size / link) of each of the 80 sprites, filled by VRAM
    /// writes inside the sprite table at the time of the write (a game that moves the table without rewriting it keeps the old
    /// values: MacDonald, "sprite attribute table cache").</summary>
    public readonly byte[] SatCache = new byte[80 * 4];

    [NonState] Md _md = null!;

    // ports
    bool _pending;
    int _code, _addr;
    ushort _readBuffer;

    // status
    /// <summary>The vertical interrupt happened and has not been acknowledged (status bit 7).</summary>
    public bool VintPending;
    /// <summary>The status register's F flag: set as the first blank line starts, a little before the interrupt itself (games
    /// that poll it with the interrupt enabled see it), cleared with the interrupt's acknowledge.</summary>
    public bool VintFlag;
    /// <summary>The horizontal interrupt is waiting for the 68000.</summary>
    public bool HintPending;
    bool _spriteOverflow, _collision;
    /// <summary>The odd field of an interlaced frame is being shown.</summary>
    public bool OddField;
    /// <summary>The PAL console (status bit 0, 313 lines).</summary>
    public bool Pal;
    int _hintCounter;

    // timing as Md sets it per line
    /// <summary>The line being run (0 = the first picture line; the picture's lines come first, then the vertical blank).</summary>
    public int Line;
    /// <summary>Master clock at which <see cref="Line"/> started (the end of the previous line's picture: H counter A5h / 85h).</summary>
    public long LineStart;

    // DMA
    /// <summary>0 none, 1 from the 68000, 2 VRAM fill (armed until the data write, then running), 3 VRAM copy.</summary>
    int _dmaMode;
    bool _fillArmed;
    int _dmaCode;
    ushort _fillValue;
    /// <summary>Master clock up to which DMA has run.</summary>
    long _dmaAt;

    // FIFO: the master clocks at which the last four CPU writes leave it
    readonly long[] _fifo = new long[4];
    int _fifoNext;

    /// <summary>Set by a DMA from the 68000: the CPU is off the bus until the transfer ends (<see cref="Md"/> checks it).</summary>
    public bool CpuBlocked => _dmaMode == 1;
    /// <summary>A fill or copy is running (status bit 1); the 68000 keeps running.</summary>
    public bool DmaBusy => _dmaMode != 0 && !_fillArmed;

    internal void Attach(Md md) => _md = md;

    // ---------------------------------------------------------------- registers as fields

    public bool DisplayOn => (Regs[1] & 0x40) != 0;
    public bool VintEnabled => (Regs[1] & 0x20) != 0;
    public bool HintEnabled => (Regs[0] & 0x10) != 0;
    bool DmaEnabled => (Regs[1] & 0x10) != 0;
    /// <summary>240-line picture (V30; PAL only on a real console).</summary>
    public bool V30 => (Regs[1] & 0x08) != 0;
    /// <summary>320 pixels wide (H40; register 12 bits 0 and 7).</summary>
    public bool H40 => (Regs[12] & 0x81) != 0;
    /// <summary>Interlace mode: 0 none, 1 normal interlace (same picture both fields), 3 double resolution.</summary>
    public int Interlace => (Regs[12] >> 1) & 3;
    public bool ShadowHighlight => (Regs[12] & 0x08) != 0;
    int AutoIncrement => Regs[15];

    /// <summary>Lines of picture: 240 in V30 on PAL, else 224.</summary>
    public int PictureLines => V30 && Pal ? 240 : 224;
    /// <summary>Lines in a frame.</summary>
    public int TotalLines => Pal ? 313 : 262;

    public void PowerOn()
    {
        Array.Clear(Vram); Array.Clear(Cram); Array.Clear(Vsram); Array.Clear(SatCache);
        Reset();
        RebuildPalette();
    }

    public void Reset()
    {
        Array.Clear(Regs);
        _pending = false; _code = _addr = 0; _readBuffer = 0;
        VintPending = VintFlag = HintPending = _spriteOverflow = _collision = OddField = ExternalPending = HvLatched = false;
        _hintCounter = 0;
        _dmaMode = 0; _fillArmed = false; _dmaCode = 0; _fillValue = 0;
        Array.Clear(_fifo); _fifoNext = 0;
        _dmaAt = LineStart;
        _prevLineDotOverflow = false;
    }

    // ---------------------------------------------------------------- lines and interrupts

    /// <summary>A new line starts at <paramref name="at"/>: the H interrupt counter counts the picture line that just ended
    /// (reloaded from register 10 through the vertical blank; a pending H interrupt when it runs out).</summary>
    public void StartLine(int line, long at)
    {
        Line = line;
        LineStart = at;
        int prev = line == 0 ? TotalLines - 1 : line - 1;
        if (prev < PictureLines)
        {
            if (_hintCounter == 0)
            {
                _hintCounter = Regs[10];
                HintPending = true;
            }
            else _hintCounter--;
        }
        else _hintCounter = Regs[10];
        if (line == PictureLines) VintFlag = true;
        if (line == 0 && Interlace != 0) OddField = !OddField;
        else if (line == 0) OddField = false;
    }

    /// <summary>The vertical interrupt (at the start of the first blank line's picture time).</summary>
    public void RaiseVint() => VintPending = VintFlag = true;

    /// <summary>The 68000's interrupt level the VDP asks for: 6 for the vertical interrupt, 4 for the horizontal one.</summary>
    public int IrqLevel => VintPending && VintEnabled ? 6 : HintPending && HintEnabled ? 4 : ExternalPending && (Regs[11] & 8) != 0 ? 2 : 0;

    /// <summary>The external interrupt (level 2) is pending: a controller port's TH fell with its HL bit set (a light gun saw the
    /// beam).</summary>
    public bool ExternalPending;
    /// <summary>The HV counter word latched by the external input while register 0's M3 bit is set (<see cref="HvLatched"/>).</summary>
    public ushort LatchedHv;
    /// <summary>The HV counter reads <see cref="LatchedHv"/> instead of counting (Sega's manual: register 0 bit 1 "HV counter
    /// stop" while the external input latched it).</summary>
    public bool HvLatched;

    /// <summary>A controller port's TH fell with HL output on (I/O control bit 7) at master clock <paramref name="now"/>: the level-2
    /// interrupt, and with register 0's bit 1 the HV counter latches.</summary>
    public void ExternalInput(long now)
    {
        ExternalPending = true;
        if ((Regs[0] & 2) != 0)
        {
            ushort hv = (ushort)((VCounter(Line) & 0xFF) << 8 | HCounterAt(now));
            LatchedHv = hv;
            HvLatched = true;
        }
    }

    /// <summary>The 68000 acknowledged <paramref name="level"/>.</summary>
    public void Acknowledge(int level)
    {
        if (level == 6) VintPending = VintFlag = false;
        else if (level == 4) HintPending = false;
        else if (level == 2) ExternalPending = false;
    }

    /// <summary>The vertical blank flag: from the first blank line to the start of the frame's last line.</summary>
    public bool InVblank => Line >= PictureLines && Line != TotalLines - 1;

    /// <summary>Clocks from a line's start to its first picture pixel (H counter 00h; 90 pixels of the H40 line, 76 of H32).</summary>
    public const int ActiveStart = 736;

    // ---------------------------------------------------------------- HV counter

    /// <summary>The H counter at master clock <paramref name="now"/>: H40 runs 00h-B6h then E5h-FFh, H32 00h-93h then
    /// E9h-FFh, two pixels a step; a line starts at A5h (H40) / 85h (H32).</summary>
    public int HCounterAt(long now)
    {
        long t = Math.Clamp(now - LineStart, 0, LineClocks - 1);
        if (H40)
        {
            int j = (int)((0xA5 + t * 210 / LineClocks) % 210);
            return j <= 0xB6 ? j : j - 0xB7 + 0xE5;
        }
        int k = (int)((0x85 + t * 171 / LineClocks) % 171);
        return k <= 0x93 ? k : k - 0x94 + 0xE9;
    }

    /// <summary>The 9-bit V counter of a line with the documented jumps (NTSC V28: EAh to 1E5h; PAL V28: 102h to 1CAh; PAL
    /// V30: 10Ah to 1D2h).</summary>
    public int VCounter(int line)
    {
        int at, to;
        if (!Pal) { at = V30 ? 0x1FF : 0xEA; to = 0x1E5; }
        else if (V30) { at = 0x10A; to = 0x1D2; }
        else { at = 0x102; to = 0x1CA; }
        return line <= at ? line : line - at - 1 + to;
    }

    /// <summary>The HV counter word (C00008h): V counter high byte, H counter low byte. Interlaced, the V counter's bit 0 is
    /// replaced by its bit 8 (double resolution: the line counter doubled with the field in bit 0).</summary>
    public ushort ReadHv(long now)
    {
        if (HvLatched && (Regs[0] & 2) != 0) { HvTrace?.Invoke(LatchedHv); return LatchedHv; }
        HvLatched = false;
        int v = VCounter(Line);
        // the V counter changes a little before the line's own start (at H counter A5h it already shows the new line)
        int vc;
        switch (Interlace)
        {
            case 1: vc = (v & 0xFE) | (v >> 8 & 1); break;
            case 3: { int v2 = v << 1 | (OddField ? 1 : 0); vc = (v2 & 0xFE) | (v2 >> 8 & 1); break; }
            default: vc = v & 0xFF; break;
        }
        ushort hv = (ushort)(vc << 8 | HCounterAt(now));
        HvTrace?.Invoke(hv);
        return hv;
    }

    /// <summary>Debug hook: each HV counter read and the value given (NesTest mdprobe).</summary>
    [NonState] public Action<ushort>? HvTrace;

    // ---------------------------------------------------------------- status

    /// <summary>Status register: FIFO empty (9) / full (8), V interrupt pending (7), sprite overflow (6), collision (5), odd
    /// field (4), vertical blank (3), horizontal blank (2), DMA busy (1), PAL (0). Reading clears the overflow and collision
    /// flags and the half-written command.</summary>
    /// <summary>Debug hook: each status read (NesTest mdprobe counts them).</summary>
    [NonState] public Action? StatusTrace;

    public ushort ReadStatus(long now)
    {
        StatusTrace?.Invoke();
        RunDma(now);
        _pending = false;
        int s = 0x3400; // the unused high bits read as the bus left them; this is the value most often seen (a NOP's high bits)
        if (FifoCount(now) == 0) s |= 0x200;
        if (FifoCount(now) >= 4) s |= 0x100;
        if (VintPending || VintFlag) s |= 0x80;
        if (_spriteOverflow) s |= 0x40;
        if (_collision) s |= 0x20;
        if (OddField && Interlace != 0) s |= 0x10;
        if (InVblank || !DisplayOn) s |= 0x08;
        int h = (int)(now - LineStart);
        if (h < ActiveStart - 40 || h > ActiveStart + (H40 ? 2620 : 2560)) s |= 0x04;
        if (DmaBusy) s |= 0x02;
        if (Pal) s |= 0x01;
        _spriteOverflow = _collision = false;
        return (ushort)s;
    }

    // ---------------------------------------------------------------- control port

    /// <summary>Debug hook: each word written to the control port (NesTest scdprobe --romdiff).</summary>
    [NonState] public Action<ushort>? ControlTrace;

    /// <summary>Debug hook: each word written to the data port (NesTest scdprobe --romdiff counts them).</summary>
    [NonState] public Action<ushort>? DataTrace;

    /// <summary>A word written to the control port at master clock <paramref name="now"/>.</summary>
    public void WriteControl(ushort w, long now)
    {
        ControlTrace?.Invoke(w);
        RunDma(now);
        if (_pending)
        {
            _pending = false;
            _code = (_code & 0x03) | ((w >> 2) & 0x3C);
            _addr = (_addr & 0x3FFF) | ((w & 3) << 14);
            if ((_code & 0x20) != 0 && DmaEnabled) StartDma(now);
            return;
        }
        if ((w & 0xC000) == 0x8000)
        {
            int r = (w >> 8) & 0x1F;
            if (r < Regs.Length) WriteRegister(r, (byte)w);
            return;
        }
        _pending = true;
        _code = (_code & 0x3C) | (w >> 14);
        _addr = (_addr & 0xC000) | (w & 0x3FFF);
    }

    void WriteRegister(int r, byte v)
    {
        Regs[r] = v;
        if (r == 1 && !DmaEnabled && _fillArmed) { _fillArmed = false; _dmaMode = 0; }
    }

    // ---------------------------------------------------------------- data port

    /// <summary>A word written to the data port. Returns the master clock at which the CPU may continue (later than
    /// <paramref name="now"/> when the FIFO is full during the picture).</summary>
    public long WriteData(ushort w, long now)
    {
        DataTrace?.Invoke(w);
        RunDma(now);
        _pending = false;
        long resume = FifoPush(now, (_code & 0x0F) == 0x1 ? 2 : 1);
        Store(_code, _addr, w);
        _addr = (_addr + AutoIncrement) & 0xFFFF;
        if (_fillArmed)
        {
            // the fill starts with this write: its high byte is written over the following addresses
            _fillArmed = false;
            _fillValue = w;
            _dmaAt = Math.Max(now, _dmaAt);
        }
        return resume;
    }

    /// <summary>A word read from the data port (VRAM, CRAM, VSRAM per the command). Returns the master clock the CPU waits to
    /// (the FIFO drains first).</summary>
    public ushort ReadData(long now, out long resume)
    {
        RunDma(now);
        _pending = false;
        resume = Math.Max(now, _fifo[(_fifoNext + 3) & 3]);
        ushort v;
        switch (_code & 0x0F)
        {
            case 0x0: v = (ushort)(Vram[_addr & 0xFFFE] << 8 | Vram[_addr | 1]); break;
            case 0x4: { int i = (_addr >> 1) & 0x3F; v = (ushort)((i < 40 ? Vsram[i] : Vsram[0]) & 0x7FF | _readBuffer & 0xF800); break; }
            case 0x8: v = (ushort)(Cram[(_addr >> 1) & 0x3F] & 0xEEE | _readBuffer & 0xF111); break;
            case 0xC: v = (ushort)(_readBuffer & 0xFF00 | Vram[_addr ^ 1]); break; // 8-bit VRAM read (undocumented)
            default: v = _readBuffer; break;
        }
        _readBuffer = v;
        _addr = (_addr + AutoIncrement) & 0xFFFF;
        return v;
    }

    /// <summary>Stores a word as the command code says: VRAM (code 1; bytes swapped at an odd address), CRAM (3), VSRAM (5).</summary>
    void Store(int code, int addr, ushort w)
    {
        switch (code & 0x0F)
        {
            case 0x1:
                {
                    byte hi = (byte)(w >> 8), lo = (byte)w;
                    if ((addr & 1) != 0) (hi, lo) = (lo, hi);
                    WriteVram(addr & 0xFFFE, hi);
                    WriteVram(addr | 1, lo);
                    break;
                }
            case 0x3:
                {
                    int i = (addr >> 1) & 0x3F;
                    Cram[i] = (ushort)(w & 0xEEE);
                    UpdateColor(i);
                    _md.CramWritten();
                    break;
                }
            case 0x5:
                {
                    int i = (addr >> 1) & 0x3F;
                    if (i < 40) Vsram[i] = (ushort)(w & 0x7FF);
                    break;
                }
        }
    }

    void WriteVram(int a, byte v)
    {
        Vram[a] = v;
        // the sprite table cache keeps bytes 0-3 of each 8-byte entry
        int sat = SpriteTable;
        int off = a - sat;
        if ((uint)off < (H40 ? 640u : 512u) && (off & 4) == 0) SatCache[(off >> 3) * 4 + (off & 3)] = v;
    }

    /// <summary>The sprite table's address (register 5; bit 0 ignored in H40).</summary>
    public int SpriteTable => (Regs[5] & (H40 ? 0x7E : 0x7F)) << 9;

    // ---------------------------------------------------------------- FIFO

    /// <summary>Master clocks between the CPU's access slots during the picture: 18 slots a line in H40, 16 in H32. A word for
    /// VRAM takes two of them (VRAM is written a byte at a time), a word for CRAM or VSRAM one.</summary>
    int SlotClocks => H40 ? LineClocks / 18 : LineClocks / 16;

    bool SlotsLimited(long now) => DisplayOn && !InVblank && Line < PictureLines && now - LineStart >= 0;

    long FifoPush(long now, int slots)
    {
        long last = _fifo[(_fifoNext + 3) & 3];
        long oldest = _fifo[_fifoNext];
        // a fifth write waits until the oldest entry has gone to memory
        long resume = Math.Max(now, oldest);
        long done = SlotsLimited(now) ? Math.Max(resume, last) + SlotClocks * slots : resume;
        _fifo[_fifoNext] = done;
        _fifoNext = (_fifoNext + 1) & 3;
        return resume;
    }

    int FifoCount(long now)
    {
        int n = 0;
        foreach (long t in _fifo) if (t > now) n++;
        return n;
    }

    // ---------------------------------------------------------------- DMA

    int DmaLength
    {
        get { int n = Regs[19] | Regs[20] << 8; return n == 0 ? 0x10000 : n; }
        set { Regs[19] = (byte)value; Regs[20] = (byte)(value >> 8); }
    }

    void StartDma(long now)
    {
        _dmaCode = _code & 0x0F;
        _dmaAt = now;
        if ((Regs[23] & 0x80) == 0) _dmaMode = 1;
        else if ((Regs[23] & 0x40) == 0) { _dmaMode = 2; _fillArmed = true; }
        else _dmaMode = 3;
        // the trigger bit is not kept: a later data write must not start another DMA
        _code &= 0x1F;
    }

    /// <summary>Access slots a line for the DMA, during the picture and during the blank (MacDonald's DMA bandwidth table, read as
    /// bytes: unverified, nothing in the repository shows the table's units): a fill writes a byte per slot, a copy a byte per two;
    /// a transfer from the 68000 takes a slot per word for CRAM and VSRAM and two per word for VRAM (see <see cref="DmaCost"/>).</summary>
    int DmaPerLine(bool blank) => _dmaMode switch
    {
        1 => H40 ? (blank ? 205 : 18) : (blank ? 167 : 16),
        2 => H40 ? (blank ? 204 : 17) : (blank ? 166 : 15),
        _ => H40 ? (blank ? 102 : 9) : (blank ? 83 : 8),
    };

    /// <summary>Master clocks per unit the DMA moves. A 68000 transfer to VRAM moves a word in two slots, in the picture and in the
    /// blank (unverified: the blank doubling rests on the table read as bytes, see <see cref="DmaPerLine"/>); to CRAM / VSRAM a word
    /// takes one. Decision: whole master clocks. A VRAM word costs 33 of the blank's 33.4 clocks, so a blank line moves 103 VRAM
    /// words, not the table's 102.5; a CRAM word costs 16 of 16.7, so 213 CRAM words, not 205. Exact per-unit timing from
    /// <c>LineStart</c> is a follow-up.</summary>
    long DmaCost(bool blank) => _dmaMode == 1 && (_dmaCode & 0x0F) == 0x1 ? 2L * LineClocks / DmaPerLine(blank) : LineClocks / DmaPerLine(blank);

    /// <summary>Runs the DMA up to master clock <paramref name="until"/> (it never passes the current line's end; <see cref="Md"/>
    /// calls again for the next line). Returns true when no DMA is left.</summary>
    public bool RunDma(long until)
    {
        if (_dmaMode == 0 || _fillArmed) return true;
        long lineEnd = LineStart + LineClocks;
        if (until > lineEnd) until = lineEnd;
        if (_dmaAt < LineStart) _dmaAt = LineStart;
        bool blank = !DisplayOn || InVblank;
        long cost = DmaCost(blank);
        int len = DmaLength;
        while (_dmaAt + cost <= until && len > 0)
        {
            _dmaAt += cost;
            switch (_dmaMode)
            {
                case 1:
                    {
                        uint src = (uint)((Regs[23] & 0x7F) << 17 | Regs[22] << 9 | Regs[21] << 1);
                        DmaTrace?.Invoke(_dmaCode, blank);
                        Store(_dmaCode, _addr, _md.DmaRead(src));
                        // the source wraps within its 128 KB window
                        int low = (Regs[21] | Regs[22] << 8) + 1;
                        Regs[21] = (byte)low; Regs[22] = (byte)(low >> 8);
                        break;
                    }
                case 2:
                    if ((_dmaCode & 0x0F) == 0x1) WriteVram(_addr ^ 1, (byte)(_fillValue >> 8));
                    else Store(_dmaCode, _addr, _fillValue);
                    break;
                default:
                    {
                        int src = Regs[21] | Regs[22] << 8;
                        WriteVram(_addr, Vram[src]);
                        src = (src + 1) & 0xFFFF;
                        Regs[21] = (byte)src; Regs[22] = (byte)(src >> 8);
                        break;
                    }
            }
            _addr = (_addr + AutoIncrement) & 0xFFFF;
            len--;
        }
        DmaLength = len & 0xFFFF;
        if (len == 0) { _dmaMode = 0; return true; }
        return false;
    }

    /// <summary>Debug hook: each word a DMA from the 68000's bus moves (the target code, true in the blank; NesTest scdprobe
    /// --dmastat).</summary>
    [NonState] public Action<int, bool>? DmaTrace;

    /// <summary>Master clock at which the running DMA ends if nothing changes (for the 68000's stall), at most the line's end.</summary>
    public long DmaRunsTo => _dmaAt;

    /// <summary>Values a save state could carry that the VDP indexes with.</summary>
    public bool IsConsistent() =>
        Regs.Length == 24 && Vram.Length == 0x10000 && Cram.Length == 64 && Vsram.Length == 40 && SatCache.Length == 320
        && _dmaMode is >= 0 and <= 3 && _fifoNext is >= 0 and < 4 && _addr is >= 0 and <= 0xFFFF && _code is >= 0 and < 64
        && _hintCounter is >= 0 and < 256 && Line >= 0 && Line < 313;

    /// <summary>Tables derived from saved fields (after a state load).</summary>
    public void AfterStateLoad() => RebuildPalette();
}
