namespace SnesCore;

/// <summary>
/// General-purpose DMA ($420B) and HDMA ($420C): eight channels with the registers at $43x0-$43xB, the eight transfer modes,
/// fixed / increment / decrement A-bus stepping, HDMA direct and indirect tables with repeat line counters. Times from
/// fullsnes ("SNES DMA and HDMA") and Anomie's timing notes: 8 clocks a byte, 8 a channel, DMA start aligned to 8 clocks,
/// HDMA set-up 18 + 8 a channel (+16 indirect), HDMA lines 18 + 8 a channel + 8 a byte (+8 a new line counter, +16 an
/// indirect address).
/// </summary>
public sealed partial class Snes
{
    /// <summary>$4300-$437F: per channel DMAP, BBAD, A1T (2), A1B, DAS (2), DASB, A2A (2), NLTR, the spare byte at $43xB/$43xF.</summary>
    readonly byte[] _dma = new byte[0x80];
    readonly bool[] _hdmaDo = new bool[8];
    readonly bool[] _hdmaDone = new bool[8];
    byte _mdmaPending;

    static readonly byte[][] Pattern = [[0], [0, 1], [0, 0], [0, 0, 1, 1], [0, 1, 2, 3], [0, 1, 0, 1], [0, 0], [0, 0, 1, 1]];

    ushort DmaWord(int c, int r) => (ushort)(_dma[c * 16 + r] | _dma[c * 16 + r + 1] << 8);

    void SetDmaWord(int c, int r, ushort v)
    {
        _dma[c * 16 + r] = (byte)v;
        _dma[c * 16 + r + 1] = (byte)(v >> 8);
    }

    /// <summary>A-bus side of a DMA: the B bus and the DMA registers themselves can't be reached through it.</summary>
    byte DmaReadA(uint addr)
    {
        int a = (int)(addr & 0xFFFF);
        if ((addr & 0x400000) == 0 && (a is >= 0x2100 and < 0x2200 || a is >= 0x4300 and < 0x4380)) return _mdr;
        byte v = ReadBus(addr);
        return _mdr = _cheatPatches is { } cp ? cp.Apply((int)(addr & 0xFFFFFF), v) : v;
    }

    void DmaWriteA(uint addr, byte v)
    {
        int a = (int)(addr & 0xFFFF);
        if ((addr & 0x400000) == 0 && (a is >= 0x2100 and < 0x2200 || a is >= 0x4300 and < 0x4380)) return;
        WriteBus(addr, v);
        StrictDmaWrote?.Invoke(addr);
    }

    void TransferByte(int c, uint aAddr, int bReg)
    {
        Tick(8);
        if ((_dma[c * 16] & 0x80) == 0)
        {
            byte v = DmaReadA(aAddr);
            _mdr = v;
            WriteHook?.Invoke(0x2100u | (uint)(bReg & 0xFF), v, true);
            WriteB(bReg & 0xFF, v);
        }
        else
        {
            byte v = ReadB(bReg & 0xFF);
            _mdr = v;
            DmaWriteA(aAddr, v);
        }
    }

    /// <summary>The DMA started by the instruction that wrote $420B. An NMI raised while it runs is taken after the instruction
    /// that follows the DMA, as one raised in an instruction's last cycle is: the CPU looks for it at the end of that next opcode
    /// (fullsnes "4210h - RDNMI": the NMI is executed "around after the next opcode", and "if a DMA transfer is in progress,
    /// then it is somewhere after the DMA"). Popful Mail fills 48 KiB of VRAM from its NMI handler, longer than a frame, and
    /// clears the request with the next instruction; taken before that, the NMI started the same fill again and again until
    /// the stack ran through the direct page and the game never came back (snestest --part nmi).</summary>
    void RunGpDma()
    {
        byte channels = _mdmaPending;
        _mdmaPending = 0;
        bool nmiBefore = Cpu.NmiPending;
        RunGpDmaChannels(channels);
        if (!nmiBefore && Cpu.NmiPending)
        {
            Cpu.NmiPending = false;
            Cpu.NmiAfterNext = true;
        }
    }

