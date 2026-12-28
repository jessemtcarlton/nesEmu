using NesCore;

namespace CommodoreCore;

/// <summary>
/// The MOS 6567 / 6569 VIC-II video chip of the Commodore 64, cycle by cycle after Christian Bauer's article "The MOS 6567/6569
/// video controller (VIC-II) and its application in the Commodore 64" (docs/cleanroom/COMMODORE-VICII.md): the hard-wired
/// schedule of memory accesses in every line (sprite pointers and data, DRAM refresh, video matrix and graphics fetches), Bad
/// Lines that stop the CPU, the display / idle state machine (VC, VCBASE, RC, VMLI), the five graphics modes and the three
/// invalid ones, eight sprites with their DMA / expansion / MC logic, priorities and collisions, the border flip-flops (so the
/// border tricks work), raster, collision and light pen interrupts.
/// </summary>
/// <remarks>
/// <para><b>Timing.</b> <see cref="Tick"/> is one Φ2 cycle. Cycles are numbered from 1 as in Bauer's diagrams (cycle 1 is the
/// one in which RASTER steps and the raster interrupt fires). In the first half of each cycle the VIC reads memory through
/// <see cref="Bus"/>; in the second half it reads only when it has taken the bus from the CPU (c-accesses on a Bad Line,
/// sprite data).</para>
/// <para><b>Wiring.</b> Call <see cref="Tick"/> once per CPU cycle, before the CPU's access of that cycle, and let a register
/// write made by the CPU in cycle N count from cycle N+1 on (the chip samples its registers at the start of a cycle). After
/// <see cref="Tick"/> the CPU's RDY for that same cycle is <see cref="Ba"/>. <see cref="Mos6502Core"/>'s CPU tests RDY before it
/// calls the bus, so tick the VIC for cycle N+1 at the end of the bus callback of cycle N and set <c>cpu.Rdy = vic.Ba</c>
/// there. RDY only stops reads (the 6510 finishes up to three writes after BA falls, which is why BA falls three cycles before
/// the VIC needs the bus). While the CPU is held its read is not performed (Bauer 2.4.3: the "p" cycles are "only performed
/// if they are write accesses"): its address is on the bus while <see cref="Aec"/> is true, but the machine must not give the
/// held cycles a read's side effects (I/O registers that clear on a read), only the read made once RDY is high again.</para>
/// </remarks>
public sealed partial class VicII
{
    /// <summary>The colours, from Philip "Pepto" Timmermann's measurements ("Calculating the colors of the VIC-II", 2001),
    /// as 0xAARRGGBB.</summary>
    public static readonly uint[] Palette =
    [
        0xFF000000, 0xFFFFFFFF, 0xFF68372B, 0xFF70A4B2, 0xFF6F3D86, 0xFF588D43, 0xFF352879, 0xFFB8C76F,
        0xFF6F4F25, 0xFF433900, 0xFF9A6759, 0xFF444444, 0xFF6C6C6C, 0xFF9AD284, 0xFF6C5EB5, 0xFF959595,
    ];

    // first-phase access of each cycle (0: an idle access to 3FFFh)
    const byte A1Refresh = 1, A1G = 2, A1Pointer = 8, A1Sprite = 16;
    // second-phase access of each cycle
    const byte A2None = 0, A2C = 1, A2SpriteFirst = 8, A2SpriteLast = 16;

    [NonState] readonly VicIIModel _model;
    [NonState] readonly int _cyclesPerLine, _linesPerFrame, _xWrap;
    /// <summary>The cycle of sprite 0's pointer fetch: also when MC is loaded, sprite display starts and RC / VCBASE are
    /// updated ("cycle 58" on the 6569).</summary>
    [NonState] readonly int _lineEndCycle;
    /// <summary>The first raster line of the vertical blanking interval: the picture is complete when it starts.</summary>
    [NonState] readonly int _vblankLine;
    // per cycle (index 1..cycles per line): the accesses, the sprites whose BA window covers it, the X counter at its start
    [NonState] readonly byte[] _phase1, _phase2, _spriteBa;
    [NonState] readonly int[] _xCounter;
    [NonState] IVicIIBus _bus = OpenBus.Instance;

    // where the beam is
    int _cycle, _line;
    // RASTER as the CPU reads it (one cycle late at the start of line 0)
    int _raster;

