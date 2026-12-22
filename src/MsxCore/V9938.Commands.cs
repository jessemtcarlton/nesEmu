namespace MsxCore;

// The command engine (MSX2 Technical Handbook, "VDP commands"): R32-R45 hold SX, SY, DX, DY, NX, NY, CLR and ARG, R46 starts a
// command. The engine works one unit (a byte for the H commands and YMMM, a dot for the others) at a time in the CPU's time,
// each unit costing the CPU cycles that Grauw's measured throughput gives (per frame at 60 Hz with sprites on, sprites off, or
// the screen off; LINE, SRCH, PSET and POINT estimated: unverified). CPU transfers (HMMC, LMMC, LMCM) wait for the CPU with TR.
// Coordinates address VRAM as the screen mode's bitmap (all 128 KB: 1024 lines of GRAPHIC 4 / 5, 512 of 6 / 7); in the
// character modes as GRAPHIC 7 (unverified).
public sealed partial class V9938
{
    const int CmdStop = 0, CmdPoint = 4, CmdPset = 5, CmdSrch = 6, CmdLine = 7, CmdLmmv = 8, CmdLmmm = 9, CmdLmcm = 10, CmdLmmc = 11,
        CmdHmmv = 12, CmdHmmm = 13, CmdYmmm = 14, CmdHmmc = 15;

    bool _ce, _tr, _bd, _waiting;
    byte _s7;
    int _bx;
    int _cmd, _op;
    /// <summary>The engine's time in sixteenths of a CPU cycle.</summary>
    long _cmdAt;
    // the command's progress
    int _sx, _sy, _dx, _dy, _nx, _ny, _ax, _left, _rowsLeft, _err;
    int _dirX, _dirY;
    byte _data;

    /// <summary>Unit costs in sixteenths of a CPU cycle: [command][0 sprites on, 1 sprites off, 2 screen off].</summary>
    static readonly int[][] Costs = BuildCosts();

    static int[][] BuildCosts()
    {
        // bytes or dots per 60 Hz frame (59736 CPU cycles) at 212 lines: Grauw, "VDP commands speed"
        static int[] Per(double on, double off, double blank) => [(int)(59736 * 16 / on), (int)(59736 * 16 / off), (int)(59736 * 16 / blank)];
        var t = new int[16][];
        for (int i = 0; i < 16; i++) t[i] = Per(1344, 1488, 1776);
        t[CmdHmmv] = Per(5632, 5888, 7040);
        t[CmdHmmc] = Per(5632, 5888, 7040);
        t[CmdHmmm] = Per(2784, 3616, 3776);
        t[CmdYmmm] = Per(3168, 4832, 5120);
        t[CmdLmmv] = Per(1344, 1488, 1776);
        t[CmdLmmc] = Per(1344, 1488, 1776);
        t[CmdLmmm] = Per(976, 1312, 1344);
        t[CmdLmcm] = Per(976, 1312, 1344);
        t[CmdLine] = Per(1200, 1344, 1600);
        t[CmdSrch] = Per(1800, 2000, 2400);
        t[CmdPset] = Per(1344, 1488, 1776);
        t[CmdPoint] = Per(1344, 1488, 1776);
        return t;
    }

    int UnitCost => Costs[_cmd][!DisplayOn ? 2 : SpritesOff ? 1 : 0];

    void ResetCommand()
    {
        _ce = _tr = _bd = _waiting = false;
        _s7 = 0; _bx = 0; _cmd = 0; _op = 0; _cmdAt = 0;
    }

    int Reg16(int r) => Regs[r] | Regs[r + 1] << 8;
    void SetReg16(int r, int v) { Regs[r] = (byte)v; Regs[r + 1] = (byte)(v >> 8); }

    void CommandRegister(int r, byte v, long now)
    {
        Regs[r] = v;
        if (r == 44 && _ce && _waiting && _cmd is CmdLmmc or CmdHmmc)
        {
            _data = v;
            _tr = false;
            _waiting = false;
            _cmdAt = Math.Max(_cmdAt, now << 4);
        }
        if (r == 46) StartCommand(v, now);
    }

    // ------------------------------------------------------------------ the bitmap

    int ModeWidth => Mode switch { ScreenMode.Graphic5 or ScreenMode.Graphic6 => 512, _ => 256 };
    int DotsPerByte => Mode switch { ScreenMode.Graphic4 or ScreenMode.Graphic6 => 2, ScreenMode.Graphic5 => 4, _ => 1 };
    int DotMask => Mode switch { ScreenMode.Graphic5 => 3, ScreenMode.Graphic4 or ScreenMode.Graphic6 => 15, _ => 255 };

