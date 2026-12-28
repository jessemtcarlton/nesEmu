using System.Globalization;
using NesCore;
using NesCore.Inspect;

namespace PceCore;

/// <summary>
/// The PC Engine and the SuperGrafx as the debug viewers see them (<see cref="NesCore.Inspect"/>): each VDC's 64 sprites, its VRAM
/// as background tiles and sprite cells and its background map (Vdc.Inspect.cs; the SuperGrafx's second VDC follows the first),
/// the VCE's 32 palettes, and the PSG's six channels with a debug mute (Psg.Inspect.cs). The CD-ROM's CD audio and ADPCM are
/// played but not listed. Reads only.
/// </summary>
public sealed partial class Pce : ISpriteInspector, ITileInspector, ILayerInspector, IPaletteInspector, ISoundInspector
{
    const int PsgChannels = 6;

    [NonState] readonly SoundHistory _soundHistory = new(PsgChannels);

    void RecordSoundHistory(float l, float r)
    {
        for (int c = 0; c < PsgChannels; c++) _soundHistory.Put(c, Psg.LastOutput[c]);
        _soundHistory.Put(PsgChannels, (l + r) * 2f);
        _soundHistory.Next();
    }

    int Vdcs => SuperGrafx ? 2 : 1;
    Vdc VdcAt(int i) => i == 0 ? Vdc1 : Vdc2;
    string VdcPrefix(int i) => SuperGrafx ? $"VDC {i + 1} " : "";

    int ISpriteInspector.SpriteCount => 64 * Vdcs;

    void ISpriteInspector.GetSprite(int index, out SpriteInfo info)
    {
        InspectGuard.Index(index, 64 * Vdcs);
        VdcAt(index >> 6).InspectSprite(index & 63, 16, out info);
        if (SuperGrafx) info.Note = $"VDC {(index >> 6) + 1}, " + info.Note;
    }

    void ISpriteInspector.RenderSprite(int index, Span<uint> dest)
    {
        InspectGuard.Index(index, 64 * Vdcs);
        VdcAt(index >> 6).InspectRenderSprite(index & 63, Vce.Colours, dest);
    }

    int ITileInspector.TileSheetCount => Vdc.InspectSheets * Vdcs;

    void ITileInspector.GetTileSheet(int sheet, out TileSheetInfo info)
    {
        InspectGuard.Index(sheet, Vdc.InspectSheets * Vdcs);
        Vdc.InspectSheet(sheet % Vdc.InspectSheets, VdcPrefix(sheet / Vdc.InspectSheets), out info);
    }

    void ITileInspector.RenderTileSheet(int sheet, int palette, Span<uint> dest)
    {
        InspectGuard.Index(sheet, Vdc.InspectSheets * Vdcs);
        InspectGuard.Index(palette, 32);
        VdcAt(sheet / Vdc.InspectSheets).InspectTiles(sheet % Vdc.InspectSheets, Vce.Colours.AsSpan(palette * 16, 16), dest);
    }

    int ILayerInspector.LayerCount => Vdcs;

    void ILayerInspector.GetLayer(int layer, out LayerInfo info)
    {
        InspectGuard.Index(layer, Vdcs);
        VdcAt(layer).InspectLayer(SuperGrafx ? $"VDC {layer + 1} background" : "Background", out info);
    }

    void ILayerInspector.RenderLayer(int layer, Span<uint> dest)
    {
        InspectGuard.Index(layer, Vdcs);
        VdcAt(layer).InspectRenderLayer(Vce.Colours, dest);
    }

    string ILayerInspector.DescribeMapPosition(int layer, int x, int y)
    {
        InspectGuard.Index(layer, Vdcs);
        return VdcAt(layer).InspectDescribe(x, y);
    }

    int IPaletteInspector.PaletteCount => 32;

    int IPaletteInspector.ColorsPerPalette => 16;

    string IPaletteInspector.PaletteName(int palette)
    {
        InspectGuard.Index(palette, 32);
        return palette < 16 ? $"BG {palette}" : $"Sprite {palette - 16}";
    }

    uint IPaletteInspector.PaletteColor(int palette, int index)
    {
        InspectGuard.Index(palette, 32);
        InspectGuard.Index(index, 16);
        return Vce.Colours[palette * 16 + index];
    }

    int IPaletteInspector.PaletteRawValue(int palette, int index)
    {
        InspectGuard.Index(palette, 32);
        InspectGuard.Index(index, 16);
        return Vce.Palette[palette * 16 + index];
    }

    int ISoundInspector.SoundChannelCount => PsgChannels;

    int ISoundInspector.SoundChannelMaxLevel(int channel)
    {
        InspectGuard.Index(channel, PsgChannels);
        return 31;
    }

    string ISoundInspector.SoundChannelName(int channel)
    {
        InspectGuard.Index(channel, PsgChannels);
        return "PSG " + (channel + 1).ToString(CultureInfo.InvariantCulture);
    }

    string ISoundInspector.SoundChannelState(int channel)
    {
        InspectGuard.Index(channel, PsgChannels);
        return Psg.ChannelState(channel);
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
        for (int c = 0; c < PsgChannels; c++) sb.Append("PSG ").Append(c + 1).Append(": ").Append(Psg.ChannelState(c)).Append("\r\n");
        sb.Append(CultureInfo.InvariantCulture, $"main balance ${Psg.MainBalance:X2}  LFO frequency ${Psg.LfoFrequency:X2}  LFO control ${Psg.LfoControl:X2}");
        return sb.ToString();
    }
}
