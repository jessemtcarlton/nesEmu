using System.Text;
using NesCore;
using NesCore.Inspect;

namespace VbCore;

/// <summary>
/// The Virtual Boy as the debug viewers see it (<see cref="NesCore.Inspect"/>): the VIP's characters, the frame buffers each eye
/// shows and the 14 background maps, the 1024 objects and the eight palettes (Vip.Inspect.cs), and the VSU's six channels with a
/// debug mute (Vsu.Inspect.cs). The sprite layer draws the objects at their left-eye position. Reads only.
/// </summary>
public sealed partial class Vb : ISpriteInspector, ITileInspector, ILayerInspector, IPaletteInspector, ISoundInspector
{
    const int Palettes = 9;
    static readonly string[] PaletteNames = ["GPLT0", "GPLT1", "GPLT2", "GPLT3", "JPLT0", "JPLT1", "JPLT2", "JPLT3", "Brightness levels"];

    [NonState] readonly SoundHistory _soundHistory = new(Vsu.Channels);

    int ISpriteInspector.SpriteCount => Vip.InspectObjects;

    void ISpriteInspector.GetSprite(int index, out SpriteInfo info)
    {
        InspectGuard.Index(index, Vip.InspectObjects);
        Vip.InspectObject(index, out info);
    }

    void ISpriteInspector.RenderSprite(int index, Span<uint> dest)
    {
        InspectGuard.Index(index, Vip.InspectObjects);
        Vip.InspectRenderObject(index, dest);
    }

    int ITileInspector.TileSheetCount => 4;

    void ITileInspector.GetTileSheet(int sheet, out TileSheetInfo info)
    {
        InspectGuard.Index(sheet, 4);
        Vip.InspectSheet(sheet, out info);
    }

    void ITileInspector.RenderTileSheet(int sheet, int palette, Span<uint> dest)
    {
        InspectGuard.Index(sheet, 4);
        InspectGuard.Index(palette, Palettes);
        Vip.InspectTiles(sheet, palette, dest);
    }

    int ILayerInspector.LayerCount => 2 + Vip.InspectMaps;

    void ILayerInspector.GetLayer(int layer, out LayerInfo info)
    {
        InspectGuard.Index(layer, 2 + Vip.InspectMaps);
        Vip.InspectLayer(layer, out info);
    }

    void ILayerInspector.RenderLayer(int layer, Span<uint> dest)
    {
        InspectGuard.Index(layer, 2 + Vip.InspectMaps);
        Vip.InspectRenderLayer(layer, dest);
    }

    string ILayerInspector.DescribeMapPosition(int layer, int x, int y)
    {
        InspectGuard.Index(layer, 2 + Vip.InspectMaps);
        return Vip.InspectDescribe(layer, x, y);
    }

    int IPaletteInspector.PaletteCount => Palettes;

    int IPaletteInspector.ColorsPerPalette => 4;

    string IPaletteInspector.PaletteName(int palette)
    {
        InspectGuard.Index(palette, Palettes);
        return PaletteNames[palette];
    }

    uint IPaletteInspector.PaletteColor(int palette, int index)
    {
        InspectGuard.Index(palette, Palettes);
        InspectGuard.Index(index, 4);
        return Vip.InspectPaletteColor(palette, index);
    }

    int IPaletteInspector.PaletteRawValue(int palette, int index)
    {
        InspectGuard.Index(palette, Palettes);
        InspectGuard.Index(index, 4);
        return (Vip.InspectPaletteRaw(palette) >> (index * 2)) & 3;
    }

    int ISoundInspector.SoundChannelCount => Vsu.Channels;

    int ISoundInspector.SoundChannelMaxLevel(int channel)
    {
        InspectGuard.Index(channel, Vsu.Channels);
        return 15;
    }

    string ISoundInspector.SoundChannelName(int channel)
    {
        InspectGuard.Index(channel, Vsu.Channels);
        return Vsu.ChannelName(channel);
    }

    string ISoundInspector.SoundChannelState(int channel)
    {
        InspectGuard.Index(channel, Vsu.Channels);
        return Vsu.ChannelState(channel);
    }

    int ISoundInspector.SoundChannelLevel(int channel)
    {
        InspectGuard.Index(channel, Vsu.Channels);
        return Vsu.ChannelLevel(channel);
    }

    bool ISoundInspector.SoundChannelMuted(int channel)
    {
        InspectGuard.Index(channel, Vsu.Channels);
        return (Vsu.MuteMask >> channel & 1) != 0;
    }

    void ISoundInspector.SetSoundChannelMuted(int channel, bool muted)
    {
        InspectGuard.Index(channel, Vsu.Channels);
        Vsu.MuteMask = muted ? Vsu.MuteMask | 1 << channel : Vsu.MuteMask & ~(1 << channel);
    }

    void ISoundInspector.SetSoundHistory(bool on)
    {
        Vsu.History = _soundHistory;
        _soundHistory.Set(on);
    }

    int ISoundInspector.SoundChannelHistory(int channel, Span<float> dest)
    {
        InspectGuard.Index(channel, Vsu.Channels + 1);
        return _soundHistory.Copy(channel, dest);
    }

    string ISoundInspector.SoundDescription()
    {
        var sb = new StringBuilder();
        for (int c = 0; c < Vsu.Channels; c++) sb.Append(Vsu.ChannelName(c)).Append(": ").Append(Vsu.ChannelState(c)).Append("\r\n");
        return sb.ToString();
    }
}
