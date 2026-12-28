using NesCore.Inspect;

namespace GbCore;

/// <summary>
/// The viewer interfaces of the Game Boy and Game Boy Color: sprites (OAM), tiles (both VRAM banks in colour mode), the background
/// and window maps, palettes (colour RAM, or the DMG registers) and the four sound channels with a per-channel mute. Every member
/// reads only; a viewer can ask for all of them at any time between frames.
/// </summary>
public sealed partial class GameBoy : ISpriteInspector, ITileInspector, ILayerInspector, IPaletteInspector, ISoundInspector
{
    const int SpriteEntries = 40, Channels = 4;

    // ---------------------------------------------------------------- sprites

    int ISpriteInspector.SpriteCount => SpriteEntries;

    void ISpriteInspector.GetSprite(int index, out SpriteInfo info)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, SpriteEntries);
        Ppu.InspectSprite(index, CgbMode, out info);
    }

    void ISpriteInspector.RenderSprite(int index, Span<uint> dest)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, SpriteEntries);
        Ppu.InspectRenderSprite(index, CgbMode, _cgbHardware, dest);
    }

    // ---------------------------------------------------------------- tiles

    int ITileInspector.TileSheetCount => CgbMode ? 2 : 1;

    void ITileInspector.GetTileSheet(int sheet, out TileSheetInfo info)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sheet);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(sheet, CgbMode ? 2 : 1);
        info = new TileSheetInfo { Name = sheet == 0 ? "VRAM bank 0 ($8000-$97FF)" : "VRAM bank 1 ($8000-$97FF)", Columns = 16, Rows = 24, BitsPerPixel = 2, BaseAddress = 0x8000, BytesPerTile = 16 };
    }

    void ITileInspector.RenderTileSheet(int sheet, int palette, Span<uint> dest)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sheet);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(sheet, CgbMode ? 2 : 1);
        ArgumentOutOfRangeException.ThrowIfNegative(palette);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(palette, GbPpu.InspectPaletteCount(CgbMode));
        Ppu.InspectTiles(sheet, CgbMode, _cgbHardware, palette, dest);
    }

    // ---------------------------------------------------------------- layers

    int ILayerInspector.LayerCount => 2;

    void ILayerInspector.GetLayer(int layer, out LayerInfo info)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(layer);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(layer, 2);
        bool windowOn = (Ppu.Lcdc & 0x20) != 0 && (CgbMode || (Ppu.Lcdc & 1) != 0);
        info = new LayerInfo { MapWidth = 256, MapHeight = 256, ViewWidth = 160, ViewHeight = 144, WindowX = Ppu.Wx - 7, WindowY = Ppu.Wy };
        if (layer == 0)
        {
            info.Name = (Ppu.Lcdc & 8) != 0 ? "Background ($9C00)" : "Background ($9800)";
            info.Note = $"LCDC ${Ppu.Lcdc:X2}   tile data {((Ppu.Lcdc & 0x10) != 0 ? "$8000" : "$8800")}";
            info.ScrollX = Ppu.Scx;
            info.ScrollY = Ppu.Scy;
            info.Enabled = CgbMode || (Ppu.Lcdc & 1) != 0;
            info.WindowEnabled = windowOn;
        }
        else
        {
            info.Name = (Ppu.Lcdc & 0x40) != 0 ? "Window ($9C00)" : "Window ($9800)";
            info.Note = $"LCDC ${Ppu.Lcdc:X2}";
            info.Enabled = windowOn;
            info.WindowEnabled = windowOn;
        }
    }

    void ILayerInspector.RenderLayer(int layer, Span<uint> dest)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(layer);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(layer, 2);
        int map = layer == 0 ? ((Ppu.Lcdc & 8) != 0 ? 0x1C00 : 0x1800) : ((Ppu.Lcdc & 0x40) != 0 ? 0x1C00 : 0x1800);
        Ppu.InspectMap(map, CgbMode, _cgbHardware, dest);
    }

    // ---------------------------------------------------------------- palettes

    int IPaletteInspector.PaletteCount => GbPpu.InspectPaletteCount(CgbMode);

    int IPaletteInspector.ColorsPerPalette => 4;

    string IPaletteInspector.PaletteName(int palette)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(palette);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(palette, GbPpu.InspectPaletteCount(CgbMode));
        if (!CgbMode) return palette switch { 0 => "BGP", 1 => "OBP0", _ => "OBP1" };
        return palette < 8 ? $"Background {palette}" : $"Object {palette - 8}";
    }

    uint IPaletteInspector.PaletteColor(int palette, int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(palette);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(palette, GbPpu.InspectPaletteCount(CgbMode));
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, 4);
        return Ppu.InspectColor(CgbMode, _cgbHardware, palette, index);
    }

    int IPaletteInspector.PaletteRawValue(int palette, int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(palette);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(palette, GbPpu.InspectPaletteCount(CgbMode));
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, 4);
        return Ppu.InspectRaw(CgbMode, palette, index);
    }

    // ---------------------------------------------------------------- sound

    int ISoundInspector.SoundChannelCount => Channels;

    int ISoundInspector.SoundChannelMaxLevel(int channel)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel, Channels);
        return 15;
    }

    string ISoundInspector.SoundChannelName(int channel)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel, Channels);
        return channel switch { 0 => "Pulse 1", 1 => "Pulse 2", 2 => "Wave", _ => "Noise" };
    }

    string ISoundInspector.SoundChannelState(int channel)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel, Channels);
        return Apu.ChannelState(channel);
    }

    int ISoundInspector.SoundChannelLevel(int channel)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel, Channels);
        return Apu.ChannelLevel(channel);
    }

    bool ISoundInspector.SoundChannelMuted(int channel)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel, Channels);
        return (Apu.MuteMask >> channel & 1) != 0;
    }

    void ISoundInspector.SetSoundChannelMuted(int channel, bool muted)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel, Channels);
        Apu.MuteMask = muted ? Apu.MuteMask | 1 << channel : Apu.MuteMask & ~(1 << channel);
    }

    string ILayerInspector.DescribeMapPosition(int layer, int x, int y)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(layer);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(layer, 2);
        if ((uint)x >= 256 || (uint)y >= 256) return "";
        int map = layer == 0 ? ((Ppu.Lcdc & 8) != 0 ? 0x1C00 : 0x1800) : ((Ppu.Lcdc & 0x40) != 0 ? 0x1C00 : 0x1800);
        int tx = x / 8, ty = y / 8;
        int at = map + ty * 32 + tx;
        int tile = Ppu.Vram[at];
        string attr = CgbMode ? $"   attributes ${Ppu.Vram[0x2000 + at]:X2}" : "";
        return $"map ${0x8000 + at:X4}  tile ({tx},{ty})  tile index ${tile:X2}{attr}";
    }

    void ISoundInspector.SetSoundHistory(bool on) => Apu.SetHistory(on);

    int ISoundInspector.SoundChannelHistory(int channel, Span<float> dest)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channel, ((ISoundInspector)this).SoundChannelCount);
        return Apu.CopyHistory(channel, dest);
    }

    string ISoundInspector.SoundDescription()
    {
        var sb = new System.Text.StringBuilder();
        for (int c = 0; c < Channels; c++)
            sb.Append(((ISoundInspector)this).SoundChannelName(c)).Append(": ").Append(((ISoundInspector)this).SoundChannelState(c)).Append("\r\n");
        return sb.ToString();
    }
}
