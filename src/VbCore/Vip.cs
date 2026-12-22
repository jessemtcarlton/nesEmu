using NesCore;

namespace VbCore;

/// <summary>
/// The Virtual Image Processor: 256 KiB of video memory (four frame buffers, 2048 characters, background maps, world and object
/// attributes, column tables), its registers, the display frame (FCLK high at 0 ms, left eye 3-8 ms, FCLK low at 10 ms, right eye
/// 13-18 ms), game frames every FRMCYC + 1 display frames, and the drawing procedure that renders worlds into the back frame
/// buffers 8 rows at a time. Interrupts go to the CPU at level 4. Source: the Sacred Tech Scroll's VIP chapter.
/// </summary>
public sealed partial class Vip
{
    /// <summary>Interrupt bits (INTPND / INTENB / INTCLR).</summary>
    public const int ScanErr = 1, LfbEnd = 2, RfbEnd = 4, GameStart = 8, FrameStart = 0x10, SbHit = 0x2000, XpEnd = 0x4000, TimeErr = 0x8000;

    // display frame events, in CPU cycles from FCLK going high (1 ms = 20000 cycles)
    const int LeftStart = 60_000, LeftEnd = 160_000, FclkLow = 200_000, RightStart = 260_000, RightEnd = 360_000;
    /// <summary>The time the drawing procedure spends on one group of 8 rows (28 groups make about 2.8 ms, the documented time
    /// of an empty frame).</summary>
    const int GroupCycles = 2_000;
    /// <summary>How long SBOUT stays set after a group starts (56 µs).</summary>
    const int SbOutCycles = 1_120;

    [NonState] readonly Vb _vb;

    /// <summary>Video memory 00000h-3FFFFh.</summary>
    public readonly byte[] Vram = new byte[0x40000];

    // registers
    public ushort IntPnd, IntEnb;
    /// <summary>DPCTRL's stored bits: LOCK (10), SYNCE (9), RE (8), DISP (1).</summary>
    public ushort DpCtrl;
    public ushort BrtA, BrtB, BrtC, Rest, FrmCyc;
    /// <summary>XPCTRL's XPEN (bit 1).</summary>
    public bool XpEn;
    public int SbCmp;
    public readonly ushort[] Spt = new ushort[4];
    public readonly ushort[] Gplt = new ushort[4];
    public readonly ushort[] Jplt = new ushort[4];
    public ushort Bkcol;

    // display timeline
    long _frameAt;
    int _phase;
    bool _fclk;
    int _dpBsy;
    int _gameCounter;
    /// <summary>The frame buffer pair (0 / 1) the display shows; the drawing procedure draws into the other one.</summary>
    int _displayBuf;

    // drawing
    bool _drawing;
    int _drawBuf;
    int _drawGroup;
    long _drawNextAt = long.MaxValue;
    int _sbCount;
    long _sbOutUntil;
    bool _overtime;
    ushort _bkcolLatched;

    public Vip(Vb vb) => _vb = vb;

    /// <summary>When the next display frame starts (FCLK goes high).</summary>
    public long NextFrameAt => _phase == 0 ? _frameAt : _frameAt + Vb.CyclesPerFrame;

    /// <summary>The next display or drawing event.</summary>
    public long NextEventAt => Math.Min(_drawNextAt, _frameAt + PhaseOffset(_phase));

    static int PhaseOffset(int phase) => phase switch
    {
        0 => 0,
        1 => LeftStart,
        2 => LeftEnd,
        3 => FclkLow,
        4 => RightStart,
        5 => RightEnd,
        _ => Vb.CyclesPerFrame,
    };

    /// <summary>Some enabled interrupt is pending.</summary>
    public bool IrqPending => (IntPnd & IntEnb) != 0;

    public void PowerOn()
    {
        Array.Clear(Vram);
        IntPnd = 0;
        BrtA = BrtB = BrtC = Rest = FrmCyc = 0;
        Array.Clear(Spt); Array.Clear(Gplt); Array.Clear(Jplt);
        Bkcol = _bkcolLatched = 0;
        SbCmp = 0;
        Array.Clear(_eyes);
    }

    /// <summary>System Reset: display and drawing off, interrupts disabled; the display frame restarts now.</summary>
    public void Reset(long now)
    {
        IntEnb = 0;
        IntPnd = 0;
        DpCtrl = 0;
        XpEn = false;
        _frameAt = now;
        _phase = 0;
        _fclk = false;
        _dpBsy = 0;
        _gameCounter = 0;
        _displayBuf = 1;
        _drawBuf = 1;
        _drawing = false;
        _drawGroup = 0;
        _drawNextAt = long.MaxValue;
        _sbCount = 0;
        _sbOutUntil = 0;
        _overtime = false;
    }

    void Raise(int bits)
    {
        IntPnd |= (ushort)bits;
        if ((IntEnb & bits) != 0) _vb.UpdateIrq();
    }

