namespace Ps1Core;

/// <summary>
/// The DMA controller: seven channels (MDEC in / out, GPU, CD-ROM, SPU, PIO, OTC), each with its address, block control and
/// channel control registers, the priority / enable register (DPCR) and the interrupt register (DICR, whose bit 31 rising
/// raises IRQ3). Burst (mode 0), block (mode 1) and linked-list (mode 2, the GPU's command lists) transfers.
/// <para>A transfer runs at once when it starts and its device can take or give data (the MDEC's output channel waits for
/// decoded data), and the CPU is held for the time it takes (psx-spx "DMA Transfer Rates": the CPU stops while DMA reads
/// RAM). Source: psx-spx "DMA Channels".</para>
/// </summary>
public sealed class Dma
{
    public readonly uint[] Madr = new uint[7], Bcr = new uint[7], Chcr = new uint[7];
    public uint Dpcr = 0x07654321, Dicr;
    [NonState] readonly Psx _m;
    // the block transfer that just ran left blocks for when its device has more data
    [NonState] bool _partial;

    internal Dma(Psx m) => _m = m;

    public void Reset()
    {
        Array.Clear(Madr); Array.Clear(Bcr); Array.Clear(Chcr);
        Dpcr = 0x07654321;
        Dicr = 0;
    }

    internal uint Read(uint o)
    {
        if (o >= 0x0F0)
        {
            if (o == 0x0F0) return Dpcr;
            if (o == 0x0F4) return Dicr;
            return o == 0x0F8 ? 0x7FFAC68Bu : 0x00FFFFF7u;
        }
        int ch = (int)((o - 0x080) >> 4);
        return (o & 0xC) switch
        {
            0x0 => Madr[ch],
            0x4 => Bcr[ch],
            _ => Chcr[ch], // 8 and C: C mirrors the control register (psx-spx)
        };
    }

    internal void Write(uint o, uint v)
    {
        if (o >= 0x0F0)
        {
            if (o == 0x0F0) { Dpcr = v; for (int c = 0; c < 7; c++) TryRun(c); }
            else if (o == 0x0F4)
            {
                // bits 24-30 are cleared by writing 1; 0-5, 15-23 are written
                uint flags = (Dicr & ~v) & 0x7F000000;
                Dicr = (v & 0x00FF803F) | flags | (Dicr & 0x80000000); // bit 31 is recomputed: its old value tells the edge
                UpdateMaster(true);
            }
            return;
        }
        int ch = (int)((o - 0x080) >> 4);
        switch (o & 0xC)
        {
            case 0x0: Madr[ch] = v & 0xFFFFFF; break;
            case 0x4: Bcr[ch] = v; break;
            default:
                if (ch == 6) v = (v & 0x51000000) | 2; // OTC: only bits 24, 28 and 30 are writable, always backwards
                Chcr[ch] = v;
                TryRun(ch);
                break;
        }
    }

    /// <summary>Recomputes DICR bit 31 and raises IRQ3 on its rising edge.</summary>
    void UpdateMaster(bool allowEdge)
    {
        bool was = (Dicr & 0x80000000) != 0;
        bool now = (Dicr & 0x8000) != 0 || ((Dicr & 0x800000) != 0 && ((Dicr >> 16) & (Dicr >> 24) & 0x7F) != 0);
        if (now) Dicr |= 0x80000000;
        else Dicr &= 0x7FFFFFFF;
        if (now && !was && allowEdge) _m.Irq(Psx.IrqDma);
    }

    /// <summary>A device can now take or give data (the MDEC finished a block): a waiting transfer on <paramref name="ch"/> runs.</summary>
    internal void Kick(int ch) => TryRun(ch);

    bool Enabled(int ch) => (Chcr[ch] & 0x01000000) != 0 && (Dpcr & (8u << (ch * 4))) != 0;

    void TryRun(int ch)
    {
        if (!Enabled(ch)) return;
        uint c = Chcr[ch];
        int mode = (int)((c >> 9) & 3);
        if (mode == 0 && (c & 0x10000000) == 0) return; // burst waits for the start bit
        if (!DeviceReady(ch)) return;
        Chcr[ch] &= ~0x10000000u;
        _partial = false;
        long words = mode switch
        {
            2 => LinkedList(ch),
            1 => Block(ch, c),
            _ => Burst(ch, c),
        };
        _m.Cycles += words * WordCost(ch);
        if (!_partial) Finish(ch);
    }

