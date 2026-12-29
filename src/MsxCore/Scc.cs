namespace MsxCore;

/// <summary>
/// Konami's SCC sound chip (the "Sound Custom Chip" in Konami's MSX cartridges): five channels each playing a 32-sample 8-bit
/// signed waveform at a 12-bit period, with 4-bit volumes and an enable mask; channels 4 and 5 share one waveform. Registers
/// as the MSX community's SCC documentation lists them (docs/cleanroom/MSX.md): waveforms at 9800h-987Fh, periods at
/// 9880h-9889h, volumes at 988Ah-988Eh, the channel mask at 988Fh, mirrored through 9800h-98FFh with the waveform area readable;
/// the cartridge maps the chip at 9800h-9FFFh while its 9000h bank register holds 3Fh.
/// </summary>
public sealed partial class Scc
{
    public readonly sbyte[] Wave = new sbyte[5 * 32];
    public readonly int[] Period = new int[5];
    public readonly byte[] Volume = new byte[5];
    public byte Enable;
    readonly int[] _count = new int[5];
    readonly int[] _index = new int[5];

    public void Reset()
    {
        Array.Clear(Wave);
        Array.Clear(Period);
        Array.Clear(Volume);
        Array.Clear(_count);
        Array.Clear(_index);
        Enable = 0;
    }

    /// <summary>A read of the chip's area (offset 0-FFh within 9800h-98FFh): waveforms read back (channel 5's reads channel
    /// 4's), the rest reads FFh.</summary>
    public byte Read(int offset)
    {
        offset &= 0xFF;
        if (offset < 0x80) return (byte)Wave[offset];
        if (offset >= 0xA0 && offset < 0xC0) return (byte)Wave[0x60 + (offset & 0x1F)];
        return 0xFF;
    }

    public void Write(int offset, byte v)
    {
        offset &= 0xFF;
        if (offset < 0x80)
        {
            Wave[offset] = (sbyte)v;
            // channel 4's waveform is channel 5's too
            if (offset >= 0x60) Wave[offset + 0x20] = (sbyte)v;
            return;
        }
        if (offset < 0xA0)
        {
            int r = offset & 0x0F;
            if (r < 10)
            {
                int ch = r >> 1;
                Period[ch] = (r & 1) == 0 ? (Period[ch] & 0xF00) | v : (Period[ch] & 0xFF) | (v & 0x0F) << 8;
                // a new period restarts the channel's step counter (the waveform position is kept)
                _count[ch] = 0;
            }
            else if (r < 15) Volume[r - 10] = (byte)(v & 0x0F);
            else Enable = (byte)(v & 0x1F);
        }
    }

    /// <summary>Advances 32 CPU cycles (the chip runs at the CPU clock: a sample step every period + 1 clocks) and returns the
    /// mixed output (about -0.6 to 0.6).</summary>
    public float Tick()
    {
        int sum = 0;
        for (int c = 0; c < 5; c++)
        {
            int p = Period[c] + 1;
            // periods below 9 stop the step counter (as community notes on the chip describe it; unverified)
            if (Period[c] > 8)
            {
                _count[c] += 32;
                while (_count[c] >= p) { _count[c] -= p; _index[c] = (_index[c] + 1) & 31; }
            }
            if ((Enable & (1 << c)) == 0 || (MuteMask >> c & 1) != 0) continue;
            sum += Wave[c * 32 + _index[c]] * Volume[c];
        }
        // 5 channels x 128 x 15 at most
        return sum / (5f * 128 * 15) * 1.6f;
    }
}
