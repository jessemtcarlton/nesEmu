namespace NesCore.Audio;

/// <summary>
/// Namco 163 wavetable audio. The 128-byte sound RAM (shared with the CPU port at $4800/$F800) holds 4-bit wave
/// samples ($00-$3F, low nibble first) and 8 channel register blocks ($40-$7F); channels (8-N)..7 are active, N =
/// $7F bits 6-4 + 1. One channel is updated every 15 CPU cycles (hardware time-multiplexing); the DAC output is the
/// mean of the active channels, i.e. quieter with more channels, like the real chip.
/// Mix level: 0.0016 * mean((sample-8) * volume) -> one full-volume channel peaks around 0.19 of 2A03 full scale.
/// </summary>
public sealed class Namco163Audio
{
    public readonly byte[] Ram = new byte[128];
    public int Addr;
    public bool AutoInc;
    public bool Disabled;

    int _divider = 15, _cur = 7;
    readonly int[] _chOut = new int[8];
    public float Output;

    public void Reset()
    {
        Array.Clear(Ram); Array.Clear(_chOut);
        Addr = 0; AutoInc = false; Disabled = false; _divider = 15; _cur = 7; Output = 0;
    }

    public int ReadData()
    {
        int v = Ram[Addr];
        if (AutoInc) Addr = (Addr + 1) & 0x7F;
        return v;
    }

    public void WriteData(byte v)
    {
        Ram[Addr] = v;
        if (AutoInc) Addr = (Addr + 1) & 0x7F;
    }

    public void Clock()
    {
        if (--_divider != 0) return;
        _divider = 15;
        if (Disabled) { Output = 0; return; }
        int n = ((Ram[0x7F] >> 4) & 7) + 1;
        if (_cur < 8 - n) _cur = 7;
        UpdateChannel(_cur);
        if (--_cur < 8 - n) _cur = 7;
        int sum = 0;
        for (int c = 8 - n; c < 8; c++) sum += _chOut[c];
        Output = sum * (0.0016f / n);
    }

    void UpdateChannel(int c)
    {
        int b = 0x40 + c * 8;
        int freq = Ram[b] | (Ram[b + 2] << 8) | ((Ram[b + 4] & 3) << 16);
        int phase = Ram[b + 1] | (Ram[b + 3] << 8) | (Ram[b + 5] << 16);
        int length = 256 - (Ram[b + 4] & 0xFC);
        int vol = Ram[b + 7] & 0xF;
        phase = (int)(((long)phase + freq) % ((long)length << 16));
        Ram[b + 1] = (byte)phase; Ram[b + 3] = (byte)(phase >> 8); Ram[b + 5] = (byte)(phase >> 16);
        int idx = ((phase >> 16) + Ram[b + 6]) & 0xFF;
        int s = (Ram[idx >> 1] >> ((idx & 1) * 4)) & 0xF;
        _chOut[c] = (s - 8) * vol;
    }
}
