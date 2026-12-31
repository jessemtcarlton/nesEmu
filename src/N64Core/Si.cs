namespace N64Core;

/// <summary>
/// The Serial Interface: 64-byte DMA between RDRAM and the PIF's RAM. A read from the PIF first runs the joybus frame the
/// last write set up (<see cref="Pif.RunJoybus"/>). The SI interrupt comes when the transfer ends.
/// <para>Sources: n64brew "Serial Interface". docs/cleanroom/N64.md.</para>
/// </summary>
public sealed class Si
{
    public uint DramAddr;
    public bool Busy;
    /// <summary>The transfer in flight is from the PIF to RDRAM (its data moves when it ends).</summary>
    public bool ToRdram;

    /// <summary>CPU cycles a 64-byte transfer with its joybus frame takes (about 20 µs; unverified).</summary>
    public const int DmaCycles = 2048;

    [NonState] readonly N64 _m;

    internal Si(N64 m) => _m = m;

    public void Reset()
    {
        DramAddr = 0;
        Busy = ToRdram = false;
    }

    public uint Read(uint p) => ((p >> 2) & 7) switch
    {
        0 => DramAddr,
        6 => (Busy ? 1u : 0u) | ((_m.MiIntr >> N64.IntrSi) & 1) << 12,
        _ => 0,
    };

    public void Write(uint p, uint v)
    {
        switch ((p >> 2) & 7)
        {
            case 0: DramAddr = v & 0xFFFFF8; break;
            case 1: Start(true); break;   // SI_PIF_AD_RD64B: PIF RAM to RDRAM
            case 4: Start(false); break;  // SI_PIF_AD_WR64B: RDRAM to PIF RAM
            case 6: _m.ClearIrq(N64.IntrSi); break;
        }
    }

    /// <summary>The DMAs started each way and the ones refused while busy (the speed report and the debugger).</summary>
    [NonState] public long Reads, Writes, Refused;

    void Start(bool toRdram)
    {
        if (Busy) { Refused++; return; }
        if (toRdram) Reads++; else Writes++;
        ToRdram = toRdram;
        Busy = true;
        if (!toRdram)
        {
            var ram = _m.Rdram;
            _m.Fence.BeforeRange(DramAddr & (N64.RdramMax - 1), 64, write: false);
            for (int i = 0; i < 64; i++) _m.Pif.Ram[i] = ram[(DramAddr + i) & (N64.RdramMax - 1)];
            _m.Pif.AfterWrite();
        }
        _m.Schedule(N64.EvSi, _m.Cycles + DmaCycles);
    }

    internal void Event()
    {
        if (ToRdram)
        {
            _m.Pif.RunJoybus();
            var ram = _m.Rdram;
            _m.Fence.BeforeRange(DramAddr & (N64.RdramMax - 1), 64, write: true);
            for (int i = 0; i < 64; i++) ram[(DramAddr + i) & (N64.RdramMax - 1)] = _m.Pif.Ram[i];
            _m.RdramWritten(DramAddr, 64);
        }
        Busy = false;
        _m.Irq(N64.IntrSi);
    }
}
