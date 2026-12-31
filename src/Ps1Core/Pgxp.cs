namespace Ps1Core;

/// <summary>
/// Precise geometry (an optional enhancement, off by default): the GTE's screen positions kept at full precision, with each
/// vertex's depth, and followed to the GPU. RTPS / RTPT store a vertex as two 16-bit integers (SXY), which makes 3D models
/// wobble and jitter as they move; here every projected vertex also gets a floating-point copy (X, Y and its view depth) in
/// <see cref="X"/>, <see cref="Y"/>, <see cref="W"/>, under a tag. The tag travels with the 32-bit word as the game moves it:
/// the GTE's SXY FIFO, MFC2 / SWC2 out of it, LW / SW of the same word between CPU registers, RAM and the scratchpad, plain
/// moves (ADDU / OR with r0, ADDIU / ORI of 0), MTC2 / LWC2 back into the GTE, and SW or DMA into GP0. When the GPU gets a
/// polygon vertex whose word still equals the word the tag was made for, it uses the precise copy; anything else (a value
/// changed by arithmetic, half-word stores, a tag that was overwritten) fails that test and keeps the integer vertex.
/// <para>Nothing here is console state: the emulated CPU, GTE and GPU registers, RAM and VRAM are exactly as without it, so
/// the tables are not saved in states and are cleared after a state load (the next frame's vertices are tracked again). The
/// idea is the publicly described "keep the GTE's full-precision output and use it in the rasteriser"; this design is
/// BeamRacer's own (docs/cleanroom/PS1.md).</para>
/// </summary>
public sealed class Pgxp
{
    /// <summary>Precise vertices kept: a ring; tag 0 is "none".</summary>
    public const int PoolSize = 1 << 16;

    /// <summary>The precise screen X / Y (with the GTE's offset, without the GPU's drawing offset) and the view depth.</summary>
    public readonly float[] X = new float[PoolSize], Y = new float[PoolSize], W = new float[PoolSize];
    /// <summary>The GTE's screen offset X (OFX) the vertex was projected with: the centre of the projection, about which
    /// widescreen narrows it.</summary>
    public readonly float[] Cx = new float[PoolSize];
    /// <summary>The SXY word each precise vertex was made for (the test a tag must pass).</summary>
    public readonly uint[] Word = new uint[PoolSize];
    int _next;

    /// <summary>The tag of each word of RAM (2 MB) and of the scratchpad.</summary>
    public readonly int[] RamTag = new int[Psx.RamSize / 4];
    public readonly int[] ScratchTag = new int[Psx.ScratchSize / 4];
    /// <summary>The tag of each CPU register.</summary>
    public readonly int[] RegTag = new int[32];
    /// <summary>The tags of the GTE's SXY0-2.</summary>
    public readonly int[] SxyTag = new int[3];
    /// <summary>The tag of the word being written to GP0 now (set by SW and DMA around the write).</summary>
    public int Incoming;

    /// <summary>Forgets every tag (power on, a state load).</summary>
    public void Clear()
    {
        Array.Clear(Word);
        Array.Clear(RamTag);
        Array.Clear(ScratchTag);
        Array.Clear(RegTag);
        Array.Clear(SxyTag);
        Incoming = 0;
        _next = 0;
    }

    /// <summary>A new precise vertex for the SXY word <paramref name="word"/>; returns its tag.</summary>
    internal int Add(uint word, float x, float y, float w, float cx)
    {
        int t = ++_next & (PoolSize - 1);
        if (t == 0) t = ++_next & (PoolSize - 1);
        X[t] = x; Y[t] = y; W[t] = w; Cx[t] = cx; Word[t] = word;
        return t;
    }

    /// <summary>The RTPS / RTPT result: the SXY FIFO moves and its new entry gets <paramref name="tag"/> (0: none).</summary>
    internal void PushSxy(int tag)
    {
        SxyTag[0] = SxyTag[1];
        SxyTag[1] = SxyTag[2];
        SxyTag[2] = tag;
    }

    /// <summary>Whether <paramref name="tag"/> holds the precise copy of <paramref name="word"/>.</summary>
    public bool Matches(int tag, uint word) => tag > 0 && tag < PoolSize && Word[tag] == word;

    /// <summary>The tag of the word at CPU address <paramref name="a"/> (RAM or the scratchpad; 0 elsewhere).</summary>
    internal int MemTag(uint a)
    {
        uint p = R3000A.Physical(a);
        if (p < 0x00800000) return RamTag[(p & 0x1FFFFF) >> 2];
        if ((p & 0xFFFFFC00) == 0x1F800000) return ScratchTag[(p & 0x3FF) >> 2];
        return 0;
    }

    /// <summary>A word was stored at CPU address <paramref name="a"/> from something with <paramref name="tag"/>.</summary>
    internal void SetMemTag(uint a, int tag)
    {
        uint p = R3000A.Physical(a);
        if (p < 0x00800000) RamTag[(p & 0x1FFFFF) >> 2] = tag;
        else if ((p & 0xFFFFFC00) == 0x1F800000) ScratchTag[(p & 0x3FF) >> 2] = tag;
    }

    /// <summary>The tag of GTE data register <paramref name="r"/> (SXY0-2, SXYP reads SXY2; 0 for the rest).</summary>
    internal int GteTag(int r) => r is >= 12 and <= 15 ? SxyTag[Math.Min(r, 14) - 12] : 0;

    /// <summary>MTC2 / LWC2 into GTE data register <paramref name="r"/> with <paramref name="tag"/> (SXYP pushes the FIFO).</summary>
    internal void SetGteTag(int r, int tag)
    {
        if (r is >= 12 and <= 14) SxyTag[r - 12] = tag;
        else if (r == 15) PushSxy(tag);
    }
}
