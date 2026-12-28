using System.Globalization;
using NesCore.Inspect;

namespace SnesCore;

/// <summary>
/// The Super NES as the debug viewers see it (<see cref="NesCore.Inspect"/>): 128 sprites with their sizes, VRAM as 2, 4 and 8 bpp
/// tile sheets, BG1-BG4 as the mode sets them up (mode 7's 1024 x 1024 plane on BG1, EXTBG on BG2), CGRAM as sixteen 16-colour
/// palettes, and the S-DSP's eight voices with a debug mute. Reads only (SnesPpu.Inspect.cs, SnesDsp.Inspect.cs).
/// </summary>
public sealed partial class Snes : ISpriteInspector, ITileInspector, ILayerInspector, IPaletteInspector, ISoundInspector
{
    const int SnesSprites = 128, SnesVoices = 8, SnesPalettes = 16, SnesLayers = 4;

    int ISpriteInspector.SpriteCount => SnesSprites;

    void ISpriteInspector.GetSprite(int index, out SpriteInfo info)
    {
        InspectGuard.Index(index, SnesSprites);
        Ppu.InspectSprite(index, out info);
    }

    void ISpriteInspector.RenderSprite(int index, Span<uint> dest)
    {
        InspectGuard.Index(index, SnesSprites);
        Ppu.InspectRenderSprite(index, dest);
    }

    int ITileInspector.TileSheetCount => SnesPpu.InspectSheets;

    void ITileInspector.GetTileSheet(int sheet, out TileSheetInfo info)
    {
        InspectGuard.Index(sheet, SnesPpu.InspectSheets);
        var (bpp, start) = SnesPpu.InspectSheet(sheet);
        int bytes = 512 * bpp * 8;
        info = new TileSheetInfo
        {
            Name = string.Create(CultureInfo.InvariantCulture, $"{bpp} bpp, VRAM ${start:X4}-${start + bytes - 1:X4}"),
            Columns = 16, Rows = 32, BitsPerPixel = bpp, BaseAddress = start, BytesPerTile = bpp * 8,
        };
    }

    void ITileInspector.RenderTileSheet(int sheet, int palette, Span<uint> dest)
    {
        InspectGuard.Index(sheet, SnesPpu.InspectSheets);
        InspectGuard.Index(palette, SnesPalettes);
        Ppu.InspectTiles(sheet, palette, dest);
    }

    int ILayerInspector.LayerCount => SnesLayers;

    void ILayerInspector.GetLayer(int layer, out LayerInfo info)
    {
        InspectGuard.Index(layer, SnesLayers);
        Ppu.InspectLayer(layer, out info);
    }

    void ILayerInspector.RenderLayer(int layer, Span<uint> dest)
    {
        InspectGuard.Index(layer, SnesLayers);
        Ppu.InspectRenderLayer(layer, dest);
    }

    string ILayerInspector.DescribeMapPosition(int layer, int x, int y)
    {
        InspectGuard.Index(layer, SnesLayers);
        return Ppu.InspectDescribe(layer, x, y);
    }

    int IPaletteInspector.PaletteCount => SnesPalettes;

    int IPaletteInspector.ColorsPerPalette => 16;

    string IPaletteInspector.PaletteName(int palette)
    {
        InspectGuard.Index(palette, SnesPalettes);
        return palette < 8 ? $"BG {palette}" : $"OBJ {palette - 8}";
    }

    uint IPaletteInspector.PaletteColor(int palette, int index)
    {
        InspectGuard.Index(palette, SnesPalettes);
        InspectGuard.Index(index, 16);
        return Ppu.InspectColor(palette * 16 + index);
    }

    int IPaletteInspector.PaletteRawValue(int palette, int index)
    {
        InspectGuard.Index(palette, SnesPalettes);
        InspectGuard.Index(index, 16);
        return Ppu.InspectRaw(palette * 16 + index);
    }

    int ISoundInspector.SoundChannelCount => SnesVoices;

    int ISoundInspector.SoundChannelMaxLevel(int channel)
    {
        InspectGuard.Index(channel, SnesVoices);
        return 0x7FF;
    }

    string ISoundInspector.SoundChannelName(int channel)
    {
        InspectGuard.Index(channel, SnesVoices);
        return $"Voice {channel}";
    }

    string ISoundInspector.SoundChannelState(int channel)
    {
        InspectGuard.Index(channel, SnesVoices);
        return Apu.Dsp.VoiceState(channel);
    }

    int ISoundInspector.SoundChannelLevel(int channel)
    {
        InspectGuard.Index(channel, SnesVoices);
        return Apu.Dsp.VoiceLevel(channel);
    }

    bool ISoundInspector.SoundChannelMuted(int channel)
    {
        InspectGuard.Index(channel, SnesVoices);
        return (Apu.Dsp.MuteMask >> channel & 1) != 0;
    }

    void ISoundInspector.SetSoundChannelMuted(int channel, bool muted)
    {
        InspectGuard.Index(channel, SnesVoices);
        Apu.Dsp.MuteMask = muted ? Apu.Dsp.MuteMask | 1 << channel : Apu.Dsp.MuteMask & ~(1 << channel);
    }

    void ISoundInspector.SetSoundHistory(bool on) => Apu.Dsp.History.Set(on);

    int ISoundInspector.SoundChannelHistory(int channel, Span<float> dest)
    {
        InspectGuard.Index(channel, SnesVoices + 1);
        return Apu.Dsp.History.Copy(channel, dest);
    }

    string ISoundInspector.SoundDescription() => Apu.Dsp.Describe();
}
