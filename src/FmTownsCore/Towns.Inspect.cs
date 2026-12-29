using System.Globalization;
using NesCore;
using NesCore.Inspect;

namespace FmTownsCore;

// What the debug viewers see of the FM Towns (FmTowns.Inspect.cs): each VRAM layer drawn from its start address and line offset
// in its format, the 1024 sprite entries and their patterns, the palettes, and the waveform history of the YM2612's and the
// RF5C68's channels while a viewer shows it. Reads only.
public sealed partial class Towns
{
    internal const int FmChannels = 6, PcmChannels = 8, InspectChannels = FmChannels + PcmChannels;

    [NonState] internal SoundHistory? History;

    void RecordSoundHistory(SoundHistory h)
    {
        for (int c = 0; c < FmChannels; c++) h.Put(c, Fm.LastOutput[c] / 256f);
        for (int c = 0; c < PcmChannels; c++) h.Put(FmChannels + c, Pcm.ChannelValue(c) / 32768f);
        h.Put(InspectChannels, Math.Clamp((Fm.Left + Fm.Right + Pcm.Left + Pcm.Right) / 131072f, -1f, 1f));
        h.Next();
    }

    internal bool TwoLayers => (Voc[0] & 0x10) != 0;

    /// <summary>Layer <paramref name="l"/>'s format in bits a pixel (0: off) as the picture is composed.</summary>
    internal int LayerFormat(int l)
    {
        if (TwoLayers)
        {
            int f = (l == 0 ? Voc[0] : Voc[0] >> 2) & 3;
            if ((CrtOutput & (l == 0 ? 0x0C : 0x03)) == 0) return 0;
            return f switch { 1 => 4, 3 => 16, _ => 0 };
        }
        if (l != 0 || (CrtOutput & 0x0C) == 0) return 0;
        return (Voc[0] & 3) switch { 2 => 8, 3 => 16, _ => 0 };
    }

    /// <summary>Layer <paramref name="l"/>'s map: its format (off: shown as 16 or 8 bits), start, line bytes, size in pixels.</summary>
    internal (int Fmt, int Start, int LineBytes, int W, int H) LayerMap(int l)
    {
        int fmt = LayerFormat(l);
        if (fmt == 0) fmt = TwoLayers ? 16 : 8;
        int unit = TwoLayers ? 4 : 8;
        int fa = Crtc[0x11 + l * 4] * unit, lo = Crtc[0x14 + l * 4] * unit;
        if (l == 1 && TwoLayers && SpritesOn) fa += SpriteShown * 0x20000;
        int bytes = lo > 0 ? lo : 1024;
        int space = TwoLayers ? 0x40000 : 0x80000;
        int w = Math.Clamp(bytes * 8 / fmt, 16, 1024), h = Math.Clamp(space / bytes, 16, 1024);
        while (w * h > 1 << 20) h /= 2;
        return (fmt, fa, bytes, w, h);
    }

