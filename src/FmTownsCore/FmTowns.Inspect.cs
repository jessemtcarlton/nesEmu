using System.Globalization;
using System.Text;
using NesCore.Inspect;

namespace FmTownsCore;

/// <summary>
/// The FM Towns as the debug viewers see it (<see cref="NesCore.Inspect"/>; Towns.Inspect.cs): the VRAM layers (two, or the one
/// of the single-layer modes) from their start address and line offset in their format; the 1024 sprite entries from the first
/// the sprite registers name, in the sprite layer's coordinates; the sprite patterns as 16-colour and 32768-colour tiles; the
/// 256-colour palette in 16 rows and the two 16-colour palettes; the YM2612's six FM channels and the RF5C68's eight PCM channels
/// with a debug mute. Reads only.
/// </summary>
public sealed partial class FmTowns : ISpriteInspector, ITileInspector, ILayerInspector, IPaletteInspector, ISoundInspector
{
    const int Sprites = 1024, Palettes = 18;

    Towns M => Machine;

    int Layers => M.TwoLayers ? 2 : 1;

    // ---------------------------------------------------------------- layers

    int ILayerInspector.LayerCount => Layers;

    void ILayerInspector.GetLayer(int layer, out LayerInfo info)
    {
        InspectGuard.Index(layer, Layers);
        var (_, _, _, w, h) = M.LayerMap(layer);
        info = new LayerInfo
        {
            Name = M.TwoLayers ? string.Create(CultureInfo.InvariantCulture, $"Layer {layer}{(layer == 1 && M.SpritesShown ? " (sprites)" : "")}") : "Screen",
            MapWidth = w, MapHeight = h, ViewWidth = Math.Min(w, FrameWidth), ViewHeight = Math.Min(h, FrameHeight),
            Enabled = M.LayerFormat(layer) != 0, Note = M.LayerNote(layer),
        };
    }

    void ILayerInspector.RenderLayer(int layer, Span<uint> dest)
    {
        InspectGuard.Index(layer, Layers);
        M.RenderLayerMap(layer, dest);
    }

    string ILayerInspector.DescribeMapPosition(int layer, int x, int y)
    {
        InspectGuard.Index(layer, Layers);
        var (fmt, fa, bytes, w, h) = M.LayerMap(layer);
        if ((uint)x >= w || (uint)y >= h) return "";
        return string.Create(CultureInfo.InvariantCulture, $"({x},{y})  layer offset ${fa + y * bytes + (x * fmt >> 3) % bytes:X5}");
    }

    // ---------------------------------------------------------------- sprite patterns

    int ITileInspector.TileSheetCount => 2;

    void ITileInspector.GetTileSheet(int sheet, out TileSheetInfo info)
    {
        InspectGuard.Index(sheet, 2);
        info = new TileSheetInfo
        {
            Name = sheet == 0 ? "Sprite patterns, 16 colours (16 x 16, 128 bytes)" : "Sprite patterns, 32768 colours (16 x 16, 512 bytes from pattern x 128)",
            Columns = 64, Rows = 64, BitsPerPixel = sheet == 0 ? 4 : 16, BaseAddress = 0, BytesPerTile = 32,
        };
    }

    void ITileInspector.RenderTileSheet(int sheet, int palette, Span<uint> dest)
    {
        InspectGuard.Index(sheet, 2);
        InspectGuard.Index(palette, Palettes);
        uint[]? colours = null;
        if (sheet == 0)
        {
            colours = new uint[16];
            for (int i = 0; i < 16; i++) colours[i] = M.PaletteColour(palette, i);
        }
        M.RenderPatterns(colours, dest);
    }

    // ---------------------------------------------------------------- sprites

    int ISpriteInspector.SpriteCount => Sprites;

    void ISpriteInspector.GetSprite(int index, out SpriteInfo info)
    {
        InspectGuard.Index(index, Sprites);
        var (x, y, w, h, attr, col) = M.SpriteEntry(index);
        bool drawn = M.SpritesShown && index >= M.FirstSprite && (col & 0x2000) == 0;
        info = new SpriteInfo
        {
            RawX = x, RawY = y, X = x, Y = y, Width = w, Height = h, Tile = attr & 0x3FF, Palette = (col & 0x8000) != 0 ? col & 0xFFF : -1,
            Note = string.Create(CultureInfo.InvariantCulture,
                $"{(drawn ? "drawn" : "not drawn")}, pattern {attr & 0x3FF}, {((col & 0x8000) != 0 ? $"16 colours (table {col & 0xFFF})" : "32768 colours")}, turn {(attr >> 12) & 7}{((attr & 0x8000) != 0 ? ", offset" : "")}"),
        };
    }