    int ByteAddress(int x, int y) => Mode switch
    {
        ScreenMode.Graphic4 => ((y & 1023) << 7) | ((x & 255) >> 1),
        ScreenMode.Graphic5 => ((y & 1023) << 7) | ((x & 511) >> 2),
        ScreenMode.Graphic6 => Interleave(((y & 511) << 8) | ((x & 511) >> 1)),
        ScreenMode.Graphic7 => Interleave(((y & 511) << 8) | (x & 255)),
        _ => ((y & 511) << 8 | (x & 255)) & 0x1FFFF,
    };

    int DotShift(int x) => Mode switch
    {
        ScreenMode.Graphic4 or ScreenMode.Graphic6 => (1 - (x & 1)) * 4,
        ScreenMode.Graphic5 => (3 - (x & 3)) * 2,
        _ => 0,
    };

    int GetDot(int x, int y) => (VramData[ByteAddress(x, y)] >> DotShift(x)) & DotMask;

    void SetDot(int x, int y, int src)
    {
        int mask = DotMask;
        src &= mask;
        if ((_op & 8) != 0 && src == 0) return;
        int a = ByteAddress(x, y), sh = DotShift(x);
        int dst = (VramData[a] >> sh) & mask;
        int v = (_op & 7) switch
        {
            0 => src,
            1 => src & dst,
            2 => src | dst,
            3 => src ^ dst,
            4 => ~src & mask,
            _ => dst,
        };
        VramData[a] = (byte)((VramData[a] & ~(mask << sh)) | (v & mask) << sh);
    }

    // ------------------------------------------------------------------ running

    void StartCommand(byte v, long now)
    {
        _cmd = v >> 4;
        _op = v & 15;
        _bd = false;
        _tr = false;
        _waiting = false;
        byte arg = Regs[45];
        _dirX = (arg & 4) != 0 ? -1 : 1;
        _dirY = (arg & 8) != 0 ? -1 : 1;
        _sx = Reg16(32) & 511; _sy = Reg16(34) & 1023;
        _dx = Reg16(36) & 511; _dy = Reg16(38) & 1023;
        _nx = Reg16(40) & 1023; _ny = Reg16(42) & 1023;
        _cmdAt = (now << 4) + 16 * 16;
        bool bytes = _cmd is CmdHmmv or CmdHmmm or CmdYmmm or CmdHmmc;
        int width = ModeWidth;
        if (bytes)
        {
            // byte commands: X in dots, the low bits ignored; NX in dots (0 = the whole width, unverified)
            int dpb = DotsPerByte;
            _sx -= _sx % dpb; _dx -= _dx % dpb;
            _nx = _nx == 0 ? width : _nx;
            _nx = Math.Max(1, _nx / dpb);
        }
        else if (_cmd != CmdLine) _nx = _nx == 0 ? width : _nx;
        if (_cmd != CmdLine && _ny == 0) _ny = 1024;
        _rowsLeft = _ny;
        _left = _nx;
        _ax = 0;
        switch (_cmd)
        {
            case CmdStop: _ce = false; Regs[46] &= 0x0F; return;
            case CmdLine: _err = 0; _left = (_nx & 1023) + 1; break;
            case CmdLmmc: case CmdHmmc: _data = Regs[44]; break;
            case CmdLmcm: break;
            case CmdSrch: _ax = _sx; break;
            case CmdYmmm: _left = 0; break;
        }
        _ce = true;
    }

    /// <summary>Runs the engine up to CPU cycle <paramref name="now"/>.</summary>
    void SyncCommand(long now)
    {
        if (!_ce) return;
        long until = now << 4;
        if (_waiting) { _cmdAt = Math.Max(_cmdAt, until); return; }
        while (_ce && !_waiting && _cmdAt <= until)
        {
            Unit();
            _cmdAt += UnitCost;
        }
    }

    /// <summary>Finishes the command now (the BIOS's drawing routines, which wait for it).</summary>
    public void FinishCommand()
    {
        int guard = 1 << 21;
        while (_ce && !_waiting && guard-- > 0) Unit();
        if (_waiting && _cmd == CmdLmcm) { _ce = false; Regs[46] &= 0x0F; }
    }

    /// <summary>Runs a CPU transfer until it wants its next byte (the BIOS's BLTVM).</summary>
    public void FinishTransfer()
    {
        int guard = 1 << 21;
        while (_ce && !_waiting && guard-- > 0) Unit();
    }

