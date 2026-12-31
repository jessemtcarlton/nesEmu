using Ps1Core;
using SnesCore;

/// <summary>The scenarios of the sample interpolation checks (SoundInterpTest.Checks.cs) and of sndinterp's speed: each sound
/// chip on its own, driven by its registers, with sound data made here. Their Gaussian hashes were recorded before the choice
/// was added, so they must never change.</summary>
static partial class SoundInterpTest
{
    static readonly System.Reflection.FieldInfo OutLField = typeof(SnesDsp).GetField("OutL", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
    static readonly System.Reflection.FieldInfo OutRField = typeof(SnesDsp).GetField("OutR", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;

    static uint Fnv(uint h, int v) { for (int k = 0; k < 4; k++) h = (h ^ (byte)(v >> (8 * k))) * 16777619; return h; }

    /// <summary>A Super NES S-DSP run on its own: six voices of a looping BRR sample made here (every filter, several shifts),
    /// pitches from 0345h to 2A00h, pitch modulation, a noise voice, echo with its FIR filter and feedback, key-off and key-on
    /// part way. Returns the hash of the output samples and the hash of what the SPC700 can read (the 128 registers after every
    /// sample, then the 64 KB of audio RAM with the echo buffer). <paramref name="measure"/> false: no hashes (a speed run).</summary>
    internal static (uint Audio, uint Visible) SnesScenario(Action<SnesDsp>? setup, int samples = 64000, bool measure = true)
    {
        var ram = new byte[0x10000];
        var dsp = new SnesDsp(ram);
        dsp.Reset();
        setup?.Invoke(dsp);
        // directory at 0200h: sample 0 at 1000h (16 blocks, loop to block 4), sample 1 at 2000h (one block, a square)
        ram[0x200] = 0x00; ram[0x201] = 0x10; ram[0x202] = 0x24; ram[0x203] = 0x10;
        ram[0x204] = 0x00; ram[0x205] = 0x20; ram[0x206] = 0x00; ram[0x207] = 0x20;
        uint seed = 12345;
        for (int blk = 0; blk < 16; blk++)
        {
            int a = 0x1000 + blk * 9;
            int shift = 8 + blk % 4, filter = blk / 4 % 4;
            ram[a] = (byte)(shift << 4 | filter << 2 | (blk == 15 ? 3 : 0));
            for (int k = 0; k < 8; k++)
            {
                seed = seed * 1103515245 + 12345;
                // a slow wave with a little noise, as nibbles: the filters keep it near the middle
                int hi = (int)(Math.Sin((blk * 16 + k * 2) * 0.21) * 3 + (seed >> 29) - 3) & 0xF;
                int lo = (int)(Math.Sin((blk * 16 + k * 2 + 1) * 0.21) * 3 + (seed >> 26 & 7) - 3) & 0xF;
                ram[a + 1 + k] = (byte)(hi << 4 | lo);
            }
        }
        ram[0x2000] = 0xB3; // shift 11, filter 0, loop + end
        for (int k = 0; k < 4; k++) { ram[0x2001 + k] = 0x77; ram[0x2005 + k] = 0x99; }
        int[] pitch = [0x0800, 0x1000, 0x0C37, 0x1F00, 0x0345, 0x2A00];
        for (int v = 0; v < 6; v++)
        {
            int b = v * 16;
            dsp.Write(b + 0, (byte)(0x30 + v * 8)); dsp.Write(b + 1, (byte)(0x50 - v * 8));
            dsp.Write(b + 2, (byte)pitch[v]); dsp.Write(b + 3, (byte)(pitch[v] >> 8));
            dsp.Write(b + 4, (byte)(v == 5 ? 1 : 0));
            dsp.Write(b + 5, (byte)(v == 3 ? 0x00 : 0x8A + v)); dsp.Write(b + 6, (byte)(0xE0 - v * 0x10)); dsp.Write(b + 7, 0x7F);
        }
        sbyte[] fir = [0x40, 0x20, 0x10, 0x08, -0x08, 0x04, -0x02, 0x10];
        for (int t = 0; t < 8; t++) dsp.Write(t * 16 + 0x0F, (byte)fir[t]);
        dsp.Write(0x0C, 0x60); dsp.Write(0x1C, 0x60); dsp.Write(0x2C, 0x30); dsp.Write(0x3C, 0x28); dsp.Write(0x0D, 0x40);
        dsp.Write(0x2D, 0x02); dsp.Write(0x3D, 0x04); dsp.Write(0x4D, 0x09); dsp.Write(0x5D, 0x02);
        dsp.Write(0x6D, 0x80); dsp.Write(0x7D, 0x02); dsp.Write(0x6C, 0x1A); // echo writes on, noise rate 1Ah
        dsp.Write(0x4C, 0x3F);
        uint audio = 2166136261, visible = 2166136261;
        for (int i = 0; i < samples; i++)
        {
            if (i == 20000) dsp.Write(0x5C, 0x12);
            if (i == 20010) dsp.Write(0x5C, 0x00);
            if (i == 30000) { dsp.Write(0x12, 0x00); dsp.Write(0x13, 0x18); dsp.Write(0x4C, 0x12); }
            if (i == 45000) dsp.Write(0x3D, 0x00);
            dsp.Sample();
            if (!measure) continue;
            int outL = (int)OutLField.GetValue(dsp)!, outR = (int)OutRField.GetValue(dsp)!;
            audio = Fnv(Fnv(audio, outL), outR);
            for (int r = 0; r < 128; r += 4) visible = Fnv(visible, dsp.Read(r) | dsp.Read(r + 1) << 8 | dsp.Read(r + 2) << 16 | dsp.Read(r + 3) << 24);
        }
        for (int a = 0; a < ram.Length; a += 4) visible = Fnv(visible, BitConverter.ToInt32(ram, a));
        return (audio, visible);
    }

    /// <summary>A PlayStation SPU run on its own (a machine with no BIOS code run): eight voices of SPU-ADPCM made here (every
    /// filter, shifts 4-11, a loop), pitches from 0400h to 3F00h, pitch modulation, a noise voice, reverb on three voices, the
    /// capture buffers (voices 1 and 3), ADSR with key-off and key-on part way. Returns the hash of the output and the hash of
    /// what the CPU can read (every SPU port after every sample, then the 512 KB of sound RAM with the captures and the reverb
    /// area). <paramref name="measure"/> false: no hashes (a speed run); <paramref name="loud"/>: every voice sounding (not the
    /// recorded run).</summary>
    internal static (uint Audio, uint Visible) Ps1Scenario(Action<Spu>? setup, int samples = 44100, bool measure = true, bool loud = false)
    {
        var m = new Psx();
        var spu = m.Spu;
        setup?.Invoke(spu);
        uint seed = 777;
        for (int blk = 0; blk < 24; blk++)
        {
            int a = 0x1000 + blk * 16;
            int shift = 4 + blk % 8, filter = blk / 3 % 5;
            spu.Ram[a] = (byte)(shift | filter << 4);
            spu.Ram[a + 1] = (byte)(blk == 4 ? 4 : blk == 23 ? 3 : 0);
            for (int k = 0; k < 14; k++)
            {
                seed = seed * 1103515245 + 12345;
                int lo = (int)(Math.Sin((blk * 28 + k * 2) * 0.17) * 4 + (seed >> 29) - 3) & 0xF;
                int hi = (int)(Math.Sin((blk * 28 + k * 2 + 1) * 0.17) * 4 + (seed >> 26 & 7) - 3) & 0xF;
                spu.Ram[a + 2 + k] = (byte)(hi << 4 | lo);
            }
        }
        void W(int o, int v) => spu.Write((uint)o, (ushort)v);
        int[] pitch = [0x0400, 0x1000, 0x0C37, 0x1F00, 0x0745, 0x2A00, 0x3F00, 0x0E00];
        for (int v = 0; v < 8; v++)
        {
            int b = 0xC00 + v * 16;
            W(b + 0, 0x1800 + v * 0x200); W(b + 2, 0x2800 - v * 0x200); W(b + 4, pitch[v]); W(b + 6, 0x1000 >> 3);
            // the recorded run: only voice 0 attacks fast (the others' attack shifts are 18-30, near silent for the whole second);
            // loud: every voice attacks within a few samples (shift v), so pitch modulation and the captures carry real sound
            W(b + 8, loud ? v << 10 | 0xFA : 0x80FF - v * 0x0811); W(b + 0xA, 0x5FC8 + v * 0x40 & 0xFFFF);
        }
        W(0xD80, 0x3000); W(0xD82, 0x3000); W(0xD84, 0x2000); W(0xD86, 0x2000);
        W(0xD90, 0x0004); W(0xD94, 0x0020); W(0xD98, 0x0083);
        W(0xDA2, 0x7000); // the reverb area from 38000h
        int[] rev = [0x00E3, 0x00A9, 0x6F60, 0x4FA8, 0xBCE0, 0x4510, 0xBEF0, 0xB4C0, 0x5280, 0x4EC0, 0x0904, 0x0076, 0x0824, 0x065F, 0x07A2, 0x0616,
            0x076C, 0x05ED, 0x05EC, 0x042E, 0x050F, 0x0305, 0x0462, 0x02B7, 0x042F, 0x0265, 0x03DA, 0x0230, 0x01EF, 0x0157, 0x0100, 0x8000];
        for (int k = 0; k < 32; k++) W(0xDC0 + k * 2, rev[k]);
        W(0xDAA, 0xC080 | 0x0300 | 0x0040); // on, unmuted, reverb writes on, noise step and shift, the IRQ enabled
        W(0xDA4, 0x1100 >> 3); // the IRQ address inside the sample
        W(0xD88, 0x00FF);
        uint audio = 2166136261, visible = 2166136261;
        var drain = new short[64];
        for (int i = 0; i < samples; i++)
        {
            if (i == 15000) W(0xD8C, 0x0012);
            if (i == 22000) { W(0xC14, 0x1800); W(0xD88, 0x0012); }
            if (i == 30000) W(0xD94, 0x0000);
            m.Cycles += Spu.SampleCycles;
            spu.CatchUp();
            int n = spu.Drain(drain);
            if (!measure) continue;
            for (int k = 0; k < n; k++) audio = Fnv(audio, drain[k]);
            for (int o = 0xC00; o < 0xE60; o += 2) visible = Fnv(visible, (int)spu.Read((uint)o));
            visible = Fnv(visible, spu.IrqFlag ? 1 : 0);
        }
        for (int a = 0; a < spu.Ram.Length; a += 4) visible = Fnv(visible, BitConverter.ToInt32(spu.Ram, a));
        return (audio, visible);
    }
}
