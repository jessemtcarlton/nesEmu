using System.Globalization;
using System.Text;
using NesCore;
using NesCore.Inspect;

namespace AtariCore;

/// <summary>
/// The Lynx as the debug viewers see it (<see cref="NesCore.Inspect"/>). Layers: the buffer the display shows (DISPADR), the one
/// Suzy draws into (VIDBAS) and the collision buffer (COLLBAS), 160 x 102 nibbles each in Mikey's pens. Sprites: once a viewer has
/// asked, every sprite control block Suzy draws is noted, and the last frame's are shown, each drawn again by a copy of Suzy
/// (Suzy.Inspect.cs) with the registers it was drawn with, at the place it painted on the screen (turned with a game played on
/// its side). The 16 pens; Mikey's four sound channels with a debug mute. No tiles. Reads only.
/// </summary>
public sealed partial class Lynx : ISpriteInspector, ITileInspector, ILayerInspector, IPaletteInspector, ISoundInspector
{
    static readonly string[] BufferNames = ["Display (DISPADR)", "Drawing buffer (VIDBAS)", "Collision buffer (COLLBAS)"];
    static readonly string[] TypeNames = ["background shadow", "background non-collide", "boundary shadow", "boundary", "normal", "non-collide", "XOR shadow", "shadow"];

    [NonState] Suzy? _shadowSuzy;
    [NonState] readonly int[] _spritePens = new int[Width * Height];
    [NonState] SoundHistory? _soundHistory;

    IReadOnlyList<Suzy.SpriteEntry> Sprites()
    {
        Suzy.LogSprites();
        return Suzy.LastFrameSprites;
    }

    /// <summary>Draws sprite <paramref name="i"/> again into <see cref="_spritePens"/> (-1: not painted); returns its box on the
    /// shown screen (turned as the picture is).</summary>
    (int X, int Y, int W, int H) Redraw(int i)
    {
        if (_shadowSuzy == null)
        {
            _shadowSuzy = new Suzy();
            _shadowSuzy.Attach(a => Ram[a & 0xFFFF], (_, _) => { });
        }
        Array.Fill(_spritePens, -1);
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
        var pens = _spritePens;
        _shadowSuzy.Redraw(Suzy.LastFrameSprites[i], (x, y, pen) =>
        {
            var (sx, sy) = Turn(x, y);
            pens[sy * VideoWidth + sx] = pen;
            if (sx < x0) x0 = sx;
            if (sx > x1) x1 = sx;
            if (sy < y0) y0 = sy;
            if (sy > y1) y1 = sy;
        });
        return x1 < 0 ? (0, 0, 0, 0) : (x0, y0, x1 - x0 + 1, y1 - y0 + 1);
    }

    /// <summary>Where buffer pixel (x, y) is on the shown screen.</summary>
    (int X, int Y) Turn(int x, int y)
    {
        if ((Mikey.DispCtl & 2) != 0) { x = Width - 1 - x; y = Height - 1 - y; }
        return Cart.Rotation switch { 1 => (Height - 1 - y, x), 2 => (y, Width - 1 - x), _ => (x, y) };
    }

    // ---------------------------------------------------------------- buffers

    int LayerBase(int layer) => layer switch { 0 => DisplayBase, 1 => Suzy.VidBas, _ => Suzy.CollBas };

    int ILayerInspector.LayerCount => BufferNames.Length;

    void ILayerInspector.GetLayer(int layer, out LayerInfo info)
    {
        InspectGuard.Index(layer, BufferNames.Length);
        info = new LayerInfo
        {
            Name = BufferNames[layer], MapWidth = Width, MapHeight = Height, ViewWidth = Width, ViewHeight = Height,
            Enabled = layer != 0 || (Mikey.DispCtl & 1) != 0,
            Note = string.Create(CultureInfo.InvariantCulture,
                $"${LayerBase(layer):X4}{(layer == 2 ? ", collision numbers as greys" : "")}{((Mikey.DispCtl & 2) != 0 ? ", the display is flipped" : "")}{(Cart.Rotation != 0 ? ", shown unturned" : "")}"),
        };
    }

    void ILayerInspector.RenderLayer(int layer, Span<uint> dest)
    {
        InspectGuard.Index(layer, BufferNames.Length);
        int b = LayerBase(layer);
        for (int y = 0; y < Height; y++)
            for (int i = 0; i < 80; i++)
            {
                byte v = Ram[(b + y * 80 + i) & 0xFFFF];
                int o = y * Width + i * 2;
                if (layer == 2)
                {
                    dest[o] = 0xFF000000u | (uint)((v >> 4) * 17) * 0x010101u;
                    dest[o + 1] = 0xFF000000u | (uint)((v & 15) * 17) * 0x010101u;
                }
                else
                {
                    dest[o] = Mikey.Colour(v >> 4);
                    dest[o + 1] = Mikey.Colour(v & 15);
                }
            }
    }

    string ILayerInspector.DescribeMapPosition(int layer, int x, int y)
    {
        InspectGuard.Index(layer, BufferNames.Length);
        if ((uint)x >= Width || (uint)y >= Height) return "";
        int a = (LayerBase(layer) + y * 80 + x / 2) & 0xFFFF;
        int v = (x & 1) == 0 ? Ram[a] >> 4 : Ram[a] & 15;
        return string.Create(CultureInfo.InvariantCulture, $"({x},{y})  ${a:X4}  {(layer == 2 ? "collision" : "pen")} {v:X}");
    }