    void End()
    {
        _ce = false;
        _tr = false;
        _waiting = false;
        Regs[46] &= 0x0F;
        // SY and DY where the command stopped, NY the rows not done (Table 4.7)
        if (_cmd is CmdHmmc or CmdYmmm or CmdHmmm or CmdHmmv or CmdLmmc or CmdLmmm or CmdLmmv or CmdLine) SetReg16(38, _dy & 1023);
        if (_cmd is CmdYmmm or CmdHmmm or CmdLmcm or CmdLmmm) SetReg16(34, _sy & 1023);
        if (_cmd is not (CmdLine or CmdSrch or CmdPset or CmdPoint)) SetReg16(42, _rowsLeft & 1023);
    }

    /// <summary>Moves to the next row; ends the command after the last.</summary>
    void NextRow()
    {
        _ax = 0;
        _left = _nx;
        _sy = (_sy + _dirY) & 1023;
        _dy = (_dy + _dirY) & 1023;
        if (--_rowsLeft <= 0) End();
    }

    void Unit()
    {
        int width = ModeWidth;
        switch (_cmd)
        {
            case CmdPset:
                SetDot(_dx, _dy, Regs[44]);
                End();
                return;
            case CmdPoint:
                _s7 = (byte)GetDot(_sx, _sy);
                Regs[44] = _s7;
                End();
                return;
            case CmdSrch:
                {
                    bool equal = GetDot(_ax, _sy) == (Regs[44] & DotMask);
                    bool stopOnDifferent = (Regs[45] & 2) != 0;
                    if (equal != stopOnDifferent) { _bd = true; _bx = _ax; End(); return; }
                    _ax += _dirX;
                    if (_ax < 0 || _ax >= width) { _bd = false; End(); }
                    return;
                }
            case CmdLine:
                {
                    SetDot(_dx, _dy, Regs[44]);
                    if (--_left <= 0) { End(); return; }
                    bool majY = (Regs[45] & 1) != 0;
                    int maj = Math.Max(1, _nx), min = _ny;
                    _err += min;
                    bool step = _err * 2 >= maj;
                    if (step) _err -= maj;
                    if (majY) { _dy = (_dy + _dirY) & 1023; if (step) _dx = (_dx + _dirX) & 511; }
                    else { _dx = (_dx + _dirX) & 511; if (step) _dy = (_dy + _dirY) & 1023; }
                    return;
                }
            case CmdLmmv: case CmdLmmm: case CmdLmmc: case CmdLmcm:
                {
                    int x = (_cmd == CmdLmcm ? _sx : _dx) + _ax * _dirX;
                    int srcX = _sx + _ax * _dirX;
                    if (x < 0 || x >= width || (_cmd == CmdLmmm && (srcX < 0 || srcX >= width))) { NextRow(); return; }
                    switch (_cmd)
                    {
                        case CmdLmmv: SetDot(x, _dy, Regs[44]); break;
                        case CmdLmmm: SetDot(x, _dy, GetDot(srcX, _sy)); break;
                        case CmdLmmc: SetDot(x, _dy, _data); break;
                        case CmdLmcm:
                            _s7 = (byte)GetDot(x, _sy);
                            Regs[44] = _s7;
                            break;
                    }
                    _ax++;
                    if (--_left <= 0) NextRow();
                    if (_ce && _cmd is CmdLmmc or CmdLmcm) { _tr = true; _waiting = true; }
                    return;
                }
            case CmdHmmv: case CmdHmmm: case CmdHmmc:
                {
                    int dpb = DotsPerByte;
                    int x = _dx + _ax * _dirX * dpb, srcX = _sx + _ax * _dirX * dpb;
                    if (x < 0 || x >= width || (_cmd == CmdHmmm && (srcX < 0 || srcX >= width))) { NextRow(); return; }
                    byte v = _cmd switch { CmdHmmv => Regs[44], CmdHmmc => _data, _ => VramData[ByteAddress(srcX, _sy)] };
                    VramData[ByteAddress(x, _dy)] = v;
                    _ax++;
                    if (--_left <= 0) NextRow();
                    if (_ce && _cmd == CmdHmmc) { _tr = true; _waiting = true; }
                    return;
                }
            case CmdYmmm:
                {
                    // from DX to the screen's edge in the direction DIX, rows SY -> DY
                    int dpb = DotsPerByte;
                    int x = _dx + _ax * _dirX * dpb;
                    if (x < 0 || x >= width)
                    {
                        _ax = 0;
                        _sy = (_sy + _dirY) & 1023;
                        _dy = (_dy + _dirY) & 1023;
                        if (--_rowsLeft <= 0) End();
                        return;
                    }
                    VramData[ByteAddress(x, _dy)] = VramData[ByteAddress(x, _sy)];
                    _ax++;
                    return;
                }
            default:
                End();
                return;
        }
    }
}
