using System.Globalization;
using NesCore;
using NesCore.Inspect;

namespace GwCore;

/// <summary>
/// The Game &amp; Watch as the debug viewers see it (<see cref="NesCore.Inspect"/>): the LCD segment view (the grid of every
/// common and segment output of Gw.Display.cs, each cell as dark as the share of the frame its segment was on; the hover names the
/// segment and its level) and, with the unit's artwork, the artwork picture; the LCD's three shades; and the buzzer with a debug
/// mute. The chips draw no tiles or sprites: those viewers are empty. Reads only.
/// </summary>
public sealed partial class Gw : ISpriteInspector, ITileInspector, ILayerInspector, IPaletteInspector, ISoundInspector
{
    [NonState] readonly SoundHistory _soundHistory = new(1);

    /// <summary>The buzzer is left out of the output (the audio viewer's debug mute). Hosts clear it in netplay and hardcore mode;
    /// not in any state or movie.</summary>
    [NonState] public bool SoundMuted;

    int ISpriteInspector.SpriteCount => 0;

    void ISpriteInspector.GetSprite(int index, out SpriteInfo info)
    {
        InspectGuard.Index(index, 0);
        info = default;
    }

    void ISpriteInspector.RenderSprite(int index, Span<uint> dest) => InspectGuard.Index(index, 0);

    int ITileInspector.TileSheetCount => 0;

    void ITileInspector.GetTileSheet(int sheet, out TileSheetInfo info)
    {
        InspectGuard.Index(sheet, 0);
        info = default;
    }

    void ITileInspector.RenderTileSheet(int sheet, int palette, Span<uint> dest) => InspectGuard.Index(sheet, 0);

    int LayerCount => _artwork != null ? 2 : 1;

    int ILayerInspector.LayerCount => LayerCount;

    void ILayerInspector.GetLayer(int layer, out LayerInfo info)
    {
        InspectGuard.Index(layer, LayerCount);
        int on = 0;
        foreach (byte l in SegmentLevels) if (l != 0) on++;
        info = layer == 0
            ? new LayerInfo
            {
                Name = "LCD segments", MapWidth = FrameWidth, MapHeight = FrameHeight, ViewWidth = FrameWidth, ViewHeight = FrameHeight, Enabled = true,
                Note = string.Create(CultureInfo.InvariantCulture,
                    $"{(Cpu.Chip == GwChip.Sm510 ? "SM510: rows H1-H4 of a1-a16 and bs, then of b1-b16" : "SM-5A: rows W1-W4 on H1, then W1'-W4' on H2")}  {on} segments on"),
            }
            : new LayerInfo
            {
                Name = "Artwork", MapWidth = PictureWidth, MapHeight = PictureHeight, ViewWidth = PictureWidth, ViewHeight = PictureHeight, Enabled = true,
                Note = "the unit's artwork with the segments of this frame",
            };
    }

    void ILayerInspector.RenderLayer(int layer, Span<uint> dest)
    {
        InspectGuard.Index(layer, LayerCount);
        if (layer == 1) { _picture.AsSpan(0, PictureWidth * PictureHeight).CopyTo(dest); return; }
        if (_artwork == null) { _grid.AsSpan().CopyTo(dest); return; }
        // with artwork the grid is not drawn for the picture: draw it here, into the viewer's buffer
        var keep = _grid.AsSpan().ToArray();
        DrawGrid();
        _grid.AsSpan().CopyTo(dest);
        keep.CopyTo(_grid.AsSpan());
    }

    string ILayerInspector.DescribeMapPosition(int layer, int x, int y)
    {
        InspectGuard.Index(layer, LayerCount);
        if (layer != 0) return "";
        int index = SegmentAt(x, y);
        return index < 0 ? "" : string.Create(CultureInfo.InvariantCulture, $"segment {SegmentName(index)}  on {_segmentLevel[index]} of {LcdSamples} samples");
    }

    /// <summary>The segment whose grid cell holds (<paramref name="x"/>, <paramref name="y"/>), or -1.</summary>
    int SegmentAt(int x, int y)
    {
        int col = (x - Margin) / Cell;
        if (x < Margin || col >= Columns) return -1;
        int yy = y - Margin;
        if (yy >= 4 * Cell) yy -= GroupGap;
        if (yy < 0) return -1;
        int row = yy / Cell;
        if (row >= Rows || (y - Margin >= 4 * Cell && y - Margin < 4 * Cell + GroupGap)) return -1;
        bool sm510 = Cpu.Chip == GwChip.Sm510;
        int common = sm510 ? row % 4 : row / 4;
        int cellColumns = sm510 ? (row < 4 ? 17 : 16) : 9;
        if (col >= cellColumns) return -1;
        return sm510 ? (common * 33) + (row < 4 ? (col == 16 ? 32 : col) : 16 + col) : (row * 9) + col;
    }

    int IPaletteInspector.PaletteCount => 1;

    int IPaletteInspector.ColorsPerPalette => 3;

    string IPaletteInspector.PaletteName(int palette)
    {
        InspectGuard.Index(palette, 1);
        return "LCD";
    }

    uint IPaletteInspector.PaletteColor(int palette, int index)
    {
        InspectGuard.Index(palette, 1);
        InspectGuard.Index(index, 3);
        return index switch { 0 => Background, 1 => Ghost, _ => Ink };
    }

    int IPaletteInspector.PaletteRawValue(int palette, int index)
    {
        InspectGuard.Index(palette, 1);
        InspectGuard.Index(index, 3);
        return index;
    }

    int ISoundInspector.SoundChannelCount => 1;

    int ISoundInspector.SoundChannelMaxLevel(int channel)
    {
        InspectGuard.Index(channel, 1);
        return 2;
    }

    string ISoundInspector.SoundChannelName(int channel)
    {
        InspectGuard.Index(channel, 1);
        return "Buzzer";
    }

    string ISoundInspector.SoundChannelState(int channel)
    {
        InspectGuard.Index(channel, 1);
        return Cpu.Chip == GwChip.Sm510
            ? string.Create(CultureInfo.InvariantCulture, $"R1 {Cpu.ROut & 1}, R2 {(Cpu.ROut >> 1) & 1}")
            : string.Create(CultureInfo.InvariantCulture, $"R1 {Cpu.ROut & 1}");
    }

    int ISoundInspector.SoundChannelLevel(int channel)
    {
        InspectGuard.Index(channel, 1);
        return (int)(BuzzerLevel() * 2);
    }

    bool ISoundInspector.SoundChannelMuted(int channel)
    {
        InspectGuard.Index(channel, 1);
        return SoundMuted;
    }

    void ISoundInspector.SetSoundChannelMuted(int channel, bool muted)
    {
        InspectGuard.Index(channel, 1);
        SoundMuted = muted;
    }

    void ISoundInspector.SetSoundHistory(bool on)
    {
        _buzzer.History = _soundHistory;
        _soundHistory.Set(on);
    }

    int ISoundInspector.SoundChannelHistory(int channel, Span<float> dest)
    {
        InspectGuard.Index(channel, 2);
        return _soundHistory.Copy(channel, dest);
    }

    string ISoundInspector.SoundDescription() => $"Buzzer: {((ISoundInspector)this).SoundChannelState(0)}\r\n";
}