    void RunGpDmaChannels(byte channels)
    {
        Tick(8 - (int)(_clock & 7) + 8);
        for (int c = 0; c < 8; c++)
        {
            if ((channels >> c & 1) == 0) continue;
            Tick(8);
            byte dmap = _dma[c * 16];
            var pat = Pattern[dmap & 7];
            int step = (dmap >> 3 & 3) switch { 0 => 1, 2 => -1, _ => 0 };
            byte bbad = _dma[c * 16 + 1];
            int i = 0;
            while (true)
            {
                ushort a1t = DmaWord(c, 2);
                uint aAddr = (uint)_dma[c * 16 + 4] << 16 | a1t;
                TransferByte(c, aAddr, bbad + pat[i & (pat.Length - 1)]);
                i++;
                SetDmaWord(c, 2, (ushort)(a1t + step));
                ushort das = (ushort)(DmaWord(c, 5) - 1);
                SetDmaWord(c, 5, das);
                if (das == 0) break;
            }
        }
    }

    void HdmaInit()
    {
        Array.Clear(_hdmaDone);
        if (_hdmaen == 0) return;
        Tick(18);
        for (int c = 0; c < 8; c++)
        {
            if ((_hdmaen >> c & 1) == 0) continue;
            Tick(8);
            SetDmaWord(c, 8, DmaWord(c, 2));
            HdmaLoadEntry(c);
        }
    }

    /// <summary>Reads the next line counter (and, for indirect tables, the data address) from the table.</summary>
    void HdmaLoadEntry(int c)
    {
        uint bank = (uint)_dma[c * 16 + 4] << 16;
        ushort a2a = DmaWord(c, 8);
        byte nltr = DmaReadA(bank | a2a);
        a2a++;
        _dma[c * 16 + 10] = nltr;
        if ((_dma[c * 16] & 0x40) != 0)
        {
            Tick(16);
            byte lo = DmaReadA(bank | a2a);
            a2a++;
            byte hi = DmaReadA(bank | a2a);
            a2a++;
            SetDmaWord(c, 5, (ushort)(lo | hi << 8));
        }
        SetDmaWord(c, 8, a2a);
        _hdmaDo[c] = true;
        if (nltr == 0) _hdmaDone[c] = true;
    }

    void HdmaLine()
    {
        if (_hdmaen == 0) return;
        bool any = false;
        for (int c = 0; c < 8; c++)
            if ((_hdmaen >> c & 1) != 0 && !_hdmaDone[c]) { any = true; break; }
        if (!any) return;
        Tick(18);
        for (int c = 0; c < 8; c++)
        {
            if ((_hdmaen >> c & 1) == 0 || _hdmaDone[c]) continue;
            Tick(8);
            byte dmap = _dma[c * 16];
            bool indirect = (dmap & 0x40) != 0;
            if (_hdmaDo[c])
            {
                var pat = Pattern[dmap & 7];
                byte bbad = _dma[c * 16 + 1];
                for (int i = 0; i < pat.Length; i++)
                {
                    uint aAddr;
                    if (indirect)
                    {
                        ushort das = DmaWord(c, 5);
                        aAddr = (uint)_dma[c * 16 + 7] << 16 | das;
                        SetDmaWord(c, 5, (ushort)(das + 1));
                    }
                    else
                    {
                        ushort a2a = DmaWord(c, 8);
                        aAddr = (uint)_dma[c * 16 + 4] << 16 | a2a;
                        SetDmaWord(c, 8, (ushort)(a2a + 1));
                    }
                    TransferByte(c, aAddr, bbad + pat[i]);
                }
            }
            byte nltr = (byte)(_dma[c * 16 + 10] - 1);
            _dma[c * 16 + 10] = nltr;
            _hdmaDo[c] = (nltr & 0x80) != 0;
            if ((nltr & 0x7F) == 0)
            {
                Tick(8);
                HdmaLoadEntry(c);
            }
        }
    }
}
