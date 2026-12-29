using System.Text;
using NesCore;
using NesCore.Inspect;

namespace CommodoreCore;

/// <summary>
/// The VIC-20 as the debug viewers see it (<see cref="NesCore.Inspect"/>): the VIC's character memory, its text window and its
/// 16 colours (Vic6560.Inspect.cs; the chip has no sprites), and its four voices with a debug mute. Reads only.
/// </summary>
public sealed partial class Vic20 : ISpriteInspector, ITileInspector, ILayerInspector, IPaletteInspector, ISoundInspector
{
    const int Voices = 4;
    static readonly string[] VoiceNames = ["Bass", "Alto", "Soprano", "Noise"];

    [NonState] readonly SoundHistory _soundHistory = new(Voices);

    int ISpriteInspector.SpriteCount => 0;

    void ISpriteInspector.GetSprite(int index, out SpriteInfo info)
    {
        InspectGuard.Index(index, 0);
        info = default;
    }

    void ISpriteInspector.RenderSprite(int index, Span<uint> dest) => InspectGuard.Index(index, 0);

    int ITileInspector.TileSheetCount => 2;

    void ITileInspector.GetTileSheet(int sheet, out TileSheetInfo info)
    {
        InspectGuard.Index(sheet, 2);
        Vic.InspectSheet(sheet, out info);
    }

    void ITileInspector.RenderTileSheet(int sheet, int palette, Span<uint> dest)
    {
        InspectGuard.Index(sheet, 2);
        InspectGuard.Index(palette, 1);
        Vic.InspectTiles(sheet, dest);
    }

    int ILayerInspector.LayerCount => 1;

    void ILayerInspector.GetLayer(int layer, out LayerInfo info)
    {
        InspectGuard.Index(layer, 1);
        Vic.InspectLayer(out info);
        info.FrameY -= FrameTopCut;
    }

    void ILayerInspector.RenderLayer(int layer, Span<uint> dest)
    {
        InspectGuard.Index(layer, 1);
        Vic.InspectRenderLayer(dest);
    }

    string ILayerInspector.DescribeMapPosition(int layer, int x, int y)
    {
        InspectGuard.Index(layer, 1);
        return Vic.InspectDescribe(x, y);
    }

    int IPaletteInspector.PaletteCount => 1;

    int IPaletteInspector.ColorsPerPalette => 16;

    string IPaletteInspector.PaletteName(int palette)
    {
        InspectGuard.Index(palette, 1);
        return "VIC colours";
    }

    uint IPaletteInspector.PaletteColor(int palette, int index)
    {
        InspectGuard.Index(palette, 1);
        InspectGuard.Index(index, 16);
        return Vic6560.Palette[index];
    }

    int IPaletteInspector.PaletteRawValue(int palette, int index)
    {
        InspectGuard.Index(palette, 1);
        InspectGuard.Index(index, 16);
        return index;
    }

    int ISoundInspector.SoundChannelCount => Voices;

    int ISoundInspector.SoundChannelMaxLevel(int channel)
    {
        InspectGuard.Index(channel, Voices);
        return 15;
    }

    string ISoundInspector.SoundChannelName(int channel)
    {
        InspectGuard.Index(channel, Voices);
        return VoiceNames[channel];
    }

    string ISoundInspector.SoundChannelState(int channel)
    {
        InspectGuard.Index(channel, Voices);
        return Vic.VoiceState(channel);
    }

    int ISoundInspector.SoundChannelLevel(int channel)
    {
        InspectGuard.Index(channel, Voices);
        return Vic.VoiceLevel(channel);
    }

    bool ISoundInspector.SoundChannelMuted(int channel)
    {
        InspectGuard.Index(channel, Voices);
        return (Vic.MuteMask >> channel & 1) != 0;
    }

    void ISoundInspector.SetSoundChannelMuted(int channel, bool muted)
    {
        InspectGuard.Index(channel, Voices);
        Vic.MuteMask = muted ? Vic.MuteMask | 1 << channel : Vic.MuteMask & ~(1 << channel);
    }

    void ISoundInspector.SetSoundHistory(bool on)
    {
        Vic.History = _soundHistory;
        _soundHistory.Set(on);
    }

    int ISoundInspector.SoundChannelHistory(int channel, Span<float> dest)
    {
        InspectGuard.Index(channel, Voices + 1);
        return _soundHistory.Copy(channel, dest);
    }

    string ISoundInspector.SoundDescription()
    {
        var sb = new StringBuilder();
        for (int v = 0; v < Voices; v++) sb.Append(VoiceNames[v]).Append(": ").Append(Vic.VoiceState(v)).Append("\r\n");
        sb.Append("Volume ").Append(Vic.Regs[14] & 15).Append(" of 15, auxiliary colour ").Append(Vic.Regs[14] >> 4).Append("\r\n");
        return sb.ToString();
    }
}
