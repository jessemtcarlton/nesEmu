using NesCore;
using NesCore.Inspect;

namespace SmsCore;

/// <summary>
/// The SG-1000, Master System and Game Gear as the debug viewers see them (<see cref="NesCore.Inspect"/>): the VDP's sprites,
/// tiles, background and palettes (SmsVdp.Inspect.cs) and the PSG's four channels with a debug mute (SmsPsg.Inspect.cs). The
/// Japanese Master System's FM unit (YM2413) is played but not listed. Reads only.
/// </summary>
public sealed partial class Sms : ISpriteInspector, ITileInspector, ILayerInspector, IPaletteInspector, ISoundInspector
{
    const int PsgChannels = 4;

    [NonState] readonly SoundHistory _soundHistory = new(PsgChannels);

    void RecordSoundHistory(float l, float r)
    {
        for (int c = 0; c < PsgChannels; c++) _soundHistory.Put(c, Psg.ChannelValue(c) * 4);
        _soundHistory.Put(PsgChannels, (l + r) * 0.5f);
        _soundHistory.Next();
    }

    int ISpriteInspector.SpriteCount => Vdp.InspectSpriteCount;

    void ISpriteInspector.GetSprite(int index, out SpriteInfo info)
    {
        InspectGuard.Index(index, Vdp.InspectSpriteCount);
        Vdp.InspectSprite(index, out info);
    }

    void ISpriteInspector.RenderSprite(int index, Span<uint> dest)
    {
        InspectGuard.Index(index, Vdp.InspectSpriteCount);
        Vdp.InspectRenderSprite(index, dest);
    }

    int ITileInspector.TileSheetCount => Vdp.InspectSheetCount;

    void ITileInspector.GetTileSheet(int sheet, out TileSheetInfo info)
    {
        InspectGuard.Index(sheet, Vdp.InspectSheetCount);
        Vdp.InspectSheet(sheet, out info);
    }

    void ITileInspector.RenderTileSheet(int sheet, int palette, Span<uint> dest)
    {
        InspectGuard.Index(sheet, Vdp.InspectSheetCount);
        InspectGuard.Index(palette, Vdp.InspectPaletteCount);
        Vdp.InspectTiles(sheet, palette, dest);
    }

    int ILayerInspector.LayerCount => 1;

    void ILayerInspector.GetLayer(int layer, out LayerInfo info)
    {
        InspectGuard.Index(layer, 1);
        Vdp.InspectLayer(out info);
    }

    void ILayerInspector.RenderLayer(int layer, Span<uint> dest)
    {
        InspectGuard.Index(layer, 1);
        Vdp.InspectRenderLayer(dest);
    }

    string ILayerInspector.DescribeMapPosition(int layer, int x, int y)
    {
        InspectGuard.Index(layer, 1);
        return Vdp.InspectDescribe(x, y);
    }

    int IPaletteInspector.PaletteCount => Vdp.InspectPaletteCount;

    int IPaletteInspector.ColorsPerPalette => 16;

    string IPaletteInspector.PaletteName(int palette)
    {
        InspectGuard.Index(palette, Vdp.InspectPaletteCount);
        return Vdp.InspectTms ? "TMS9918A colours" : palette == 0 ? "Background" : "Sprites";
    }

    uint IPaletteInspector.PaletteColor(int palette, int index)
    {
        InspectGuard.Index(palette, Vdp.InspectPaletteCount);
        InspectGuard.Index(index, 16);
        return Vdp.InspectColor(palette, index);
    }

    int IPaletteInspector.PaletteRawValue(int palette, int index)
    {
        InspectGuard.Index(palette, Vdp.InspectPaletteCount);
        InspectGuard.Index(index, 16);
        return Vdp.InspectRaw(palette, index);
    }

    int ISoundInspector.SoundChannelCount => PsgChannels;

    int ISoundInspector.SoundChannelMaxLevel(int channel)
    {
        InspectGuard.Index(channel, PsgChannels);
        return 15;
    }

    string ISoundInspector.SoundChannelName(int channel)
    {
        InspectGuard.Index(channel, PsgChannels);
        return SmsPsg.ChannelName(channel);
    }

    string ISoundInspector.SoundChannelState(int channel)
    {
        InspectGuard.Index(channel, PsgChannels);
        string state = Psg.ChannelState(channel, Pal ? PalClock : NtscClock);
        if (Model != SmsModel.GameGear) return state;
        int routes = (Psg.Stereo >> channel & 1) | (Psg.Stereo >> (channel + 3) & 2);
        return state + routes switch { 0 => ", routed nowhere", 1 => ", right", 2 => ", left", _ => "" };
    }

    int ISoundInspector.SoundChannelLevel(int channel)
    {
        InspectGuard.Index(channel, PsgChannels);
        return Psg.ChannelLevel(channel);
    }

    bool ISoundInspector.SoundChannelMuted(int channel)
    {
        InspectGuard.Index(channel, PsgChannels);
        return (Psg.MuteMask >> channel & 1) != 0;
    }

    void ISoundInspector.SetSoundChannelMuted(int channel, bool muted)
    {
        InspectGuard.Index(channel, PsgChannels);
        Psg.MuteMask = muted ? Psg.MuteMask | 1 << channel : Psg.MuteMask & ~(1 << channel);
    }

    void ISoundInspector.SetSoundHistory(bool on) => _soundHistory.Set(on);

    int ISoundInspector.SoundChannelHistory(int channel, Span<float> dest)
    {
        InspectGuard.Index(channel, PsgChannels + 1);
        return _soundHistory.Copy(channel, dest);
    }

    string ISoundInspector.SoundDescription()
    {
        var sb = new System.Text.StringBuilder();
        var snd = (ISoundInspector)this;
        for (int c = 0; c < PsgChannels; c++) sb.Append(snd.SoundChannelName(c)).Append(": ").Append(snd.SoundChannelState(c)).Append("\r\n");
        if (HasFm) sb.Append("FM unit (YM2413): fitted, not listed\r\n");
        return sb.ToString();
    }
}