    // the display logic (Bauer 3.7)
    int _vc, _vcBase, _rc, _vmli, _refresh;
    bool _displayState, _badLine, _denSeen;
    /// <summary>The video matrix / colour line: 12-bit c-data (colour in bits 8-11).</summary>
    readonly ushort[] _matrix = new ushort[64];

    // the bus
    int _baLowRun;
    bool _ba = true, _aec = true;

    /// <summary>The byte the VIC read in the first half of the last cycle: what the CPU sees when it reads an address nothing
    /// drives (open I/O, the colour RAM's upper nibble on most boards).</summary>
    public byte LastBusValue;

    /// <summary>The last byte on the CPU's data bus, which the machine may keep current. Only the three c-accesses after BA
    /// falls in the middle of a line use it: the VIC does not own the bus yet, reads FFh as the character and gets the low
    /// nibble of the CPU's byte through the colour RAM switch as the colour (Bauer 3.14.6).</summary>
    public byte CpuData = 0xFF;

    /// <summary>Set when a picture is complete (at the start of vertical blanking); the machine clears it.</summary>
    public bool FrameReady;

    public VicII(VicIIModel model)
    {
        _model = model;
        int firstVisibleX, fullWidth;
        int[] pointerCycle = new int[8];
        switch (model)
        {
            case VicIIModel.Ntsc6567R56A:
                _cyclesPerLine = 64; _linesPerFrame = 262; _xWrap = 0x200; _lineEndCycle = 59; _vblankLine = 13;
                firstVisibleX = 0x1E8; fullWidth = 412; _fullTop = 41; _fullHeight = 234; _normalHeight = 234; _normalTop = 41;
                break;
            case VicIIModel.Ntsc6567R8:
                _cyclesPerLine = 65; _linesPerFrame = 263; _xWrap = 0x200; _lineEndCycle = 60; _vblankLine = 13;
                firstVisibleX = 0x1E8; fullWidth = 420; _fullTop = 41; _fullHeight = 235; _normalHeight = 235; _normalTop = 41;
                break;
            default:
                _cyclesPerLine = 63; _linesPerFrame = 312; _xWrap = 0x1F8; _lineEndCycle = 58; _vblankLine = 300;
                firstVisibleX = 0x1E0; fullWidth = 404; _fullTop = 16; _fullHeight = 284; _normalHeight = 272; _normalTop = 16;
                break;
        }
        _fullX = firstVisibleX; _fullWidth = fullWidth;
        // sprites 3-7 fetch in cycles 1-10, sprites 0-2 at the end of the line from the "cycle 58" slot on (Bauer 3.6.3)
        for (int n = 0; n < 3; n++) pointerCycle[n] = _lineEndCycle + 2 * n;
        for (int n = 3; n < 8; n++) pointerCycle[n] = 1 + 2 * (n - 3);

        int len = _cyclesPerLine + 1;
        _phase1 = new byte[len]; _phase2 = new byte[len]; _spriteBa = new byte[len];
        _xCounter = new int[len]; _xStart = new int[len]; _xLength = new int[len]; _pixelIndex = new int[len];
        _borderCompare = new bool[len];
        for (int c = 11; c <= 15; c++) _phase1[c] = A1Refresh;
        for (int c = 16; c <= 55; c++) _phase1[c] = A1G;
        for (int c = 15; c <= 54; c++) _phase2[c] = A2C;
        for (int n = 0; n < 8; n++)
        {
            int p = pointerCycle[n];
            _phase1[p] = (byte)(A1Pointer + n);
            _phase2[p] = (byte)(A2SpriteFirst + n);
            _phase1[p + 1] = (byte)(A1Sprite + n);
            _phase2[p + 1] = (byte)(A2SpriteLast + n);
            // BA falls three cycles before the first s-access and rises after the last
            for (int c = p - 3; c <= p + 1; c++) _spriteBa[Wrap(c)] |= (byte)(1 << n);
        }

        // the X counter at the start of each cycle: 8 pixels a cycle from "the first X coordinate of a line"; the 6567R8 holds
        // it for one cycle in the horizontal blanking to fill its 65th cycle (512 X values in 520 pixel times)
        for (int c = 1; c <= _cyclesPerLine; c++)
        {
            int steps = model == VicIIModel.Ntsc6567R8 && c >= 64 ? c - 2 : c - 1;
            _xCounter[c] = (0x19C - (model == VicIIModel.Pal6569 ? 8 : 0) + 8 * steps) % _xWrap;
        }
        // cycle c shows the pixels from the previous cycle's X to its own (see the Render partial)
        int index = 0;
        for (int c = 1; c <= _cyclesPerLine; c++)
        {
            int from = _xCounter[c == 1 ? _cyclesPerLine : c - 1], to = _xCounter[c];
            _xStart[c] = from;
            _xLength[c] = (to - from + _xWrap) % _xWrap;
            _pixelIndex[c] = index;
            index += _xLength[c];
            foreach (int cmp in (ReadOnlySpan<int>)[0x18, 0x1F, 0x14F, 0x158])
                if ((cmp - from + _xWrap) % _xWrap < _xLength[c]) _borderCompare[c] = true;
        }
        SetFrameWindow();
        Reset();
    }

