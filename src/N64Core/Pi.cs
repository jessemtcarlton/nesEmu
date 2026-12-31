namespace N64Core;

/// <summary>
/// The Peripheral Interface: DMA between RDRAM and the cartridge bus (ROM, SRAM, FlashRAM), the domain timing registers, and
/// the PI interrupt at the end of a transfer. The data moves when the transfer starts; the end comes after the time the
/// domain's timing gives: per 16-bit word (PWD + 1) + (RLS + 1) RCP cycles, and LAT + 1 more at each page of 2^(PGS + 2)
/// bytes.
/// <para>Sources: n64brew "Peripheral Interface". docs/cleanroom/N64.md.</para>
/// </summary>
public sealed class Pi
{
    public uint DramAddr, CartAddr, RdLen, WrLen, Status;
    /// <summary>Domain 1 and 2 timing: latency, pulse width, page size, release.</summary>
    public readonly uint[] Dom = new uint[8];
    public bool Busy;

    [NonState] readonly N64 _m;
    [NonState] byte[] _buf = new byte[0x10000];

    internal Pi(N64 m) => _m = m;

    public void Reset()
    {
        DramAddr = CartAddr = RdLen = WrLen = Status = 0;
        Array.Clear(Dom);
        Dom[0] = 0x40; Dom[1] = 0x12; Dom[2] = 0x07; Dom[3] = 0x03; // what IPL2 sets from the ROM header (n64brew "IPL3")
        Busy = false;
    }

    public uint Read(uint p)
    {
        int r = (int)((p >> 2) & 15);
        return r switch
        {
            0 => DramAddr,
            1 => CartAddr,
            2 => 0x7F,
            3 => 0x7F,
            4 => (Busy ? 1u : 0u) | ((_m.MiIntr >> N64.IntrPi) & 1) << 3,
            >= 5 and <= 12 => Dom[r - 5],
            _ => 0,
        };
    }

    public void Write(uint p, uint v)
    {
        int r = (int)((p >> 2) & 15);
        switch (r)
        {
            case 0: DramAddr = v & 0x00FFFFFE; break;
            case 1: CartAddr = v & 0xFFFFFFFE; break;
            case 2: RdLen = v & 0xFFFFFF; Dma(false, RdLen + 1); break;
            case 3: WrLen = v & 0xFFFFFF; Dma(true, WrLen + 1); break;
            case 4:
                if ((v & 2) != 0) _m.ClearIrq(N64.IntrPi);
                if ((v & 1) != 0) { Busy = false; _m.Schedule(N64.EvPi, long.MaxValue); }
                break;
            case >= 5 and <= 12: Dom[r - 5] = v & 0xFF; break;
        }
    }

    /// <summary>A transfer of <paramref name="len"/> bytes: cartridge to RDRAM (<paramref name="toRdram"/>) or the other way.</summary>
    void Dma(bool toRdram, uint len)
    {
        if (Busy) return;
        if (_buf.Length < len) _buf = new byte[Math.Max(len, (uint)_buf.Length * 2)];
        var span = _buf.AsSpan(0, (int)len);
        uint dram = DramAddr & 0x7FFFFE;
        _m.Trace?.Invoke($"PI DMA {(toRdram ? "cart->RDRAM" : "RDRAM->cart")} cart {CartAddr:X8} dram {dram:X6} len {len}");
        _m.Fence.BeforeRange(dram, len, write: toRdram);
        if (toRdram)
        {
            _m.Cart.ReadBus(CartAddr, span);
            var ram = _m.Rdram;
            for (int i = 0; i < span.Length; i++)
            {
                uint a = dram + (uint)i;
                if (a < _m.RdramSize) ram[a] = span[i];
            }
            _m.RdramWritten(dram, (int)len);
        }
        else
        {
            var ram = _m.Rdram;
            for (int i = 0; i < span.Length; i++)
            {
                uint a = dram + (uint)i;
                span[i] = a < _m.RdramSize ? ram[a] : (byte)0;
            }
            _m.Cart.WriteBus(CartAddr, span);
        }
        long cycles = TransferCycles(len);
        // the registers end past the transfer (games read them back)
        DramAddr = (DramAddr + len + 7) & 0x00FFFFF8;
        CartAddr = (CartAddr + len + 1) & 0xFFFFFFFE;
        Busy = true;
        _m.Schedule(N64.EvPi, _m.Cycles + cycles);
    }

    long TransferCycles(uint len)
    {
        bool dom2 = CartAddr is >= 0x05000000 and < 0x06000000 or >= 0x08000000 and < 0x10000000;
        int o = dom2 ? 4 : 0;
        long lat = Dom[o] + 1, pwd = Dom[o + 1] + 1, pgs = Dom[o + 2] & 15, rls = Dom[o + 3] + 1;
        long words = (len + 1) / 2;
        long pageBytes = 1L << (int)(pgs + 2);
        long pages = (len + pageBytes - 1) / pageBytes;
        long rcp = words * (pwd + rls) + pages * lat;
        return rcp * 3 / 2;
    }

    internal void Event()
    {
        Busy = false;
        _m.Irq(N64.IntrPi);
    }
}
