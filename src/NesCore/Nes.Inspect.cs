using System.Globalization;
using NesCore.Inspect;

namespace NesCore;

/// <summary>
/// The NES as the debug viewers see it (<see cref="NesCore.Inspect"/>): 64 sprites, two pattern tables with a palette choice, the
/// background (four nametables) with its scroll, the eight palettes and palette RAM, and the APU channels with the expansion
/// channel where the board has one. Reads only; the mute is the APU's <see cref="Apu.MuteMask"/> (not part of any state).
/// </summary>
public sealed partial class Nes : ISpriteInspector, ITileInspector, ILayerInspector, IPaletteInspector, ISoundInspector
{
    const int NesSprites = 64;

    // ---------------------------------------------------------------- sprites

    int ISpriteInspector.SpriteCount => NesSprites;

    void ISpriteInspector.GetSprite(int index, out SpriteInfo info)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, NesSprites);
        Ppu.SpriteEntry(index, out info);
    }

    void ISpriteInspector.RenderSprite(int index, Span<uint> dest)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, NesSprites);
        if (!IsLoaded) { Ppu.SpriteEntry(index, out var s); dest[..(8 * s.Height)].Clear(); return; }
        Ppu.RenderSpriteEntry(index, dest);
    }

    // ---------------------------------------------------------------- tiles

    int ITileInspector.TileSheetCount => 2;

    void ITileInspector.GetTileSheet(int sheet, out TileSheetInfo info)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(sheet, 2);
        info = new TileSheetInfo { Name = sheet == 0 ? "Pattern table $0000" : "Pattern table $1000", Columns = 16, Rows = 16, BitsPerPixel = 2 };
    }

    void ITileInspector.RenderTileSheet(int sheet, int palette, Span<uint> dest)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(sheet, 2);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(palette, 8);
        if (!IsLoaded) { dest[..(128 * 128)].Clear(); return; }
        Ppu.RenderPatternTable(sheet, palette, dest);
    }

    // ---------------------------------------------------------------- layers

    int ILayerInspector.LayerCount => 1;

    void ILayerInspector.GetLayer(int layer, out LayerInfo info)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(layer, 1);
        info = new LayerInfo
        {
            Name = "Background",
            MapWidth = 512,
            MapHeight = 480,
            ScrollX = Ppu.FrameScrollX,
            ScrollY = Ppu.FrameScrollY,
            ViewWidth = 256,
            ViewHeight = 240,
            Enabled = (Ppu.Mask & 0x08) != 0,
        };
    }

    void ILayerInspector.RenderLayer(int layer, Span<uint> dest)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(layer, 1);
        if (!IsLoaded) { dest[..(512 * 480)].Clear(); return; }
        Ppu.RenderBackground(dest);
    }

    // ---------------------------------------------------------------- palettes

    int IPaletteInspector.PaletteCount => 8;

    int IPaletteInspector.ColorsPerPalette => 4;

    string IPaletteInspector.PaletteName(int palette)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(palette);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(palette, 8);
        return palette < 4 ? $"Background {palette}" : $"Sprite {palette - 4}";
    }

    uint IPaletteInspector.PaletteColor(int palette, int index)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(palette, 8);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, 4);
        return Ppu.StoredColor(palette * 4 + index);
    }

    int IPaletteInspector.PaletteRawValue(int palette, int index)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(palette, 8);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, 4);
        return Ppu.PaletteRam[palette * 4 + index];
    }

    // ---------------------------------------------------------------- sound

    int ISoundInspector.SoundChannelCount => Apu.HasExpansionChannel ? 6 : 5;

    int ISoundInspector.SoundChannelMaxLevel(int channel)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel, ((ISoundInspector)this).SoundChannelCount);
        return Apu.InspectMaxLevel(channel);
    }

    string ISoundInspector.SoundChannelName(int channel)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel, ((ISoundInspector)this).SoundChannelCount);
        return Apu.GetChannelInfo()[channel].Name;
    }

    string ISoundInspector.SoundChannelState(int channel)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel, ((ISoundInspector)this).SoundChannelCount);
        var c = Apu.GetChannelInfo()[channel];
        string pitch = c.Hz > 0 ? $"{c.Hz.ToString("0.0", CultureInfo.InvariantCulture)} Hz {c.Note}".TrimEnd() : "no pitch";
        return $"{(c.Active ? "on" : "off")}, {pitch}, volume {c.Volume}, {c.Detail}";
    }

    int ISoundInspector.SoundChannelLevel(int channel)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel, ((ISoundInspector)this).SoundChannelCount);
        return Apu.InspectLevel(channel);
    }

    bool ISoundInspector.SoundChannelMuted(int channel)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel, ((ISoundInspector)this).SoundChannelCount);
        return (Apu.MuteMask >> channel & 1) != 0;
    }

    void ISoundInspector.SetSoundChannelMuted(int channel, bool muted)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel, ((ISoundInspector)this).SoundChannelCount);
        Apu.MuteMask = muted ? Apu.MuteMask | 1 << channel : Apu.MuteMask & ~(1 << channel);
    }
}