    int Wrap(int cycle) => cycle < 1 ? cycle + _cyclesPerLine : cycle > _cyclesPerLine ? cycle - _cyclesPerLine : cycle;

    /// <summary>Which chip this is.</summary>
    public VicIIModel Model => _model;
    /// <summary>Cycles in a raster line (63, 64 or 65).</summary>
    public int CyclesPerLine => _cyclesPerLine;
    /// <summary>Raster lines in a frame (312, 262 or 263).</summary>
    public int LinesPerFrame => _linesPerFrame;

    /// <summary>Where the VIC fetches from; the machine sets it once.</summary>
    public IVicIIBus Bus
    {
        get => _bus;
        set => _bus = value ?? OpenBus.Instance;
    }

    /// <summary>The raster line of the cycle last ticked (lines start at the raster interrupt, Bauer 3.6.3).</summary>
    public int Line => _line;
    /// <summary>The cycle last ticked, 1 to <see cref="CyclesPerLine"/>.</summary>
    public int Cycle => _cycle;
    /// <summary>RASTER as the CPU reads it ($D012 and bit 7 of $D011): in cycle 1 of line 0 it still holds the last line.</summary>
    public int Raster => _raster;

    /// <summary>BA in the cycle last ticked: false when the VIC needs the bus now or within three cycles. The CPU's RDY.</summary>
    public bool Ba => _ba;
    /// <summary>AEC in the second half of the cycle last ticked: false when the VIC reads in Φ2 and the CPU is off the bus.</summary>
    public bool Aec => _aec;
    /// <summary>The VIC's /IRQ output, active (true) while a flagged interrupt is enabled.</summary>
    public bool Irq => (_irqLatch & _irqEnable & 0x0F) != 0;

    /// <summary>Power-on / reset: registers cleared, the beam at the end of the last line so the next cycle starts line 0.</summary>
    public void Reset()
    {
        ResetRegisters();
        ResetSprites();
        _cycle = _cyclesPerLine; _line = _linesPerFrame - 1; _raster = _line;
        _vc = _vcBase = _rc = _vmli = 0; _refresh = 0xFF;
        _displayState = _badLine = _denSeen = false;
        Array.Clear(_matrix);
        _baLowRun = 0; _ba = _aec = true;
        LastBusValue = 0xFF; CpuData = 0xFF;
        FrameReady = false;
        ResetRender();
    }

