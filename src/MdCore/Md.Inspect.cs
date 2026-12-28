using System.Globalization;
using NesCore;
using NesCore.Inspect;
using SmsCore;

namespace MdCore;

/// <summary>
/// The Mega Drive as the debug viewers see it (<see cref="NesCore.Inspect"/>): 80 sprites with their link list, VRAM as four tile
/// sheets, planes A and B and the window, CRAM as four palettes, and the YM2612's six FM channels plus the PSG's four with a debug
/// mute. Reads only (MdVdp.Inspect.cs, Ym2612.Inspect.cs, SmsPsg.Inspect.cs).
/// </summary>
public sealed partial class Md : ISpriteInspector, ITileInspector, ILayerInspector, IPaletteInspector, ISoundInspector
{
    const int MdSheets = 4, MdLayers = 3, MdPalettes = 4, FmChannels = 6, MdChannels = 10;

    [NonState] readonly SoundHistory _soundHistory = new(MdChannels);

    void RecordSoundHistory(float psg)
    {
        for (int c = 0; c < FmChannels; c++) _soundHistory.Put(c, Ym.LastOutput[c] / 256f);
        for (int c = 0; c < 4; c++) _soundHistory.Put(FmChannels + c, Psg.ChannelValue(c) * 4);
        _soundHistory.Put(MdChannels, Math.Clamp(Ym.Left * FmGain + Ym.Right * FmGain + psg * 2, -2f, 2f) * 0.5f);
        _soundHistory.Next();
    }

    int ISpriteInspector.SpriteCount => MdVdp.InspectSprites;

    void ISpriteInspector.GetSprite(int index, out SpriteInfo info)
    {
        InspectGuard.Index(index, MdVdp.InspectSprites);
        Vdp.InspectSprite(index, out info);
    }

    void ISpriteInspector.RenderSprite(int index, Span<uint> dest)
    {
        InspectGuard.Index(index, MdVdp.InspectSprites);
        Vdp.InspectRenderSprite(index, dest);
    }

    int ITileInspector.TileSheetCount => MdSheets;

    void ITileInspector.GetTileSheet(int sheet, out TileSheetInfo info)
    {
        InspectGuard.Index(sheet, MdSheets);
        info = new TileSheetInfo
        {
            Name = string.Create(CultureInfo.InvariantCulture, $"VRAM ${sheet * 0x4000:X4}-${sheet * 0x4000 + 0x3FFF:X4} (tiles ${sheet * 512:X3}-${sheet * 512 + 511:X3})"),
            Columns = 16, Rows = 32, BitsPerPixel = 4, BaseAddress = sheet * 0x4000, BytesPerTile = 32,
        };
    }

    void ITileInspector.RenderTileSheet(int sheet, int palette, Span<uint> dest)
    {
        InspectGuard.Index(sheet, MdSheets);
        InspectGuard.Index(palette, MdPalettes);
        Vdp.InspectTiles(sheet, palette, dest);
    }

    int ILayerInspector.LayerCount => MdLayers;

    void ILayerInspector.GetLayer(int layer, out LayerInfo info)
    {
        InspectGuard.Index(layer, MdLayers);
        Vdp.InspectLayer(layer, out info);
    }

    void ILayerInspector.RenderLayer(int layer, Span<uint> dest)
    {
        InspectGuard.Index(layer, MdLayers);
        Vdp.InspectRenderLayer(layer, dest);
    }

    string ILayerInspector.DescribeMapPosition(int layer, int x, int y)
    {
        InspectGuard.Index(layer, MdLayers);
        return Vdp.InspectDescribe(layer, x, y);
    }

    int IPaletteInspector.PaletteCount => MdPalettes;

    int IPaletteInspector.ColorsPerPalette => 16;

    string IPaletteInspector.PaletteName(int palette)
    {
        InspectGuard.Index(palette, MdPalettes);
        return $"Palette {palette}";
    }

    uint IPaletteInspector.PaletteColor(int palette, int index)
    {
        InspectGuard.Index(palette, MdPalettes);
        InspectGuard.Index(index, 16);
        return Vdp.InspectColor(palette * 16 + index);
    }

    int IPaletteInspector.PaletteRawValue(int palette, int index)
    {
        InspectGuard.Index(palette, MdPalettes);
        InspectGuard.Index(index, 16);
        return Vdp.Cram[palette * 16 + index];
    }

    int ISoundInspector.SoundChannelCount => MdChannels;

    int ISoundInspector.SoundChannelMaxLevel(int channel)
    {
        InspectGuard.Index(channel, MdChannels);
        return channel < FmChannels ? 256 : 15;
    }

    string ISoundInspector.SoundChannelName(int channel)
    {
        InspectGuard.Index(channel, MdChannels);
        return channel < FmChannels ? $"FM {channel + 1}" : SmsPsg.ChannelName(channel - FmChannels);
    }

    string ISoundInspector.SoundChannelState(int channel)
    {
        InspectGuard.Index(channel, MdChannels);
        return channel < FmChannels ? Ym.ChannelState(channel) : Psg.ChannelState(channel - FmChannels, (Pal ? PalMaster : NtscMaster) / 15);
    }

    int ISoundInspector.SoundChannelLevel(int channel)
    {
        InspectGuard.Index(channel, MdChannels);
        return channel < FmChannels ? Math.Min(256, Math.Abs(Ym.LastOutput[channel])) : Psg.ChannelLevel(channel - FmChannels);
    }

    bool ISoundInspector.SoundChannelMuted(int channel)
    {
        InspectGuard.Index(channel, MdChannels);
        return channel < FmChannels ? (Ym.MuteMask >> channel & 1) != 0 : (Psg.MuteMask >> (channel - FmChannels) & 1) != 0;
    }

    void ISoundInspector.SetSoundChannelMuted(int channel, bool muted)
    {
        InspectGuard.Index(channel, MdChannels);
        if (channel < FmChannels) Ym.MuteMask = muted ? Ym.MuteMask | 1 << channel : Ym.MuteMask & ~(1 << channel);
        else
        {
            int bit = 1 << (channel - FmChannels);
            Psg.MuteMask = muted ? Psg.MuteMask | bit : Psg.MuteMask & ~bit;
        }
    }

    void ISoundInspector.SetSoundHistory(bool on) => _soundHistory.Set(on);

    int ISoundInspector.SoundChannelHistory(int channel, Span<float> dest)
    {
        InspectGuard.Index(channel, MdChannels + 1);
        return _soundHistory.Copy(channel, dest);
    }

    string ISoundInspector.SoundDescription()
    {
        var sb = new System.Text.StringBuilder();
        var snd = (ISoundInspector)this;
        for (int c = 0; c < MdChannels; c++) sb.Append(snd.SoundChannelName(c)).Append(": ").Append(snd.SoundChannelState(c)).Append("\r\n");
        sb.Append(Ym.Describe());
        return sb.ToString();
    }
}
