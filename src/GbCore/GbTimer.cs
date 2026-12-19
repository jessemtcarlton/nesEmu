namespace GbCore;

/// <summary>
/// The system counter (DIV is its upper byte) and the timer TIMA/TMA/TAC (Pan Docs "Timer and Divider Registers", "Timer
/// obscure behaviour"; TCAGBD chapter 5). TIMA counts falling edges of (selected counter bit AND timer enable), so resetting the
/// counter or changing TAC can clock it. An overflow leaves TIMA at 0 for one M-cycle; the reload from TMA and the interrupt
/// come in the next M-cycle, and a TIMA write in the overflow cycle cancels both.
/// </summary>
public sealed class GbTimer
{
    readonly GameBoy _gb;
    /// <summary>The 16-bit system counter, +4 per M-cycle (one count per T-cycle at the CPU's clock).</summary>
    public ushort Counter;
    public byte Tima, Tma, Tac;
    /// <summary>TIMA overflowed in the last M-cycle: reload and interrupt in this one.</summary>
    bool _overflow;
    /// <summary>TIMA was reloaded from TMA in the current M-cycle: a TIMA write is lost, a TMA write goes through to TIMA too.</summary>
    bool _reloading;

    public GbTimer(GameBoy gb) { _gb = gb; }

    /// <summary>Power on: counter and registers cleared, TAC's unused bits set, nothing pending.</summary>
    public void Reset()
    {
        Counter = 0; Tima = 0; Tma = 0; Tac = 0xF8;
        _overflow = _reloading = false;
    }

    /// <summary>Counter bit selected by TAC bits 1-0: 4096, 262144, 65536, 16384 Hz at normal speed.</summary>
    static int SelectedBit(byte tac) => (tac & 3) switch { 0 => 9, 1 => 3, 2 => 5, _ => 7 };

    bool Signal(ushort counter, byte tac) => (tac & 4) != 0 && (counter >> SelectedBit(tac) & 1) != 0;

    /// <summary>One M-cycle (not in STOP mode): the pending reload, then 4 counts.</summary>
    public void Tick()
    {
        _reloading = false;
        if (_overflow)
        {
            _overflow = false;
            Tima = Tma;
            _gb.IF |= GameBoy.IntTimer;
            _reloading = true;
        }
        ushort old = Counter;
        Counter = (ushort)(old + 4);
        if (Signal(old, Tac) && !Signal(Counter, Tac)) Increment();
        _gb.CounterChanged(old, Counter);
    }

    void Increment()
    {
        if (++Tima == 0) _overflow = true;
    }

    /// <summary>The timer interrupt as the CPU's interrupt check sees it at the end of the overflow cycle: IF is set at the start
    /// of the next cycle, which the check at the instruction boundary already catches (Mooneye rapid_toggle).</summary>
    public byte PendingInterrupt => _overflow ? GameBoy.IntTimer : (byte)0;

    public byte Div => (byte)(Counter >> 8);

    /// <summary>A DIV write clears the whole counter; a falling edge it makes clocks TIMA (and the APU and serial clocks).</summary>
    public void WriteDiv()
    {
        ushort old = Counter;
        Counter = 0;
        if (Signal(old, Tac)) Increment();
        _gb.CounterChanged(old, 0);
    }

    /// <summary>Reset the counter without the edges (STOP, speed switch).</summary>
    public void ClearCounter() => Counter = 0;

    public void WriteTima(byte v)
    {
        if (_reloading) return; // the reload of this cycle wins
        _overflow = false; // a write in the overflow cycle cancels the reload and the interrupt
        Tima = v;
    }

    public void WriteTma(byte v)
    {
        Tma = v;
        if (_reloading) Tima = v;
    }

    public void WriteTac(byte v)
    {
        byte old = Tac;
        Tac = (byte)(v | 0xF8);
        bool was = Signal(Counter, old), now = Signal(Counter, Tac);
        if (!was || now) return;
        // a falling edge of the multiplexed signal: changing the selected bit from a 1 to a 0 clocks TIMA on every model;
        // disabling the timer while the bit is 1 clocks it on DMG only (Pan Docs "Relation between Timer and Divider register")
        if ((Tac & 4) == 0 && _gb.IsCgbHardware) return;
        Increment();
    }

    internal bool StateIsConsistent() => (Counter & 3) == 0;
}