    /// <summary>One Φ2 cycle: the pixels of the cycle, the display and sprite logic due in it, BA / AEC and the VIC's reads.</summary>
    public void Tick()
    {
        if (++_cycle > _cyclesPerLine)
        {
            _cycle = 1;
            if (++_line == _linesPerFrame) _line = 0;
            StartLine();
        }
        else if (_cycle == 2 && _line == 0)
        {
            // line 0 steps RASTER (and compares it) one cycle late
            _raster = 0;
            CheckRaster();
        }

        Render();

        // the Bad Line Condition is sampled at the start of every cycle (Bauer 3.5)
        if (_raster == 0x30 && (_ctrl1 & 0x10) != 0) _denSeen = true;
        _badLine = _denSeen && _raster >= 0x30 && _raster <= 0xF7 && (_raster & 7) == (_ctrl1 & 7);
        if (_badLine) _displayState = true;

        int cycle = _cycle;
        if (cycle == 14)
        {
            _vc = _vcBase;
            _vmli = 0;
            if (_badLine) _rc = 0;
        }
        else if (cycle == _lineEndCycle)
        {
            if (_rc == 7)
            {
                _vcBase = _vc;
                if (!_badLine) _displayState = false;
            }
            if (_displayState) _rc = (_rc + 1) & 7;
        }
        else if (cycle == _cyclesPerLine)
        {
            // the vertical border flip-flop's once-a-line check (Bauer 3.9, rules 2 and 3)
            if (_raster == ((_ctrl1 & 0x08) != 0 ? 0xFB : 0xF7)) _verticalBorder = true;
            else if (_raster == ((_ctrl1 & 0x08) != 0 ? 0x33 : 0x37) && (_ctrl1 & 0x10) != 0) _verticalBorder = false;
        }
        SpriteEvents(cycle);

        bool baLow = (_badLine && cycle >= 12 && cycle <= 54) || (_spriteBa[cycle] & _spriteDma) != 0;
        _baLowRun = baLow ? _baLowRun + 1 : 0;
        _ba = !baLow;
        // AEC stays low in Φ2 only once BA has been low for three whole cycles
        bool own = _baLowRun >= 4;
        _aec = true;

        // first phase
        byte a1 = _phase1[cycle];
        byte value;
        if (a1 == A1G) value = GraphicsAccess();
        else
        {
            _gFetched = false;
            if (a1 == A1Refresh)
            {
                value = _bus.VicRead(0x3F00 | _refresh);
                _refresh = (_refresh - 1) & 0xFF;
            }
            else if (a1 >= A1Sprite) value = SpriteAccess(a1 - A1Sprite, true, 1);
            else if (a1 >= A1Pointer)
            {
                int n = a1 - A1Pointer;
                value = _bus.VicRead(((_memPtr & 0xF0) << 6) | 0x3F8 | n);
                _spritePointer[n] = value;
                _spriteArmed &= (byte)~(1 << n); // a line not shown by its sprite's next pointer fetch is lost
            }
            else value = _bus.VicRead(0x3FFF);
        }
        LastBusValue = value;

        // second phase: only with the bus taken from the CPU (or, in the three cycles before that, FFh off the open bus)
        byte a2 = _phase2[cycle];
        if (a2 == A2C)
        {
            if (_badLine)
            {
                int d, color;
                if (own)
                {
                    _aec = false;
                    d = _bus.VicRead(((_memPtr & 0xF0) << 6) | _vc);
                    color = _bus.ColorRead(_vc) & 0x0F;
                }
                else
                {
                    d = 0xFF;
                    color = CpuData & 0x0F;
                }
                _matrix[_vmli] = (ushort)(color << 8 | d);
            }
        }
        else if (a2 != A2None)
        {
            bool last = a2 >= A2SpriteLast;
            int n = last ? a2 - A2SpriteLast : a2 - A2SpriteFirst;
            if ((_spriteDma & (1 << n)) != 0)
            {
                if (own) _aec = false;
                SpriteAccess(n, own, last ? 2 : 0);
            }
        }
    }

    /// <summary>Cycle 1 of a line: RASTER steps (not on line 0, which does it in cycle 2), the raster compare, the frame
    /// bookkeeping.</summary>
    void StartLine()
    {
        if (_line == 0)
        {
            _vcBase = 0;
            _refresh = 0xFF;
            _denSeen = false;
        }
        else
        {
            _raster = _line;
            CheckRaster();
        }
        if (_line == _vblankLine)
        {
            FrameReady = true;
            _lightPenTriggered = false; // one light pen edge per frame (Bauer 3.11)
        }
    }

    /// <summary>The g-access of cycles 16-55 (Bauer 3.7.3): character, bitmap or the idle address.</summary>
    byte GraphicsAccess()
    {
        int addr;
        ushort c;
        if (_displayState)
        {
            c = _matrix[_vmli];
            addr = (_ctrl1 & 0x20) != 0
                ? ((_memPtr & 0x08) << 10) | (_vc << 3) | _rc
                : ((_memPtr & 0x0E) << 10) | ((c & 0xFF) << 3) | _rc;
            _vc = (_vc + 1) & 0x3FF;
            _vmli = (_vmli + 1) & 0x3F;
        }
        else
        {
            c = 0;
            addr = 0x3FFF;
        }
        if ((_ctrl1 & 0x40) != 0) addr &= 0x39FF; // ECM holds address lines 9 and 10 low
        byte g = _bus.VicRead(addr);
        _gFetched = true;
        _gFetchData = g;
        _gFetchColor = c;
        return g;
    }

    sealed class OpenBus : IVicIIBus
    {
        public static readonly OpenBus Instance = new();
        public byte VicRead(int address) => 0xFF;
        public byte ColorRead(int address) => 0x0F;
    }
}