    /// <summary>Whether the device behind the channel can run the transfer now.</summary>
    bool DeviceReady(int ch) => ch switch
    {
        0 => _m.Mdec.CanTakeInput,
        1 => _m.Mdec.HasOutput,
        3 => _m.Cd.DataReady,
        _ => true,
    };

    static int WordCost(int ch) => ch switch { 3 => 24, 4 => 4, 5 => 20, _ => 1 };

    void Finish(int ch)
    {
        Chcr[ch] &= ~0x01000000u;
        // the channel's flag is set when its enable bit (16-22) is; the master enable (bit 23) only lets the flags raise bit 31
        // (psx-spx, DMA interrupt register)
        if ((Dicr & (1u << (16 + ch))) != 0)
        {
            Dicr |= 1u << (24 + ch);
            UpdateMaster(true);
        }
    }

    /// <summary>Delayed completions (none at present: transfers finish when they start).</summary>
    internal void Event() { }

    long Burst(int ch, uint c)
    {
        uint n = Bcr[ch] & 0xFFFF;
        if (n == 0) n = 0x10000;
        uint a = Madr[ch];
        int step = (c & 2) != 0 ? -4 : 4;
        bool toDevice = (c & 1) != 0;
        if (ch == 6)
        {
            for (uint i = 0; i < n; i++)
            {
                uint v = i == n - 1 ? 0xFFFFFF : (a - 4) & 0x1FFFFC;
                _m.WriteRam32(a, v);
                a = (uint)(a + step) & 0xFFFFFC;
            }
            return n;
        }
        Transfer(ch, toDevice, ref a, step, n);
        return n;
    }

    long Block(int ch, uint c)
    {
        uint size = Bcr[ch] & 0xFFFF, count = Bcr[ch] >> 16;
        if (size == 0) size = 0x10000;
        if (count == 0) count = 0x10000;
        uint a = Madr[ch];
        int step = (c & 2) != 0 ? -4 : 4;
        bool toDevice = (c & 1) != 0;
        long total = (long)size * count;
        if (ch == 1)
        {
            // MDEC out: as much as the MDEC has decoded; the rest follows when it has more
            long avail = _m.Mdec.OutputWords;
            if (avail < total) total = avail - avail % size;
            if (total <= 0) { _partial = true; return 0; }
        }
        Transfer(ch, toDevice, ref a, step, (uint)total);
        uint left = (uint)(count - total / size);
        Madr[ch] = a;
        Bcr[ch] = (Bcr[ch] & 0xFFFF) | (left << 16);
        if (left != 0) _partial = true; // more blocks wait for the device
        return total;
    }

    void Transfer(int ch, bool toDevice, ref uint a, int step, uint n)
    {
        var m = _m;
        for (uint i = 0; i < n; i++)
        {
            uint ra = a & 0x1FFFFC;
            if (toDevice)
            {
                uint v = m.ReadRam32(ra);
                switch (ch)
                {
                    case 0: m.Mdec.WriteCommand(v); break;
                    case 2:
                        if (m.Pgxp != null) m.Pgxp.Incoming = m.Pgxp.RamTag[ra >> 2]; // precise geometry: the word's tag goes along
                        m.Gpu.WriteGp0(v);
                        break;
                    case 4: m.Spu.DmaWrite(v); break;
                }
            }
            else
            {
                uint v = ch switch
                {
                    1 => m.Mdec.ReadData(),
                    2 => m.Gpu.ReadData(),
                    3 => m.Cd.ReadDataWord(),
                    4 => m.Spu.DmaRead(),
                    _ => 0xFFFFFFFF,
                };
                m.WriteRam32(ra, v);
            }
            a = (uint)(a + step) & 0xFFFFFC;
        }
    }

    long LinkedList(int ch)
    {
        uint a = Madr[ch] & 0x1FFFFC;
        long words = 0;
        int guard = 0;
        while (true)
        {
            uint header = _m.ReadRam32(a);
            int n = (int)(header >> 24);
            for (int i = 0; i < n; i++)
            {
                a = (a + 4) & 0x1FFFFC;
                if (_m.Pgxp != null) _m.Pgxp.Incoming = _m.Pgxp.RamTag[a >> 2]; // precise geometry: the word's tag goes along
                _m.Gpu.WriteGp0(_m.ReadRam32(a));
            }
            words += n + 1;
            uint next = header & 0xFFFFFF;
            // an end marker (FFFFFFh, or any address with bit 23: outside the 8 MB RAM area), or a list that loops forever
            if ((next & 0x800000) != 0 || ++guard > 0x100000) { Madr[ch] = 0xFFFFFF; break; }
            a = next & 0x1FFFFC;
        }
        return words;
    }
}
