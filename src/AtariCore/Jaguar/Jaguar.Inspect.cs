using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using NesCore;
using NesCore.Inspect;

namespace AtariCore;

/// <summary>
/// The Jaguar as the debug viewers see it (<see cref="NesCore.Inspect"/>). Sprites: once a viewer has asked, every bit-mapped
/// object the Object Processor draws is noted with its header as it began (Tom.Inspect.cs), and the last frame's are shown, each
/// as its whole bitmap at one pixel a source pixel (a scaled object unscaled), in the colours of the mode now (CRY, RGB16 or 24-bit
/// RGB, the CLUT for 1-8 bits a pixel); its place is its line buffer X and the picture row it began on. The layer is the largest
/// of those objects (most games' frame buffer). The 256 CLUT entries; the DAC's two sides with a debug mute. No tiles. Reads only.
/// </summary>
public sealed partial class Jaguar : ISpriteInspector, ITileInspector, ILayerInspector, IPaletteInspector, ISoundInspector
{
    const int MaxSide = 1024;

    /// <summary>Bit 0: the left side is left out of the output, bit 1 the right. Debug only: hosts clear it in netplay and
    /// hardcore mode; not in any state or movie.</summary>
    [NonState] public int MuteMask;
    [NonState] SoundHistory? _soundHistory;

    IReadOnlyList<Tom.ObjectEntry> Objects()
    {
        Tom.LogObjects();
        return Tom.LastFrameObjects;
    }

    /// <summary>A phrase of DRAM or the cartridge (0 elsewhere: no register is read).</summary>
    ulong PeekPhrase(uint a)
    {
        a &= 0xFFFFF8;
        if (a < 0x800000) return MemoryConfigured ? BinaryPrimitives.ReadUInt64BigEndian(Dram.AsSpan((int)(a & 0x1FFFFF), 8)) : 0;
        if (a < 0xE00000)
        {
            long off = (a - 0x800000) & _cartMask;
            if (off + 8 <= _cart.Length) return BinaryPrimitives.ReadUInt64BigEndian(_cart.AsSpan((int)off, 8));
        }
        return 0;
    }

    /// <summary>A 16-bit pixel as the mode now shows it.</summary>
    uint Shown16(ushort p)
    {
        int vmode = Tom.Vmode, mode = vmode >> 1 & 3;
        bool rgb = (vmode & 0x100) != 0 ? (p & 1) != 0 : mode != 0;
        return rgb ? JaguarColour.Rgb16(p) : _cry[p];
    }

    static (int W, int H) ObjectSize(Tom.ObjectEntry e)
    {
        int depth = Math.Min(5, (int)(e.P1 >> 12 & 7));
        int w = (int)(e.P1 >> 28 & 0x3FF) * (64 >> depth);
        int h = (int)(e.P0 >> 14 & 0x3FF);
        w = Math.Clamp(w, 1, MaxSide);
        h = Math.Clamp(h, 1, MaxSide);
        return (w, h);
    }

    void RenderObject(Tom.ObjectEntry e, Span<uint> dest)
    {
        var (w, h) = ObjectSize(e);
        dest[..(w * h)].Clear();
        uint data = (uint)(e.P0 >> 43) << 3;
        int depth = Math.Min(5, (int)(e.P1 >> 12 & 7));
        int pitch = (int)(e.P1 >> 15 & 7), dwidth = (int)(e.P1 >> 18 & 0x3FF), iwidth = (int)(e.P1 >> 28 & 0x3FF);
        int index = (int)(e.P1 >> 38 & 0x7F);
        bool reflect = (e.P1 >> 45 & 1) != 0, trans = (e.P1 >> 47 & 1) != 0;
        int bpp = 1 << depth, perPhrase = 64 >> depth;
        ulong mask = depth == 5 ? 0xFFFFFFFFUL : (1UL << bpp) - 1;
        int palHigh = (index << 1) & ~((1 << bpp) - 1) & 0xFF;
        for (int y = 0; y < h; y++)
        {
            uint row = data + (uint)(y * dwidth * 8);
            for (int ph = 0; ph < iwidth; ph++)
            {
                ulong phrase = PeekPhrase(row + (uint)(ph * 8 * pitch));
                for (int k = 0; k < perPhrase; k++)
                {
                    int x = ph * perPhrase + k;
                    if (x >= w) break;
                    uint pix = (uint)(phrase >> (64 - bpp * (k + 1)) & mask);
                    if (trans && pix == 0) continue;
                    uint c = depth == 5 ? 0xFF000000u | (pix >> 16 & 0xFF) << 16 | (pix >> 16 & 0xFF00) | (pix & 0xFF)
                        : Shown16(depth < 4 ? Tom.Clut[palHigh | (int)pix] : (ushort)pix);
                    dest[y * w + (reflect ? w - 1 - x : x)] = c;
                }
            }
        }
    }

