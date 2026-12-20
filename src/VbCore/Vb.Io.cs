using NesCore;

namespace VbCore;

// The miscellaneous hardware at 02000000h (registers 4 bytes apart, mirrored every 40h): the communication port with nothing
// plugged in, the game pad's serial interface, the timer and the wait controller.
public sealed partial class Vb
{
    /// <summary>The timer's tick: 20 µs.</summary>
    const int TickCycles = CpuClock / 50_000;
    /// <summary>A hardware game pad read: 16 bits at 31.25 kHz (512 µs).</summary>
    const int PadReadCycles = CpuClock / 1_000_000 * 512;
    /// <summary>A link transfer: 8 bits at 50 kHz (160 µs).</summary>
    const int LinkCycles = CpuClock / 1_000_000 * 160;

    // communication port
    byte _ccr, _ccsr, _cdtr, _cdrr;
    bool _linkIrq, _ccsrIrq;
    long _linkDoneAt = long.MaxValue;

    // game pad
    ushort _pad;
    byte _scr;
    ushort _padData;
    long _padDoneAt = long.MaxValue;
    bool _padIrq;
    [NonState] bool _polled;

    // timer
    ushort _timerCounter, _timerReload;
    byte _tcr;
    bool _zStat, _timerIrq;
    int _tick;
    long _timerNextAt;

    // wait controller
    byte _wcr;

    /// <summary>The last frame never read the game pad.</summary>
    public bool LagFrame => !_polled;

    /// <summary>The pad's buttons in <see cref="VbInputLayout"/> bit order.</summary>
    public ushort Buttons
    {
        get => _pad;
        set => _pad = (ushort)(value & 0x3FFF);
    }

    void ResetIo(long now)
    {
        _ccr = 0;
        _ccsr = 0x9F; // every field set: interrupt inhibited, level, signal and write bits high, so read and sample are high
        _cdtr = _cdrr = 0;
        _linkIrq = _ccsrIrq = false;
        _linkDoneAt = long.MaxValue;
        _scr = 0;
        _padData = 0;
        _padDoneAt = long.MaxValue;
        _padIrq = false;
        _timerCounter = 0xFFFF;
        _timerReload = 0;
        _tcr = 0;
        _zStat = _timerIrq = false;
        _tick = 0;
        _timerNextAt = now + TickCycles;
        _wcr = 0;
    }

    /// <summary>The data register bits of the pad (Game Pad, Data Registers): the buttons where the pad sends them, and the
    /// signature bit (1) a standard pad always sets; the low-battery bit (0) stays clear.</summary>
    ushort PadBits()
    {
        int b = _pad, r = 0x0002;
        if ((b & VbInputLayout.LeftUp) != 0) r |= 1 << 11;
        if ((b & VbInputLayout.LeftDown) != 0) r |= 1 << 10;
        if ((b & VbInputLayout.LeftLeft) != 0) r |= 1 << 9;
        if ((b & VbInputLayout.LeftRight) != 0) r |= 1 << 8;
        if ((b & VbInputLayout.RightUp) != 0) r |= 1 << 6;
        if ((b & VbInputLayout.RightDown) != 0) r |= 1 << 15;
        if ((b & VbInputLayout.RightLeft) != 0) r |= 1 << 14;
        if ((b & VbInputLayout.RightRight) != 0) r |= 1 << 7;
        if ((b & VbInputLayout.A) != 0) r |= 1 << 2;
        if ((b & VbInputLayout.B) != 0) r |= 1 << 3;
        if ((b & VbInputLayout.L) != 0) r |= 1 << 5;
        if ((b & VbInputLayout.R) != 0) r |= 1 << 4;
        if ((b & VbInputLayout.Start) != 0) r |= 1 << 12;
        if ((b & VbInputLayout.Select) != 0) r |= 1 << 13;
        return (ushort)r;
    }

    uint ReadMisc(uint a) => ((a >> 2) & 0xF) switch
    {
        // unused bits read as set; C-Start and HW-SI always read set, Z-Stat-Clr too
        0 => (uint)(0x6D | (_ccr & 0x90) | (_linkDoneAt != long.MaxValue ? 2 : 0)),
        1 => (uint)(0x60 | (_ccsr & 0x9F)),
        2 => _cdtr,
        3 => _cdrr,
        4 => (uint)(_padData & 0xFF),
        5 => (uint)(_padData >> 8),
        6 => (uint)(_timerCounter & 0xFF),
        7 => (uint)(_timerCounter >> 8),
        8 => (uint)(0xE4 | (_tcr & 0x19) | (_zStat ? 2 : 0)),
        9 => (uint)(0xFC | _wcr),
        10 => (uint)(0x4C | (_scr & 0xB1) | (_padDoneAt != long.MaxValue ? 2 : 0)),
        _ => 0,
    };

    void WriteMisc(uint a, byte v)
    {
        switch ((a >> 2) & 0xF)
        {
            case 0: WriteCcr(v); break;
            case 1: WriteCcsr(v); break;
            case 2: _cdtr = v; break;
            case 6: WriteTimerCounter((ushort)((_timerReload & 0xFF00) | v)); break;
            case 7: WriteTimerCounter((ushort)((_timerReload & 0x00FF) | v << 8)); break;
            case 8: WriteTcr(v); break;
            case 9: _wcr = (byte)(v & 3); break;
            case 10: WriteScr(v); break;
        }
    }

