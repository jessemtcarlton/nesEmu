namespace MdCore;

/// <summary>
/// The Ricoh RF5C164, the Sega CD's PCM sound chip: eight channels playing 8-bit sign-magnitude samples from 64 KB of wave
/// RAM, each with its own step (pitch, 5.11 fixed point), loop address, envelope (volume) and left / right pan, one output
/// sample every 384 clocks of the sub CPU's 12.5 MHz (32.552 kHz). The sub CPU sees the registers at FF0001h-FF0011h (odd bytes)
/// and a 4 KB window of the wave RAM at FF2001h-FF3FFFh (odd bytes), the bank chosen in the control register. A sample byte of
/// FFh is the loop mark: the channel continues at its loop address. Sources: the RF5C164 appendix of Sega's Mega-CD Hardware
/// Manual (docs/cleanroom/SEGACD.md).
/// </summary>
public sealed partial class Rf5c164
{
    /// <summary>Sub-CPU clocks per output sample.</summary>
    public const int ClocksPerSample = 384;

    /// <summary>The 64 KB of wave RAM.</summary>
    public readonly byte[] Wave = new byte[0x10000];
    readonly byte[] _env = new byte[8], _pan = new byte[8];
    readonly ushort[] _fd = new ushort[8], _ls = new ushort[8];
    readonly byte[] _st = new byte[8];
    /// <summary>Each channel's address counter: 16 bits of address, 11 of fraction.</summary>
    readonly uint[] _addr = new uint[8];
    bool _on;
    int _channel, _bank;
    /// <summary>Channel on / off register (a 1 bit holds the channel off).</summary>
    byte _off = 0xFF;

    /// <summary>The last output sample, left and right (-32768..32767).</summary>
    public int Left, Right;

    public void Reset()
    {
        Array.Clear(_env); Array.Clear(_pan); Array.Clear(_fd); Array.Clear(_ls); Array.Clear(_st); Array.Clear(_addr);
        _on = false; _channel = 0; _bank = 0; _off = 0xFF;
        Left = Right = 0;
    }

    public void PowerOn()
    {
        Array.Clear(Wave);
        Reset();
    }

    /// <summary>A register write (0-8).</summary>
    public void WriteRegister(int reg, byte v)
    {
        int c = _channel;
        switch (reg)
        {
            case 0: _env[c] = v; break;
            case 1: _pan[c] = v; break;
            case 2: _fd[c] = (ushort)(_fd[c] & 0xFF00 | v); break;
            case 3: _fd[c] = (ushort)(_fd[c] & 0x00FF | v << 8); break;
            case 4: _ls[c] = (ushort)(_ls[c] & 0xFF00 | v); break;
            case 5: _ls[c] = (ushort)(_ls[c] & 0x00FF | v << 8); break;
            case 6: _st[c] = v; break;
            case 7:
                _on = (v & 0x80) != 0;
                if ((v & 0x40) != 0) _channel = v & 7;
                else _bank = v & 0x0F;
                break;
            case 8:
                // a channel turned on starts at its start address
                for (int i = 0; i < 8; i++)
                    if ((_off >> i & 1) != 0 && (v >> i & 1) == 0) _addr[i] = (uint)_st[i] << 19;
                _off = v;
                break;
        }
    }

    /// <summary>A register read: the channels' address counters (integer part) at 10h-1Fh, low byte then high byte.</summary>
    public byte ReadRegister(int reg)
    {
        if (reg is >= 0x10 and < 0x20)
        {
            uint a = _addr[(reg - 0x10) >> 1] >> 11;
            return (reg & 1) == 0 ? (byte)a : (byte)(a >> 8);
        }
        return 0xFF;
    }

    /// <summary>The wave RAM through the sub CPU's 4 KB window (offset 0-FFFh in the selected bank).</summary>
    public byte ReadWindow(int offset) => Wave[_bank << 12 | (offset & 0xFFF)];

    public void WriteWindow(int offset, byte v) => Wave[_bank << 12 | (offset & 0xFFF)] = v;

    /// <summary>The bank the window shows (and the CDC's DMA writes to).</summary>
    public int Bank => _bank;

    /// <summary>Makes one output sample (every <see cref="ClocksPerSample"/> sub-CPU clocks).</summary>
    public void Clock()
    {
        if (!_on) { Left = Right = 0; Array.Clear(_chOut); return; }
        int l = 0, r = 0;
        for (int c = 0; c < 8; c++)
        {
            _chOut[c] = 0;
            if ((_off >> c & 1) != 0) continue;
            byte s = Wave[(_addr[c] >> 11) & 0xFFFF];
            if (s == 0xFF)
            {
                _addr[c] = (uint)_ls[c] << 11;
                s = Wave[_ls[c]];
                if (s == 0xFF) continue;
            }
            // sign-magnitude: bit 7 set is positive
            int v = (s & 0x80) != 0 ? s & 0x7F : -(s & 0x7F);
            v *= _env[c];
            _chOut[c] = v; // the audio viewer (Rf5c164.Inspect.cs)
            if ((MuteMask >> c & 1) != 0) { _addr[c] = (_addr[c] + _fd[c]) & 0x7FFFFFF; continue; }
            l += v * (_pan[c] & 0x0F) >> 5;
            r += v * (_pan[c] >> 4) >> 5;
            _addr[c] = (_addr[c] + _fd[c]) & 0x7FFFFFF;
        }
        Left = Math.Clamp(l, -32768, 32767);
        Right = Math.Clamp(r, -32768, 32767);
    }

    internal bool IsConsistent() => Wave.Length == 0x10000 && _env.Length == 8 && _pan.Length == 8 && _fd.Length == 8 && _ls.Length == 8
        && _st.Length == 8 && _addr.Length == 8 && _channel is >= 0 and < 8 && _bank is >= 0 and < 16;
}
