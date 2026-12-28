using System.Globalization;
using NesCore.Inspect;

namespace GbaCore;

/// <summary>
/// The Game Boy Advance as the debug viewers see it (<see cref="NesCore.Inspect"/>): 128 objects (affine ones rotated as the screen
/// shows them), the BG and OBJ VRAM as tile sheets, BG0-BG3 as the mode makes them (text, rotation/scaling or the bitmap), palette
/// RAM as 16 BG and 16 OBJ palettes, and the PSG plus Direct Sound FIFOs A and B with a debug mute. Reads only
/// (GbaPpu.Inspect.cs, GbaApu.Inspect.cs).
/// </summary>
public sealed partial class Gba : ISpriteInspector, ITileInspector, ILayerInspector, IPaletteInspector, ISoundInspector
{
    const int GbaObjects = 128, GbaLayers = 4, GbaPalettes = 32, GbaChannels = 6;

    int ISpriteInspector.SpriteCount => GbaObjects;

    void ISpriteInspector.GetSprite(int index, out SpriteInfo info)
    {
        InspectGuard.Index(index, GbaObjects);
        Ppu.InspectSprite(index, out info);
    }

    void ISpriteInspector.RenderSprite(int index, Span<uint> dest)
    {
        InspectGuard.Index(index, GbaObjects);
        Ppu.InspectRenderSprite(index, dest);
    }

    int ITileInspector.TileSheetCount => GbaPpu.InspectSheets;

    void ITileInspector.GetTileSheet(int sheet, out TileSheetInfo info)
    {
        InspectGuard.Index(sheet, GbaPpu.InspectSheets);
        var (bpp, start, tiles, obj) = GbaPpu.InspectSheet(sheet);
        int end = start + tiles * bpp * 8 - 1;
        string what = obj ? "OBJ" : $"BG block {start / 0x4000}";
        info = new TileSheetInfo
        {
            Name = string.Create(CultureInfo.InvariantCulture, $"{what}, {bpp} bpp, ${0x06000000 + start:X8}-${0x06000000 + end:X8}"),
            Columns = 16, Rows = tiles / 16, BitsPerPixel = bpp, BaseAddress = 0x06000000 + start, BytesPerTile = bpp * 8,
        };
    }

    void ITileInspector.RenderTileSheet(int sheet, int palette, Span<uint> dest)
    {
        InspectGuard.Index(sheet, GbaPpu.InspectSheets);
        InspectGuard.Index(palette, GbaPalettes);
        Ppu.InspectTiles(sheet, palette, dest);
    }

    int ILayerInspector.LayerCount => GbaLayers;

    void ILayerInspector.GetLayer(int layer, out LayerInfo info)
    {
        InspectGuard.Index(layer, GbaLayers);
        Ppu.InspectLayer(layer, out info);
    }

    void ILayerInspector.RenderLayer(int layer, Span<uint> dest)
    {
        InspectGuard.Index(layer, GbaLayers);
        Ppu.InspectRenderLayer(layer, dest);
    }

    string ILayerInspector.DescribeMapPosition(int layer, int x, int y)
    {
        InspectGuard.Index(layer, GbaLayers);
        return Ppu.InspectDescribe(layer, x, y);
    }

    int IPaletteInspector.PaletteCount => GbaPalettes;

    int IPaletteInspector.ColorsPerPalette => 16;

    string IPaletteInspector.PaletteName(int palette)
    {
        InspectGuard.Index(palette, GbaPalettes);
        return palette < 16 ? $"BG {palette}" : $"OBJ {palette - 16}";
    }

    uint IPaletteInspector.PaletteColor(int palette, int index)
    {
        InspectGuard.Index(palette, GbaPalettes);
        InspectGuard.Index(index, 16);
        return Ppu.InspectColor(palette * 16 + index);
    }

    int IPaletteInspector.PaletteRawValue(int palette, int index)
    {
        InspectGuard.Index(palette, GbaPalettes);
        InspectGuard.Index(index, 16);
        return Ppu.InspectRaw(palette * 16 + index);
    }

    int ISoundInspector.SoundChannelCount => GbaChannels;

    int ISoundInspector.SoundChannelMaxLevel(int channel)
    {
        InspectGuard.Index(channel, GbaChannels);
        return GbaApu.ChannelMax(channel);
    }

    string ISoundInspector.SoundChannelName(int channel)
    {
        InspectGuard.Index(channel, GbaChannels);
        return GbaApu.ChannelName(channel);
    }

    string ISoundInspector.SoundChannelState(int channel)
    {
        InspectGuard.Index(channel, GbaChannels);
        return Apu.ChannelState(channel);
    }

    int ISoundInspector.SoundChannelLevel(int channel)
    {
        InspectGuard.Index(channel, GbaChannels);
        return Apu.ChannelLevel(channel);
    }

    bool ISoundInspector.SoundChannelMuted(int channel)
    {
        InspectGuard.Index(channel, GbaChannels);
        return (Apu.MuteMask >> channel & 1) != 0;
    }

    void ISoundInspector.SetSoundChannelMuted(int channel, bool muted)
    {
        InspectGuard.Index(channel, GbaChannels);
        Apu.MuteMask = muted ? Apu.MuteMask | 1 << channel : Apu.MuteMask & ~(1 << channel);
    }

    void ISoundInspector.SetSoundHistory(bool on) => Apu.History.Set(on);

    int ISoundInspector.SoundChannelHistory(int channel, Span<float> dest)
    {
        InspectGuard.Index(channel, GbaChannels + 1);
        return Apu.History.Copy(channel, dest);
    }

    string ISoundInspector.SoundDescription() => Apu.Describe();
}
