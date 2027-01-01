namespace N64Core;

/// <summary>
/// What the emulation thread knows of the commands it sends the worker: the texture image, colour image, Z image, scissor
/// and other modes as the commands set them (a copy, since the worker's own fields change behind it), from which each load
/// marks the RDRAM it reads and each draw the framebuffer and Z rows it may write (<see cref="RdpFence"/>). A draw stays
/// inside the scissor's rows and the colour image's width, so its pages are the rows from the scissor's top to its bottom.
/// </summary>
public sealed partial class Rdp
{
    [NonState] readonly RdpFence _fence;
    [NonState] uint _hTexAddr, _hColorAddr, _hZAddr;
    [NonState] int _hTexSize, _hTexWidth = 1, _hColorSize, _hColorWidth = 1, _hScissorYh, _hScissorYl = 240 << 2;
    [NonState] ulong _hOtherModes;

    /// <summary>The times the emulation thread met a page the worker was still using and waited (the tests, the speed report).</summary>
    public long FenceWaits => _fence.Hits;

    /// <summary>The emulation thread's copy is taken from the RDP's own state (after a reset or a state load, the worker idle).</summary>
    void CopyHazardState()
    {
        _hTexAddr = TexAddr; _hTexSize = TexSize; _hTexWidth = TexWidth;
        _hColorAddr = ColorAddr; _hColorSize = ColorSize; _hColorWidth = ColorWidth; _hZAddr = ZAddr;
        _hScissorYh = ScissorYh; _hScissorYl = ScissorYl;
        _hOtherModes = OtherModes;
    }

    /// <summary>Waits until the worker has finished the commands up to position <paramref name="pos"/> (an access to a page
    /// they use).</summary>
    internal void WaitFor(long pos)
    {
        Publish();
        WaitUntil(pos);
    }

    /// <summary>Notes what command <paramref name="c"/> (ending at ring position <paramref name="pos"/>) sets, reads and writes.</summary>
    void MarkPages(ReadOnlySpan<ulong> c, long pos)
    {
        ulong w = c[0];
        int op = (int)(w >> 56) & 0x3F;
        switch (op)
        {
            case 0x2D: _hScissorYh = (int)(w >> 32) & 0xFFF; _hScissorYl = (int)w & 0xFFF; break;
            case 0x2F: _hOtherModes = w; break;
            case 0x3D: _hTexSize = (int)(w >> 51) & 3; _hTexWidth = (int)((w >> 32) & 0x3FF) + 1; _hTexAddr = (uint)w & 0xFFFFFF; break;
            case 0x3E: _hZAddr = (uint)w & 0xFFFFFF; break;
            case 0x3F: _hColorSize = (int)(w >> 51) & 3; _hColorWidth = (int)((w >> 32) & 0x3FF) + 1; _hColorAddr = (uint)w & 0xFFFFFF; break;
            case 0x30: case 0x33: case 0x34: MarkLoad(op, w, pos); break;
            case >= 0x08 and <= 0x0F:
                // a triangle's rows run from its top (YH) to the line above its bottom (YL), inside the scissor (Rdp.Raster.cs)
                MarkDraw(pos, Math.Max(Sx((long)w, 14), _hScissorYh) >> 2, ((Math.Min(Sx((long)(w >> 32), 14), _hScissorYl) - 1) >> 2) + 1, (op & 1) != 0);
                break;
            case 0x24: case 0x25: case 0x36:
                // a rectangle's from YH to YL (the last row itself in copy and fill mode)
                MarkDraw(pos, Math.Max((int)w & 0xFFF, _hScissorYh) >> 2, Math.Min((((int)(w >> 32) & 0xFFF) >> 2) + 1, (_hScissorYl + 3) >> 2), false);
                break;
        }
    }

    /// <summary>The texture image bytes a LOAD_TLUT, LOAD_BLOCK or LOAD_TILE reads (a superset: whole rows, rounded out).</summary>
    void MarkLoad(int op, ulong w, long pos)
    {
        int sl = (int)(w >> 44) & 0xFFF, tl = (int)(w >> 32) & 0xFFF, sh = (int)(w >> 12) & 0xFFF, th = (int)w & 0xFFF;
        int bits = 4 << _hTexSize;
        long lo, hi;
        switch (op)
        {
            case 0x33: // LOAD_BLOCK: (sh - sl + 1) texels from (sl, tl), at most 2048, in 64-bit words
                {
                    long texels = Math.Min(sh - sl + 1, 2048);
                    if (texels <= 0) return;
                    lo = _hTexAddr + (((long)tl * _hTexWidth + sl) * bits >> 3);
                    hi = lo + ((texels * bits + 63) >> 6) * 8;
                    break;
                }
            case 0x30: // LOAD_TLUT: one row of 16-bit entries
                lo = _hTexAddr + ((long)(tl >> 2) * _hTexWidth + (sl >> 2)) * 2;
                hi = lo + (Math.Min((sh >> 2) - (sl >> 2) + 1, 256) + 1) * 2L;
                break;
            default: // LOAD_TILE: texels (s0..s1, t0..t1), at most 1024 each way, from the first to the last
                {
                    int s0 = sl >> 2, t0 = tl >> 2, s1 = Math.Min(sh >> 2, s0 + 1023), t1 = Math.Min(th >> 2, t0 + 1023);
                    if (t1 < t0 || s1 < s0) return;
                    lo = _hTexAddr + (((long)t0 * _hTexWidth + s0) * bits >> 3);
                    hi = _hTexAddr + ((((long)t1 * _hTexWidth + s1 + 1) * bits + 7) >> 3) + 4;
                    break;
                }
        }
        _fence.Mark(lo, hi - lo + 8, pos, write: false);
    }

    /// <summary>A triangle or rectangle: the colour image rows <paramref name="y0"/> to <paramref name="y1"/> (exclusive, the
    /// primitive's own rows inside the scissor), and the Z image's when the pixels compare or update Z (a triangle with Z,
    /// <paramref name="hasZ"/>, or the primitive depth, in one or two cycles: the pixel pipeline reads and writes both there).
    /// The scissor's rows and every Z mode marked pages a primitive never reaches: Banjo-Kazooie's command lists share a page
    /// with them, and each list the CPU started waited for the worker.</summary>
    void MarkDraw(long pos, int y0, int y1, bool hasZ)
    {
        if (y1 <= y0) return;
        int bytes = _hColorSize == 3 ? 4 : _hColorSize == 2 ? 2 : 1;
        long row = (long)_hColorWidth * bytes;
        _fence.Mark(_hColorAddr + y0 * row, (y1 - y0) * row, pos, write: true);
        if (((_hOtherModes >> 4) & 3) != 0 && (hasZ || ((_hOtherModes >> 2) & 1) != 0) && ((_hOtherModes >> 52) & 3) < 2)
        {
            long zrow = (long)_hColorWidth * 2;
            _fence.Mark(_hZAddr + y0 * zrow, (y1 - y0) * zrow, pos, write: true);
        }
    }
}