    void ISpriteInspector.RenderSprite(int index, Span<uint> dest)
    {
        InspectGuard.Index(index, Sprites);
        M.RenderSpriteEntry(index, dest);
    }

    // ---------------------------------------------------------------- palettes

    int IPaletteInspector.PaletteCount => Palettes;

    int IPaletteInspector.ColorsPerPalette => 16;

    string IPaletteInspector.PaletteName(int palette)
    {
        InspectGuard.Index(palette, Palettes);
        return palette < 16 ? string.Create(CultureInfo.InvariantCulture, $"256 colours {palette * 16}-{palette * 16 + 15}") : $"16 colours, layer {palette - 16}";
    }

    uint IPaletteInspector.PaletteColor(int palette, int index)
    {
        InspectGuard.Index(palette, Palettes);
        InspectGuard.Index(index, 16);
        return M.PaletteColour(palette, index);
    }

    int IPaletteInspector.PaletteRawValue(int palette, int index)
    {
        InspectGuard.Index(palette, Palettes);
        InspectGuard.Index(index, 16);
        return M.PaletteRaw(palette, index);
    }

    // ---------------------------------------------------------------- sound

    int ISoundInspector.SoundChannelCount => Towns.InspectChannels;

    int ISoundInspector.SoundChannelMaxLevel(int channel)
    {
        InspectGuard.Index(channel, Towns.InspectChannels);
        return channel < Towns.FmChannels ? 256 : 128;
    }

    string ISoundInspector.SoundChannelName(int channel)
    {
        InspectGuard.Index(channel, Towns.InspectChannels);
        return channel < Towns.FmChannels ? $"FM {channel + 1}" : $"PCM {channel - Towns.FmChannels + 1}";
    }

    string ISoundInspector.SoundChannelState(int channel)
    {
        InspectGuard.Index(channel, Towns.InspectChannels);
        return channel < Towns.FmChannels ? M.FmState(channel) : M.Pcm.ChannelState(channel - Towns.FmChannels, 8_000_000 / 384.0);
    }

    int ISoundInspector.SoundChannelLevel(int channel)
    {
        InspectGuard.Index(channel, Towns.InspectChannels);
        return channel < Towns.FmChannels ? M.FmLevel(channel) : Math.Min(128, Math.Abs(M.Pcm.ChannelValue(channel - Towns.FmChannels)) >> 8);
    }

    bool ISoundInspector.SoundChannelMuted(int channel)
    {
        InspectGuard.Index(channel, Towns.InspectChannels);
        return channel < Towns.FmChannels ? (M.Fm.MuteMask >> channel & 1) != 0 : (M.Pcm.MuteMask >> (channel - Towns.FmChannels) & 1) != 0;
    }

    void ISoundInspector.SetSoundChannelMuted(int channel, bool muted)
    {
        InspectGuard.Index(channel, Towns.InspectChannels);
        static int Set(int mask, int bit, bool on) => on ? mask | 1 << bit : mask & ~(1 << bit);
        if (channel < Towns.FmChannels) M.Fm.MuteMask = Set(M.Fm.MuteMask, channel, muted);
        else M.Pcm.MuteMask = Set(M.Pcm.MuteMask, channel - Towns.FmChannels, muted);
    }

    void ISoundInspector.SetSoundHistory(bool on)
    {
        M.History ??= new SoundHistory(Towns.InspectChannels);
        M.History.Set(on);
    }

    int ISoundInspector.SoundChannelHistory(int channel, Span<float> dest)
    {
        InspectGuard.Index(channel, Towns.InspectChannels + 1);
        return M.History?.Copy(channel, dest) ?? 0;
    }

    string ISoundInspector.SoundDescription()
    {
        var sb = new StringBuilder();
        var s = (ISoundInspector)this;
        for (int c = 0; c < Towns.InspectChannels; c++) sb.Append(s.SoundChannelName(c)).Append(": ").Append(s.SoundChannelState(c)).Append("\r\n");
        sb.Append(M.FmDescription);
        return sb.ToString();
    }
}