    /// <summary>The picture column showing line buffer pixel <paramref name="x"/> (the nearest at or after it).</summary>
    int ColumnOf(int x)
    {
        for (int c = 0; c < _shownWidth; c++) if (_colPixel[c] >= x) return c;
        return _shownWidth;
    }

    // ---------------------------------------------------------------- objects

    int ISpriteInspector.SpriteCount => Objects().Count;

    void ISpriteInspector.GetSprite(int index, out SpriteInfo info)
    {
        var list = Objects();
        InspectGuard.Index(index, list.Count);
        var e = list[index];
        var (w, h) = ObjectSize(e);
        int xpos = (int)(e.P1 & 0xFFF) << 20 >> 20;
        int depth = Math.Min(5, (int)(e.P1 >> 12 & 7));
        bool scaled = (e.P0 & 7) == 1;
        info = new SpriteInfo
        {
            RawX = xpos, RawY = (int)(e.P0 >> 3 & 0x7FF), X = ColumnOf(xpos), Y = e.Row, Width = w, Height = h,
            Tile = (int)((e.P0 >> 43) << 3), Palette = depth < 4 ? (int)(e.P1 >> 38 & 0x7F) * 2 / 16 & 15 : 0,
            Note = string.Create(CultureInfo.InvariantCulture,
                $"object ${e.Address:X6}, data ${(e.P0 >> 43) << 3:X6}, {1 << depth} bits a pixel{(scaled ? $", scaled {(e.P2 & 0xFF) / 32.0:0.##} x {(e.P2 >> 8 & 0xFF) / 32.0:0.##}" : "")}{((e.P1 >> 45 & 1) != 0 ? ", reflected" : "")}{((e.P1 >> 46 & 1) != 0 ? ", read-modify-write" : "")}{((e.P1 >> 47 & 1) != 0 ? ", transparent" : "")}{(e.Row < 0 ? ", began off the picture" : "")}"),
        };
    }

    void ISpriteInspector.RenderSprite(int index, Span<uint> dest)
    {
        var list = Objects();
        InspectGuard.Index(index, list.Count);
        RenderObject(list[index], dest);
    }

    // ---------------------------------------------------------------- the largest object

    Tom.ObjectEntry? Largest()
    {
        Tom.ObjectEntry? best = null;
        int area = 0;
        foreach (var e in Objects())
        {
            var (w, h) = ObjectSize(e);
            if (w * h > area) { area = w * h; best = e; }
        }
        return best;
    }

    int ILayerInspector.LayerCount => 1;

    void ILayerInspector.GetLayer(int layer, out LayerInfo info)
    {
        InspectGuard.Index(layer, 1);
        var e = Largest();
        var (w, h) = e != null ? ObjectSize(e) : (16, 16);
        info = new LayerInfo
        {
            Name = "Largest object (frame buffer)", MapWidth = w, MapHeight = h, ViewWidth = w, ViewHeight = h, Enabled = e != null,
            Note = e == null ? "no bit-mapped object noted yet (from the next frame)"
                : string.Create(CultureInfo.InvariantCulture, $"object ${e.Address:X6}, data ${(e.P0 >> 43) << 3:X6}, {w} x {h}, OLP ${Tom.Olp:X6}, VMODE ${Tom.Vmode:X4}"),
        };
    }

    void ILayerInspector.RenderLayer(int layer, Span<uint> dest)
    {
        InspectGuard.Index(layer, 1);
        var e = Largest();
        if (e == null) { dest[..256].Fill(0xFF000000u); return; }
        RenderObject(e, dest);
    }

    string ILayerInspector.DescribeMapPosition(int layer, int x, int y)
    {
        InspectGuard.Index(layer, 1);
        var e = Largest();
        if (e == null) return "";
        var (w, h) = ObjectSize(e);
        if ((uint)x >= w || (uint)y >= h) return "";
        int depth = Math.Min(5, (int)(e.P1 >> 12 & 7));
        int dwidth = (int)(e.P1 >> 18 & 0x3FF), pitch = (int)(e.P1 >> 15 & 7), perPhrase = 64 >> depth;
        uint a = ((uint)(e.P0 >> 43) << 3) + (uint)(y * dwidth * 8) + (uint)(x / perPhrase * 8 * pitch) + (uint)(x % perPhrase * (1 << depth) / 8);
        return string.Create(CultureInfo.InvariantCulture, $"({x},{y})  ${a:X6}");
    }

    // ---------------------------------------------------------------- tiles: none

    int ITileInspector.TileSheetCount => 0;

    void ITileInspector.GetTileSheet(int sheet, out TileSheetInfo info)
    {
        InspectGuard.Index(sheet, 0);
        info = default;
    }

    void ITileInspector.RenderTileSheet(int sheet, int palette, Span<uint> dest) => InspectGuard.Index(sheet, 0);

    // ---------------------------------------------------------------- the CLUT

    int IPaletteInspector.PaletteCount => 16;

    int IPaletteInspector.ColorsPerPalette => 16;

    string IPaletteInspector.PaletteName(int palette)
    {
        InspectGuard.Index(palette, 16);
        return string.Create(CultureInfo.InvariantCulture, $"CLUT {palette * 16}-{palette * 16 + 15}");
    }

    uint IPaletteInspector.PaletteColor(int palette, int index)
    {
        InspectGuard.Index(palette, 16);
        InspectGuard.Index(index, 16);
        return Shown16(Tom.Clut[palette * 16 + index]);
    }

    int IPaletteInspector.PaletteRawValue(int palette, int index)
    {
        InspectGuard.Index(palette, 16);
        InspectGuard.Index(index, 16);
        return Tom.Clut[palette * 16 + index];
    }

    // ---------------------------------------------------------------- the DAC

    void RecordSoundHistory(SoundHistory h)
    {
        bool on = Jerry.AudioOn;
        float l = on ? Jerry.Left / 32768f : 0, r = on ? Jerry.Right / 32768f : 0;
        h.Put(0, l);
        h.Put(1, r);
        h.Put(2, ((MuteMask & 1) != 0 ? 0 : l) / 2 + ((MuteMask & 2) != 0 ? 0 : r) / 2);
        h.Next();
    }

    int ISoundInspector.SoundChannelCount => 2;

    int ISoundInspector.SoundChannelMaxLevel(int channel) { InspectGuard.Index(channel, 2); return 128; }

    string ISoundInspector.SoundChannelName(int channel) { InspectGuard.Index(channel, 2); return channel == 0 ? "DAC left" : "DAC right"; }

    string ISoundInspector.SoundChannelState(int channel)
    {
        InspectGuard.Index(channel, 2);
        int v = channel == 0 ? Jerry.Left : Jerry.Right;
        return string.Create(CultureInfo.InvariantCulture, $"{(Jerry.AudioOn ? "on" : "muted by the joystick register")}, latch {v}, SCLK {Jerry.Sclk}, SMODE ${Jerry.Smode:X2}");
    }

    int ISoundInspector.SoundChannelLevel(int channel)
    {
        InspectGuard.Index(channel, 2);
        return Jerry.AudioOn ? Math.Abs(channel == 0 ? Jerry.Left : Jerry.Right) >> 8 : 0;
    }

    bool ISoundInspector.SoundChannelMuted(int channel) { InspectGuard.Index(channel, 2); return (MuteMask >> channel & 1) != 0; }

    void ISoundInspector.SetSoundChannelMuted(int channel, bool muted)
    {
        InspectGuard.Index(channel, 2);
        MuteMask = muted ? MuteMask | 1 << channel : MuteMask & ~(1 << channel);
    }

    void ISoundInspector.SetSoundHistory(bool on)
    {
        _soundHistory ??= new SoundHistory(2);
        _soundHistory.Set(on);
    }

    int ISoundInspector.SoundChannelHistory(int channel, Span<float> dest)
    {
        InspectGuard.Index(channel, 3);
        return _soundHistory?.Copy(channel, dest) ?? 0;
    }

    string ISoundInspector.SoundDescription()
    {
        var sb = new StringBuilder();
        var s = (ISoundInspector)this;
        for (int c = 0; c < 2; c++) sb.Append(s.SoundChannelName(c)).Append(": ").Append(s.SoundChannelState(c)).Append("\r\n");
        sb.Append("the DSP makes the sound: its program, not channels, decides the voices\r\n");
        return sb.ToString();
    }
}
