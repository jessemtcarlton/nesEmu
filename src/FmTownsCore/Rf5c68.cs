namespace FmTownsCore;

/// <summary>
/// The Ricoh RF5C68 8-channel PCM chip (FM TOWNS Technical Databook 5.3; the RF5C68 register model): 64 KB of 8-bit
/// sign-magnitude wave memory (bit 7 set = positive), per channel an envelope (volume), left / right pan nibbles, a 16-bit
/// address step (FDH.FDL, 1.0 = 0800h), a loop start address used when a sample byte FFh is reached, and a start address (the
/// high byte). The address counter is 16.11 fixed point. One <see cref="Clock"/> makes one output sample.
/// </summary>
public sealed partial class Rf5c68
{
    public readonly byte[] Wave = new byte[0x10000];
    public readonly byte[] Env = new byte[8], Pan = new byte[8], Start = new byte[8];
    public readonly ushort[] Step = new ushort[8], LoopStart = new ushort[8];
    public readonly uint[] Addr = new uint[8];
    /// <summary>04F7h: bit 7 sound on, bit 6 MOD (channel select / wave bank select), bits 3-0 the bank or channel.</summary>
    public byte Control;
    /// <summary>04F8h: bit n = 0 sounds channel n.</summary>
    public byte ChannelOff = 0xFF;
    public int Selected;
    /// <summary>8 KB regions entered by a channel's address since the flags were read (the PCM interrupt).</summary>
    public byte RegionFlags;
    public int Left, Right;

    public void Reset()
    {
        Array.Clear(Env); Array.Clear(Pan); Array.Clear(Start); Array.Clear(Step); Array.Clear(LoopStart); Array.Clear(Addr);
        Control = 0;
        ChannelOff = 0xFF;
        Selected = 0;
        RegionFlags = 0;
        Left = Right = 0;
    }

    /// <summary>The 4 KB wave bank the CPU window shows.</summary>
    public int Bank => Control & 15;

    /// <summary>A register write (04F0h + <paramref name="reg"/>).</summary>
    public void Write(int reg, byte v)
    {
        int c = Selected;
        switch (reg)
        {
            case 0: Env[c] = v; break;
            case 1: Pan[c] = v; break;
            case 2: Step[c] = (ushort)((Step[c] & 0xFF00) | v); break;
            case 3: Step[c] = (ushort)((Step[c] & 0x00FF) | v << 8); break;
            case 4: LoopStart[c] = (ushort)((LoopStart[c] & 0xFF00) | v); break;
            case 5: LoopStart[c] = (ushort)((LoopStart[c] & 0x00FF) | v << 8); break;
            case 6: Start[c] = v; break;
            case 7:
                Control = v;
                if ((v & 0x40) != 0) Selected = v & 7;
                break;
            case 8:
                for (int i = 0; i < 8; i++)
                {
                    bool wasOff = (ChannelOff & (1 << i)) != 0, nowOff = (v & (1 << i)) != 0;
                    if (wasOff && !nowOff) Addr[i] = (uint)Start[i] << 19;
                }
                ChannelOff = v;
                break;
        }
    }

    /// <summary>One output sample of all channels.</summary>
    public void Clock()
    {
        int l = 0, r = 0;
        Array.Clear(_chOut);
        if ((Control & 0x80) != 0)
        {
            for (int c = 0; c < 8; c++)
            {
                if ((ChannelOff & (1 << c)) != 0) continue;
                uint a = Addr[c];
                byte s = Wave[(a >> 11) & 0xFFFF];
                if (s == 0xFF)
                {
                    a = (uint)LoopStart[c] << 11;
                    s = Wave[(a >> 11) & 0xFFFF];
                    if (s == 0xFF) { Addr[c] = a; continue; }
                }
                int mag = s & 0x7F;
                int v = (s & 0x80) != 0 ? mag : -mag;
                v *= Env[c];
                _chOut[c] = v; // the audio viewer (Rf5c68.Inspect.cs)
                if ((MuteMask >> c & 1) == 0)
                {
                    l += v * (Pan[c] & 15);
                    r += v * (Pan[c] >> 4);
                }
                uint next = (a + Step[c]) & 0x7FFFFFF;
                if ((next >> 24) != (a >> 24)) RegionFlags |= (byte)(1 << (int)((next >> 24) & 7));
                Addr[c] = next;
            }
        }
        // full scale per channel is 127 x 255 x 15 (about 486 000): the sum is brought to a 16-bit-like range
        Left = l >> 5;
        Right = r >> 5;
    }
}