    // ---------------------------------------------------------------- tiles: none

    int ITileInspector.TileSheetCount => 0;

    void ITileInspector.GetTileSheet(int sheet, out TileSheetInfo info)
    {
        InspectGuard.Index(sheet, 0);
        info = default;
    }

    void ITileInspector.RenderTileSheet(int sheet, int palette, Span<uint> dest) => InspectGuard.Index(sheet, 0);

    // ---------------------------------------------------------------- sprites

    int ISpriteInspector.SpriteCount => Sprites().Count;

    void ISpriteInspector.GetSprite(int index, out SpriteInfo info)
    {
        var list = Sprites();
        InspectGuard.Index(index, list.Count);
        var e = list[index];
        var (x, y, w, h) = Redraw(index);
        int bpp = (e.Ctl0 >> 6) + 1;
        info = new SpriteInfo
        {
            RawX = (short)e.HPos, RawY = (short)e.VPos, X = x, Y = y, Width = Math.Max(1, w), Height = Math.Max(1, h), Tile = e.Data, Palette = 0,
            Note = string.Create(CultureInfo.InvariantCulture,
                $"SCB ${e.Scb:X4}, data ${e.Data:X4}, {TypeNames[e.Ctl0 & 7]}, {bpp} bpp{((e.Ctl1 & 0x80) != 0 ? " literal" : "")}, size {e.HSiz / 256.0:0.##} x {e.VSiz / 256.0:0.##}{(e.Stretch != 0 || e.Tilt != 0 ? ", stretched / tilted" : "")}{((e.Ctl0 & 0x30) != 0 ? ", flipped" : "")}{(w == 0 ? ", off the screen" : "")}"),
        };
    }

    void ISpriteInspector.RenderSprite(int index, Span<uint> dest)
    {
        var list = Sprites();
        InspectGuard.Index(index, list.Count);
        var (x0, y0, w, h) = Redraw(index);
        int sw = Math.Max(1, w), sh = Math.Max(1, h);
        dest[..(sw * sh)].Clear();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int pen = _spritePens[(y0 + y) * VideoWidth + x0 + x];
                if (pen >= 0) dest[y * sw + x] = Mikey.Colour(pen);
            }
    }

    // ---------------------------------------------------------------- pens

    int IPaletteInspector.PaletteCount => 1;

    int IPaletteInspector.ColorsPerPalette => 16;

    string IPaletteInspector.PaletteName(int palette)
    {
        InspectGuard.Index(palette, 1);
        return "Pens (GREEN, BLUERED)";
    }

    uint IPaletteInspector.PaletteColor(int palette, int index)
    {
        InspectGuard.Index(palette, 1);
        InspectGuard.Index(index, 16);
        return Mikey.Colour(index);
    }

    int IPaletteInspector.PaletteRawValue(int palette, int index)
    {
        InspectGuard.Index(palette, 1);
        InspectGuard.Index(index, 16);
        return (Mikey.Green[index] & 0x0F) << 8 | Mikey.BlueRed[index];
    }

    // ---------------------------------------------------------------- sound

    void RecordSoundHistory(SoundHistory h, int l, int r)
    {
        for (int c = 0; c < 4; c++) h.Put(c, Mikey.AOutput[c] / 128f);
        h.Put(4, Math.Clamp((l + r) / 1024f, -1f, 1f));
        h.Next();
    }

    int ISoundInspector.SoundChannelCount => 4;

    int ISoundInspector.SoundChannelMaxLevel(int channel) { InspectGuard.Index(channel, 4); return 128; }

    string ISoundInspector.SoundChannelName(int channel) { InspectGuard.Index(channel, 4); return $"Channel {channel}"; }

    string ISoundInspector.SoundChannelState(int channel) { InspectGuard.Index(channel, 4); return Mikey.ChannelState(channel); }

    int ISoundInspector.SoundChannelLevel(int channel) { InspectGuard.Index(channel, 4); return Math.Abs((int)Mikey.AOutput[channel]); }

    bool ISoundInspector.SoundChannelMuted(int channel) { InspectGuard.Index(channel, 4); return (Mikey.MuteMask >> channel & 1) != 0; }

    void ISoundInspector.SetSoundChannelMuted(int channel, bool muted)
    {
        InspectGuard.Index(channel, 4);
        Mikey.MuteMask = muted ? Mikey.MuteMask | 1 << channel : Mikey.MuteMask & ~(1 << channel);
    }

    void ISoundInspector.SetSoundHistory(bool on)
    {
        _soundHistory ??= new SoundHistory(4);
        _soundHistory.Set(on);
    }

    int ISoundInspector.SoundChannelHistory(int channel, Span<float> dest)
    {
        InspectGuard.Index(channel, 5);
        return _soundHistory?.Copy(channel, dest) ?? 0;
    }

    string ISoundInspector.SoundDescription()
    {
        var sb = new StringBuilder();
        for (int c = 0; c < 4; c++) sb.Append("Channel ").Append(c).Append(": ").Append(Mikey.ChannelState(c)).Append("\r\n");
        sb.Append(string.Create(CultureInfo.InvariantCulture, $"stereo ${Mikey.Stereo:X2} (a set bit leaves the channel out of that side), pan ${Mikey.Pan:X2}\r\n"));
        return sb.ToString();
    }
}