    bool DisplayOn => (DpCtrl & 0x0202) == 0x0202;

    /// <summary>Runs the display and drawing events due at <paramref name="now"/>.</summary>
    public void Process(long now)
    {
        while (true)
        {
            long displayAt = _frameAt + PhaseOffset(_phase);
            if (_drawNextAt <= now && _drawNextAt <= displayAt) { DrawStep(); continue; }
            if (displayAt > now) break;
            switch (_phase)
            {
                case 0:
                    _fclk = true;
                    Raise(FrameStart);
                    if (_gameCounter == 0)
                    {
                        _gameCounter = FrmCyc & 15;
                        StartGameFrame(_frameAt);
                    }
                    else _gameCounter--;
                    break;
                case 1:
                    if (DisplayOn) _dpBsy = _displayBuf == 0 ? 1 : 4;
                    RenderEye(0);
                    break;
                case 2:
                    _dpBsy = 0;
                    if (DisplayOn) Raise(LfbEnd);
                    break;
                case 3:
                    _fclk = false;
                    break;
                case 4:
                    if (DisplayOn) _dpBsy = _displayBuf == 0 ? 2 : 8;
                    RenderEye(1);
                    break;
                case 5:
                    _dpBsy = 0;
                    if (DisplayOn) Raise(RfbEnd);
                    break;
            }
            if (++_phase == 6)
            {
                _phase = 0;
                _frameAt += Vb.CyclesPerFrame;
            }
        }
    }

    void StartGameFrame(long at)
    {
        Raise(GameStart);
        if (!XpEn) return;
        if (_drawing)
        {
            // the previous drawing is still going on
            _overtime = true;
            Raise(TimeErr);
            return;
        }
        _drawBuf ^= 1;
        _displayBuf = _drawBuf ^ 1;
        _drawing = true;
        _drawGroup = 0;
        _drawNextAt = at;
    }

    void DrawStep()
    {
        long at = _drawNextAt;
        if (_drawGroup < 28)
        {
            _sbCount = _drawGroup;
            _sbOutUntil = at + SbOutCycles;
            if (_drawGroup == SbCmp) Raise(SbHit);
            DrawGroup(_drawGroup, _drawBuf);
            // BKCOL takes effect after the first group of the next frame drawn
            if (_drawGroup == 0) _bkcolLatched = (ushort)(Bkcol & 3);
            _drawGroup++;
            _drawNextAt = at + GroupCycles;
        }
        else
        {
            _drawing = false;
            _drawNextAt = long.MaxValue;
            Raise(XpEnd);
        }
    }

    // ---------------------------------------------------------------- bus

    static int CharMirror(uint a)
    {
        // 78000h-7FFFFh: the four character tables one after another
        uint o = a - 0x78000;
        return (int)((o >> 13) * 0x8000 + 0x6000 + (o & 0x1FFF));
    }

    /// <summary>A CPU read of <paramref name="size"/> bytes at VIP address <paramref name="a"/> (aligned).</summary>
    public uint Read(uint a, int size)
    {
        a &= 0x7FFFF;
        if (a < 0x40000) return ReadVram((int)a, size);
        if (a >= 0x78000) return ReadVram(CharMirror(a), size);
        // the registers sit at 5F800h-5F87Fh; the rest of 5E000h-5FFFFh is unused
        if ((a & 0x7FF80) != 0x5F800) return 0;
        uint h = ReadReg(a & ~1u);
        return size switch
        {
            1 => (a & 1) != 0 ? h >> 8 : h & 0xFF,
            2 => h,
            _ => h | ReadReg(a + 2) << 16,
        };
    }

    uint ReadVram(int a, int size) => size switch
    {
        1 => Vram[a],
        2 => (uint)(Vram[a] | Vram[a + 1] << 8),
        _ => (uint)(Vram[a] | Vram[a + 1] << 8 | Vram[a + 2] << 16 | Vram[a + 3] << 24),
    };

    /// <summary>A CPU write of <paramref name="size"/> bytes (aligned).</summary>
    public void Write(uint a, uint v, int size)
    {
        a &= 0x7FFFF;
        int o;
        if (a < 0x40000) o = (int)a;
        else if (a >= 0x78000) o = CharMirror(a);
        else
        {
            if ((a & 0x7FF80) != 0x5F800) return;
            WriteReg(a, (ushort)v);
            if (size == 4) WriteReg(a + 2, (ushort)(v >> 16));
            return;
        }
        Vram[o] = (byte)v;
        if (size >= 2) Vram[o + 1] = (byte)(v >> 8);
        if (size == 4) { Vram[o + 2] = (byte)(v >> 16); Vram[o + 3] = (byte)(v >> 24); }
    }