    internal void RenderLayerMap(int l, Span<uint> dest)
    {
        var (fmt, fa, bytes, w, h) = LayerMap(l);
        bool two = TwoLayers;
        int space = two ? 0x40000 : 0x80000;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int a = (fa + y * bytes + (x * fmt >> 3) % bytes) & (space - 1);
                uint argb;
                switch (fmt)
                {
                    case 4:
                        {
                            int b = two ? LayerByte(l, a) : Vram[a];
                            argb = _pal16Argb[(two ? l : 0) * 16 + ((x & 1) == 0 ? b & 15 : b >> 4)];
                            break;
                        }
                    case 8:
                        argb = _pal256Argb[two ? LayerByte(l, a) : Vram[a]];
                        break;
                    default:
                        {
                            int c = two ? LayerByte(l, a) | LayerByte(l, a + 1) << 8 : Vram[a] | Vram[(a + 1) & (space - 1)] << 8;
                            argb = Rgb15[c & 0x7FFF];
                            break;
                        }
                }
                dest[y * w + x] = argb;
            }
    }

    internal string LayerNote(int l)
    {
        var (fmt, fa, bytes, _, _) = LayerMap(l);
        int zoom = Crtc[0x1B] >> (l * 8);
        return string.Create(CultureInfo.InvariantCulture,
            $"{(LayerFormat(l) == 0 ? "off (drawn as " + fmt + " bits)" : fmt + " bits a pixel")}, start ${fa:X5}, {bytes} bytes a line, zoom {(zoom & 15) + 1} x {((zoom >> 4) & 15) + 1}, window {Crtc[0x09 + l * 2] & 0x7FF}-{Crtc[0x0A + l * 2] & 0x7FF} x {Crtc[0x0D + l * 2] & 0x7FF}-{Crtc[0x0E + l * 2] & 0x7FF}{(l == 1 && TwoLayers && SpritesOn ? $", sprite buffer {SpriteShown}" : "")}");
    }

    // ---------------------------------------------------------------- sprites

    internal int FirstSprite => (SpriteReg[0] | (SpriteReg[1] & 3) << 8) & 1023;

    internal bool SpritesShown => SpritesOn;

    /// <summary>Sprite <paramref name="i"/>'s entry: place (with the offset when its attribute asks), size and fields.</summary>
    internal (int X, int Y, int W, int H, int Attr, int Col) SpriteEntry(int i)
    {
        int e = i * 8;
        int sx = SpriteWord(e) & 0x1FF, sy = SpriteWord(e + 2) & 0x1FF;
        int attr = SpriteWord(e + 4), col = SpriteWord(e + 6);
        int ox = SpriteReg[2] | (SpriteReg[3] & 1) << 8, oy = SpriteReg[4] | (SpriteReg[5] & 1) << 8;
        if ((attr & 0x8000) != 0) { sx = (sx + ox) & 0x1FF; sy = (sy + oy) & 0x1FF; }
        return (sx, sy, (attr & 0x400) != 0 ? 8 : 16, (attr & 0x800) != 0 ? 8 : 16, attr, col);
    }

    /// <summary>Sprite <paramref name="i"/> as the sprite engine draws it (transparent: 0).</summary>
    internal void RenderSpriteEntry(int i, Span<uint> dest)
    {
        var (_, _, w, h, attr, col) = SpriteEntry(i);
        int rot = (attr >> 12) & 7, pattern = attr & 0x3FF;
        bool halfX = w == 8, halfY = h == 8, table = (col & 0x8000) != 0;
        int tableAt = (col & 0xFFF) * 32;
        for (int v = 0; v < h; v++)
            for (int u = 0; u < w; u++)
            {
                int pu = halfX ? u * 2 : u, pv = halfY ? v * 2 : v;
                (int px, int py) = rot switch
                {
                    0 => (pu, pv), 1 => (pu, 15 - pv), 2 => (15 - pu, pv), 3 => (15 - pu, 15 - pv),
                    4 => (15 - pv, 15 - pu), 5 => (15 - pv, pu), 6 => (pv, 15 - pu), _ => (pv, pu),
                };
                uint argb = 0;
                if (table)
                {
                    int b = SpriteRam[(pattern * 128 + py * 8 + (px >> 1)) & 0x1FFFF];
                    int n = (px & 1) == 0 ? b & 15 : b >> 4;
                    if (n != 0) argb = Rgb15[SpriteWord((tableAt + n * 2) & 0x1FFFF) & 0x7FFF];
                }
                else
                {
                    int c = SpriteWord((pattern * 128 + (py * 16 + px) * 2) & 0x1FFFF);
                    if ((c & 0x8000) == 0) argb = Rgb15[c & 0x7FFF];
                }
                dest[v * w + u] = argb;
            }
    }

    /// <summary>The 1024 sprite patterns, 32 across, as 16-colour patterns in <paramref name="colours"/> or (null) as 32768-colour
    /// ones.</summary>
    internal void RenderPatterns(uint[]? colours, Span<uint> dest)
    {
        for (int p = 0; p < 1024; p++)
            for (int py = 0; py < 16; py++)
                for (int px = 0; px < 16; px++)
                {
                    uint argb;
                    if (colours != null)
                    {
                        int b = SpriteRam[(p * 128 + py * 8 + (px >> 1)) & 0x1FFFF];
                        argb = colours[(px & 1) == 0 ? b & 15 : b >> 4];
                    }
                    else
                    {
                        int c = SpriteWord((p * 128 + (py * 16 + px) * 2) & 0x1FFFF);
                        argb = (c & 0x8000) != 0 ? 0xFF000000u : Rgb15[c & 0x7FFF];
                    }
                    dest[((p >> 5) * 16 + py) * 512 + (p & 31) * 16 + px] = argb;
                }
    }

    // ---------------------------------------------------------------- palettes

    /// <summary>Viewer palette <paramref name="p"/>: rows 0-15 of the 256-colour palette, then the two 16-colour ones.</summary>
    internal uint PaletteColour(int p, int i) => p < 16 ? _pal256Argb[p * 16 + i] : _pal16Argb[(p - 16) * 16 + i];

    internal int PaletteRaw(int p, int i)
    {
        int k = p < 16 ? p * 16 + i : (p - 16) * 16 + i;
        var t = p < 16 ? Pal256 : Pal16;
        return t[k * 3 + 1] << 16 | t[k * 3 + 2] << 8 | t[k * 3]; // as red, green, blue
    }

    internal string FmState(int c) => Fm.ChannelState(c);

    internal string FmDescription => Fm.Describe();

    internal int FmLevel(int c) => Math.Min(256, Math.Abs(Fm.LastOutput[c]));
}