    // ---------------------------------------------------------------- communication port

    void WriteCcr(byte v)
    {
        _ccr = (byte)(v & 0x90);
        if ((v & 0x80) != 0 && _linkIrq) { _linkIrq = false; UpdateIrq(); }
        // C-Start with the internal clock and no partner: a peerless transfer that completes after 8 bits; with the external
        // clock it waits for a partner that never comes
        if ((v & 0x04) != 0 && _linkDoneAt == long.MaxValue && (v & 0x10) == 0)
        {
            _linkDoneAt = Cpu.Cycles + LinkCycles;
            Reschedule();
        }
    }

    void WriteCcsr(byte v)
    {
        // CC-Rd follows CC-Wr (a missing partner counts as one configured the same way)
        _ccsr = (byte)((v & 0x9A) | (_ccsr & 0x04) | ((v >> 1) & 1));
        if ((v & 0x80) != 0 && _ccsrIrq) { _ccsrIrq = false; UpdateIrq(); }
    }

    void FinishLink()
    {
        _linkDoneAt = long.MaxValue;
        _cdrr = 0xFF;
        // CC-Smp = CC-Sig AND CC-Rd
        int smp = (_ccsr >> 3) & _ccsr & 1;
        _ccsr = (byte)((_ccsr & ~0x04) | smp << 2);
        if ((_ccr & 0x80) == 0) _linkIrq = true;
        if ((_ccsr & 0x80) == 0 && smp == ((_ccsr >> 4) & 1)) _ccsrIrq = true;
        UpdateIrq();
    }

    // ---------------------------------------------------------------- game pad

    void WriteScr(byte v)
    {
        byte old = _scr;
        _scr = (byte)(v & 0xB1);
        if ((v & 0x80) != 0 && _padIrq) { _padIrq = false; UpdateIrq(); }
        if ((v & 0x01) != 0 && _padDoneAt != long.MaxValue) _padDoneAt = long.MaxValue;
        else if ((v & 0x04) != 0 && _padDoneAt == long.MaxValue)
        {
            _padDoneAt = Cpu.Cycles + PadReadCycles;
            _polled = true;
            Reschedule();
        }
        // a software read (latch with Para/Si, then 16 clock pulses on Soft-Ck): the data registers are only defined after the
        // 16th bit, so they simply take the pad's state on every clock edge
        if ((v & 0x20) != 0 || ((old ^ v) & 0x10) != 0)
        {
            _padData = PadBits();
            _polled = true;
        }
    }

    void FinishPadRead()
    {
        _padDoneAt = long.MaxValue;
        _padData = PadBits();
        // the key input interrupt: some bit of 15-4 set and none of 3-1 (never with a standard pad, whose signature bit is set)
        if ((_scr & 0x80) == 0 && (_padData & 0xFFF0) != 0 && (_padData & 0x000E) == 0)
        {
            _padIrq = true;
            UpdateIrq();
        }
    }

    // ---------------------------------------------------------------- timer

    /// <summary>Every 20 µs the tick counter moves on (modulo 5); the counter steps every tick (20 µs mode) or when the tick
    /// counter wraps (100 µs mode).</summary>
    void RunTimer(long now)
    {
        while (_timerNextAt <= now)
        {
            _timerNextAt += TickCycles;
            _tick = _tick == 4 ? 0 : _tick + 1;
            if ((_tcr & 1) != 0 && ((_tcr & 0x10) != 0 || _tick == 0)) StepTimer();
        }
    }

    /// <summary>One count: the counter reloads after it has been zero for one interval, so a period is reload + 1 counts.</summary>
    void StepTimer()
    {
        if (_timerCounter == 0) _timerCounter = _timerReload;
        else if (--_timerCounter == 0) TimerZero();
    }

    void TimerZero()
    {
        _zStat = true;
        if ((_tcr & 0x08) != 0)
        {
            _timerIrq = true;
            UpdateIrq();
        }
    }

    void WriteTimerCounter(ushort v)
    {
        bool wasNonZero = _timerCounter != 0;
        _timerReload = v;
        _timerCounter = v;
        _tick = 0;
        _timerNextAt = Cpu.Cycles + TickCycles;
        Reschedule();
        if (wasNonZero && v == 0 && (_tcr & 1) != 0) TimerZero();
    }

    void WriteTcr(byte v)
    {
        bool wasEnabled = (_tcr & 1) != 0;
        bool fast = (_tcr & 0x10) != 0;
        _tcr = (byte)(v & 0x19);
        if (!fast && (v & 0x10) != 0 && _tick != 0 && (v & 1) != 0) StepTimer();
        if ((v & 0x04) != 0)
        {
            // Z-Stat-Clr: the zero status stays while an enabled timer sits at zero (Timer Control); the request itself is the
            // edge of the counter reaching zero and is acknowledged either way, or a handler would be re-entered until the reload
            if (_timerCounter != 0 || !wasEnabled) _zStat = false;
            _timerIrq = false;
        }
        if ((v & 0x08) == 0) _timerIrq = false;
        UpdateIrq();
    }
}