    /// <summary>A byte write: memory takes the byte; a register takes a halfword (the source's low 16 bits at an even address,
    /// its low 8 bits shifted up at an odd one).</summary>
    public void WriteByte(uint a, uint v)
    {
        uint m = a & 0x7FFFF;
        if ((m & 0x7FF80) == 0x5F800)
        {
            if ((m & 1) == 0) WriteReg(m, (ushort)v);
            else WriteReg(m & ~1u, (ushort)((v & 0xFF) << 8));
        }
        else Write(a, v, 1);
    }

    uint ReadReg(uint a)
    {
        long now = _vb.Cpu.Cycles;
        return (a & 0x7E) switch
        {
            0x00 => IntPnd,
            0x02 => IntEnb,
            0x20 => (uint)((DpCtrl & 0x0702) | (_fclk ? 0x80 : 0) | 0x40 | _dpBsy << 2),
            0x24 => BrtA,
            0x26 => BrtB,
            0x28 => BrtC,
            0x2A => Rest,
            0x2E => FrmCyc,
            0x30 => Cta(now),
            0x40 => (uint)((now < _sbOutUntil ? 0x8000 : 0) | _sbCount << 8 | (_overtime ? 0x10 : 0)
                | (_drawing ? 4 << _drawBuf : 0) | (XpEn ? 2 : 0)),
            0x44 => 2,
            0x48 => Spt[0], 0x4A => Spt[1], 0x4C => Spt[2], 0x4E => Spt[3],
            0x60 => Gplt[0], 0x62 => Gplt[1], 0x64 => Gplt[2], 0x66 => Gplt[3],
            0x68 => Jplt[0], 0x6A => Jplt[1], 0x6C => Jplt[2], 0x6E => Jplt[3],
            0x70 => Bkcol,
            _ => 0,
        };
    }

    void WriteReg(uint a, ushort v)
    {
        switch (a & 0x7E)
        {
            case 0x02:
                IntEnb = (ushort)(v & 0xE01F);
                _vb.UpdateIrq();
                break;
            case 0x04:
                IntPnd &= (ushort)~v;
                _vb.UpdateIrq();
                break;
            case 0x22:
                DpCtrl = (ushort)(v & 0x0702);
                if ((v & 1) != 0)
                {
                    IntEnb &= unchecked((ushort)~(TimeErr | FrameStart | GameStart | RfbEnd | LfbEnd | ScanErr));
                    IntPnd &= unchecked((ushort)~(TimeErr | FrameStart | GameStart | RfbEnd | LfbEnd | ScanErr));
                    _vb.UpdateIrq();
                }
                break;
            case 0x24: BrtA = (ushort)(v & 0xFF); break;
            case 0x26: BrtB = (ushort)(v & 0xFF); break;
            case 0x28: BrtC = (ushort)(v & 0xFF); break;
            case 0x2A: Rest = (ushort)(v & 0xFF); break;
            case 0x2E: FrmCyc = (ushort)(v & 15); break;
            case 0x42:
                SbCmp = (v >> 8) & 31;
                XpEn = (v & 2) != 0;
                if ((v & 1) != 0)
                {
                    XpEn = false;
                    _drawing = false;
                    _drawNextAt = long.MaxValue;
                    _overtime = false;
                    IntEnb &= unchecked((ushort)~(TimeErr | XpEnd | SbHit));
                    IntPnd &= unchecked((ushort)~(TimeErr | XpEnd | SbHit));
                    _vb.UpdateIrq();
                }
                break;
            case 0x48: Spt[0] = (ushort)(v & 0x3FF); break;
            case 0x4A: Spt[1] = (ushort)(v & 0x3FF); break;
            case 0x4C: Spt[2] = (ushort)(v & 0x3FF); break;
            case 0x4E: Spt[3] = (ushort)(v & 0x3FF); break;
            case 0x60: Gplt[0] = (ushort)(v & 0xFC); break;
            case 0x62: Gplt[1] = (ushort)(v & 0xFC); break;
            case 0x64: Gplt[2] = (ushort)(v & 0xFC); break;
            case 0x66: Gplt[3] = (ushort)(v & 0xFC); break;
            case 0x68: Jplt[0] = (ushort)(v & 0xFC); break;
            case 0x6A: Jplt[1] = (ushort)(v & 0xFC); break;
            case 0x6C: Jplt[2] = (ushort)(v & 0xFC); break;
            case 0x6E: Jplt[3] = (ushort)(v & 0xFC); break;
            case 0x70: Bkcol = (ushort)(v & 3); break;
        }
    }

    /// <summary>Values a state could carry that the VIP indexes with.</summary>
    internal bool IsConsistent() => _phase is >= 0 and < 6 && _drawGroup is >= 0 and <= 28 && _drawBuf is 0 or 1 && _displayBuf is 0 or 1
        && SbCmp is >= 0 and < 32 && _dpBsy is >= 0 and < 16 && _sbCount is >= 0 and < 32;
}
