namespace GbCore;

/// <summary>
/// The serial port (Pan Docs "Serial Data Transfer"). No link partner is connected: with the internal clock a transfer shifts
/// 8 bits at 8192 Hz (262144 Hz with the CGB fast bit), each shifting in a 1 (a disconnected cable reads high), so SB ends as
/// 0xFF; then SC bit 7 clears and the serial interrupt is requested. With the external clock nothing ever arrives and the
/// transfer waits forever, as on hardware. The internal clock is the falling edge of a system counter bit (counter bit 8, or
/// bit 3 for the fast clock), so a transfer's timing depends on when it starts relative to DIV (Mooneye boot_sclk_align).
/// </summary>
public sealed class GbSerial
{
    readonly GameBoy _gb;
    public byte Sb, Sc;
    /// <summary>Bits shifted so far in the current transfer.</summary>
    int _bits;
    /// <summary>The bytes the game sent (what a printer or another Game Boy would have received), for tests; not state.</summary>
    [NesCore.NonState] public Action<byte>? ByteSent;

    public GbSerial(GameBoy gb) { _gb = gb; }

    /// <summary>Power on: no transfer in progress.</summary>
    public void Reset() { Sb = 0; Sc = 0; _bits = 0; }

    bool Active => (Sc & 0x81) == 0x81;
    bool Fast => _gb.CgbMode && (Sc & 2) != 0;

    public byte ReadSc() => (byte)(Sc | (_gb.CgbMode ? 0x7C : 0x7E));

    public void WriteSc(byte v)
    {
        Sc = (byte)(v & (_gb.CgbMode ? 0x83 : 0x81));
        if ((Sc & 0x80) != 0) _bits = 0;
    }

    /// <summary>The system counter went from <paramref name="old"/> to <paramref name="now"/>.</summary>
    public void CounterChanged(ushort old, ushort now)
    {
        if (!Active) return;
        int bit = Fast ? 3 : 8;
        // the serial clock runs one M-cycle ahead of the counter value DIV shows (Mooneye boot_sclk_align against boot_div)
        int o = old + 4, n = now + 4;
        if ((o >> bit & 1) == 0 || (n >> bit & 1) != 0) return;
        Shift();
    }

    void Shift()
    {
        if (_bits == 0) ByteSent?.Invoke(Sb);
        Sb = (byte)(Sb << 1 | 1);
        if (++_bits < 8) return;
        _bits = 0;
        Sc &= 0x7F;
        _gb.IF |= GameBoy.IntSerial;
    }

    internal bool StateIsConsistent() => _bits is >= 0 and < 8;
}
