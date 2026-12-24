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
        if (!IsLoaded) { Ppu.SpriteEntry(index, out var s); dest[..Math.Min(dest.Length, 8 * s.Height)].Clear(); return; }
        Ppu.RenderSpriteEntry(index, dest);
    }

    // ---------------------------------------------------------------- tiles

    int ITileInspector.TileSheetCount => 2;

    void ITileInspector.GetTileSheet(int sheet, out TileSheetInfo info)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sheet);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(sheet, 2);
        info = new TileSheetInfo { Name = sheet == 0 ? "Pattern table $0000" : "Pattern table $1000", Columns = 16, Rows = 16, BitsPerPixel = 2, BaseAddress = sheet * 0x1000, BytesPerTile = 16 };
    }

    void ITileInspector.RenderTileSheet(int sheet, int palette, Span<uint> dest)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sheet);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(sheet, 2);
        ArgumentOutOfRangeException.ThrowIfNegative(palette);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(palette, 8);
        if (!IsLoaded) { dest[..(128 * 128)].Clear(); return; }
        Ppu.RenderPatternTable(sheet, palette, dest);
    }

    // ---------------------------------------------------------------- layers

    int ILayerInspector.LayerCount => 1;

    void ILayerInspector.GetLayer(int layer, out LayerInfo info)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(layer);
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
            AttributeBlock = 32,
            Note = !IsLoaded ? "" : "Mirroring: " + Mapper.Mirroring + "   BG pattern table: $" + ((Ppu.Ctrl & 0x10) != 0 ? "1000" : "0000"),
        };
    }

    string ILayerInspector.DescribeMapPosition(int layer, int x, int y)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(layer);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(layer, 1);
        if (!IsLoaded || x < 0 || y < 0 || x >= 512 || y >= 480) return "";
        int ntIdx = (y / 240 >= 1 ? 2 : 0) + (x / 256 >= 1 ? 1 : 0);
        int tx = (x % 256) / 8, ty = (y % 240) / 8;
        int nt = 0x2000 + ntIdx * 0x400;
        int addr = nt + ty * 32 + tx;
        int tile = Ppu.PeekVram((ushort)addr);
        int attrAddr = nt + 0x3C0 + (ty / 4) * 8 + tx / 4;
        int attr = Ppu.PeekVram((ushort)attrAddr);
        int pal = (attr >> (((ty & 2) << 1) | (tx & 2))) & 3;
        return $"Nametable {ntIdx} (${nt:X4})  tile ({tx},{ty})  address ${addr:X4}\r\n" +
               $"tile index ${tile:X2}  attribute ${attr:X2} @ ${attrAddr:X4}  BG palette {pal}";
    }

    void ILayerInspector.RenderLayer(int layer, Span<uint> dest)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(layer);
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
        ArgumentOutOfRangeException.ThrowIfNegative(palette);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(palette, 8);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, 4);
        return Ppu.StoredColor(palette * 4 + index);
    }

    int IPaletteInspector.PaletteRawValue(int palette, int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(palette);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(palette, 8);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, 4);
        return Ppu.PaletteRam[palette * 4 + index];
    }

    // ---------------------------------------------------------------- sound

    /// <summary>Six channels (the expansion one reads zero on a board without expansion audio); the master mix is channel 6 for the
    /// history only.</summary>
    int ISoundInspector.SoundChannelCount => 6;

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
        if (channel == 5 && !Apu.HasExpansionChannel) return "no expansion audio on this board";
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

    // ---------------------------------------------------------------- history

    // the viewer's waveform tap and its scratch copy: debug-only, never in a save state
    [NonState] AudioTap? _history;
    [NonState] float[]? _historyRaw;

    void ISoundInspector.SetSoundHistory(bool on)
    {
        _history ??= on ? new AudioTap() : null;
        Apu.Tap = on ? _history : null;
    }

    int ISoundInspector.SoundChannelHistory(int channel, Span<float> dest)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channel, ((ISoundInspector)this).SoundChannelCount);
        if (_history == null || Apu.Tap != _history || dest.Length == 0) return 0;
        _historyRaw ??= new float[AudioTap.Size];
        // the tap is one ring per channel, master last; the output runs 0..FullScale, so half of it is the middle of the scope
        int tapChannel = channel == 6 ? AudioTap.Master : channel;
        _history.Copy(tapChannel, _historyRaw);
        float half = AudioTap.FullScale[tapChannel] / 2f;
        int n = Math.Min(dest.Length, AudioTap.Size);
        for (int i = 0; i < n; i++) dest[i] = Math.Clamp(_historyRaw[AudioTap.Size - n + i] / half - 1f, -1f, 1f);
        return n;
    }

    string ISoundInspector.SoundDescription() => IsLoaded ? Apu.DescribeText().Replace("\n", "\r\n") : "No ROM loaded.";
}
