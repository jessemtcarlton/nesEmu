namespace AtariCore;

/// <summary>
/// The Object Processor (Technical Reference Manual, "Object Processor" and "Object Definitions"; docs/cleanroom/JAGUAR.md):
/// once per display line it walks the object list from OLP and draws into the line buffer being written. Bit-mapped and scaled
/// bit-mapped objects (1-32 bits a pixel, palette, transparency, reflection, read-modify-write), GPU objects (the GPU is
/// interrupted and the list waits for its write to OBF), branch objects (on VC, the OP flag, the second half line) and stop
/// objects (with the CPU interrupt). Header fields the hardware updates (HEIGHT, DATA, REMAINDER) are written back to memory.
/// </summary>
public sealed partial class Tom
{
    /// <summary>The last GPU object's phrase, read through OB0-OB3.</summary>
    public ulong ObjectPhrase;
    /// <summary>The longest a GPU object may hold the Object Processor, in GPU clocks (BeamRacer's guard against a GPU that
    /// never answers).</summary>
    const int GpuObjectBudget = 20000;

    ushort ObjectCode(uint off) => (ushort)(ObjectPhrase >> (48 - (int)(off - 0x10) * 8));

    /// <summary>Runs the object list for the current line into the line buffer being written.</summary>
    public void RunObjectList()
    {
        uint olp = Olp;
        uint addr = olp;
        uint high = olp & 0xC00000;
        int vc = Vc;
        for (int count = 0; count < 2048; count++)
        {
            ulong p0 = _j.Read64(addr);
            uint link = high | (uint)(p0 >> 24 & 0x7FFFF) << 3;
            switch ((int)(p0 & 7))
            {
                case 0:
                case 1:
                    DrawBitmap(addr, p0, vc);
                    addr = link;
                    break;
                case 2:
                    ObjectPhrase = p0;
                    _j.ServeGpuObject(GpuObjectBudget);
                    addr += 8;
                    break;
                case 3:
                {
                    int ypos = (int)(p0 >> 3 & 0x7FF);
                    bool taken = (int)(p0 >> 14 & 7) switch
                    {
                        0 => ypos == (vc & 0x7FF) || ypos == 0x7FF,
                        1 => ypos > (vc & 0x7FF),
                        2 => ypos < (vc & 0x7FF),
                        3 => (Reg[0x26 >> 1] & 1) != 0,
                        4 => (_j.Clock - LineStart) >= HalfLine,
                        _ => false,
                    };
                    addr = taken ? link : addr + 8;
                    break;
                }
                case 4:
                    ObjectPhrase = p0;
                    if ((p0 & 8) != 0) Interrupt(2);
                    return;
                default:
                    return;
            }
        }
    }

    void DrawBitmap(uint addr, ulong p0, int vc)
    {
        int ypos = (int)(p0 >> 3 & 0x7FF);
        int height = (int)(p0 >> 14 & 0x3FF);
        if ((vc & 0x7FF) < ypos || height == 0) return;
        bool scaled = (p0 & 7) == 1;
        ulong p1 = _j.Read64(addr + 8);
        ulong p2 = scaled ? _j.Read64(addr + 16) : 0;
        uint data = (uint)(p0 >> 43) << 3;

        int xpos = (int)(p1 & 0xFFF) << 20 >> 20;
        int depth = (int)(p1 >> 12 & 7);
        int pitch = (int)(p1 >> 15 & 7);
        int dwidth = (int)(p1 >> 18 & 0x3FF);
        int iwidth = (int)(p1 >> 28 & 0x3FF);
        int index = (int)(p1 >> 38 & 0x7F);
        bool reflect = (p1 >> 45 & 1) != 0, rmw = (p1 >> 46 & 1) != 0, trans = (p1 >> 47 & 1) != 0;
        int firstPix = (int)(p1 >> 49 & 0x3F);
        if (depth > 5) depth = 5;
        int bpp = 1 << depth;
        int perPhrase = 64 >> depth;
        int hscale = scaled ? (int)(p2 & 0xFF) : 32;

        DrawLine(data, pitch, iwidth, depth, bpp, perPhrase, xpos, reflect, rmw, trans, index, firstPix & (perPhrase - 1), hscale);

        // write back what the hardware updates
        if (!scaled)
        {
            height--;
            data += (uint)dwidth * 8;
        }
        else
        {
            int vscale = (int)(p2 >> 8 & 0xFF), rem = (int)(p2 >> 16 & 0xFF);
            rem -= 32;
            while (rem <= 0 && height > 0 && vscale > 0)
            {
                rem += vscale;
                height--;
                data += (uint)dwidth * 8;
            }
            if (vscale == 0) height = 0;
            if (rem < 0) rem = 0;
            p2 = (p2 & ~0xFF0000UL) | (ulong)(rem & 0xFF) << 16;
            _j.Write64(addr + 16, p2);
        }
        p0 = (p0 & ~(0x3FFUL << 14) & ~(0x1FFFFFUL << 43)) | (ulong)(height & 0x3FF) << 14 | (ulong)(data >> 3 & 0x1FFFFF) << 43;
        _j.Write64(addr, p0);
    }

    void DrawLine(uint data, int pitch, int iwidth, int depth, int bpp, int perPhrase, int x, bool reflect, bool rmw, bool trans,
        int index, int skip, int hscale)
    {
        ushort[] lb = LineBuffer;
        int bufBase = WriteB ? 720 : 0;
        int step = reflect ? -1 : 1;
        ulong pixMask = depth == 5 ? 0xFFFFFFFFUL : (1UL << bpp) - 1;
        int palHigh = (index << 1) & ~((1 << bpp) - 1) & 0xFF;
        int frac = 0;
        bool wide = depth == 5;
        int limit = wide ? 360 : 720;
        for (int ph = 0; ph < iwidth; ph++)
        {
            ulong phrase = _j.Read64(data);
            data += (uint)(8 * pitch);
            for (int k = ph == 0 ? skip : 0; k < perPhrase; k++)
            {
                uint pix = (uint)(phrase >> (64 - bpp * (k + 1)) & pixMask);
                frac += hscale;
                if (frac < 32) continue;
                bool transparent = trans && pix == 0;
                uint colour = depth < 4 ? Clut[palHigh | (int)pix] : pix;
                do
                {
                    if (!transparent && x >= 0 && x < limit)
                    {
                        if (wide)
                        {
                            int i = bufBase + 2 * x;
                            lb[i] = (ushort)(colour >> 16);
                            lb[i + 1] = (ushort)colour;
                        }
                        else
                        {
                            int i = bufBase + x;
                            lb[i] = rmw ? AddCry(lb[i], (ushort)colour) : (ushort)colour;
                        }
                    }
                    x += step;
                    frac -= 32;
                } while (frac >= 32);
            }
            if (x < -1024 || x > 2048) break;
        }
    }

    /// <summary>A read-modify-write object's pixel: signed offsets for the two colour nibbles and the intensity byte, the
    /// intensity saturating (the manual: "values are then signed offsets for intensity and the two colour vectors"; the colour
    /// nibbles wrap in BeamRacer's model, unverified).</summary>
    static ushort AddCry(ushort old, ushort add)
    {
        int y = Math.Clamp((old & 0xFF) + (sbyte)(add & 0xFF), 0, 255);
        int r = ((old >> 8 & 0xF) + ((add >> 8 & 0xF) << 28 >> 28)) & 0xF;
        int c = ((old >> 12) + ((add >> 12) << 28 >> 28)) & 0xF;
        return (ushort)(c << 12 | r << 8 | y);
    }
}
