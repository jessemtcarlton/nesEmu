using System.Text;
using NesCore;
using NesCore.Inspect;

namespace CommodoreCore;

/// <summary>
/// The Commodore 64 as the debug viewers see it (<see cref="NesCore.Inspect"/>): the VIC-II's character set (hi-res and
/// multicolour), the screen in its graphics mode, the eight sprites and the 16 colours with the colour registers
/// (VicII.Inspect.cs), and the SID's three voices with a debug mute (Sid.Inspect.cs). Reads only.
/// </summary>
public sealed partial class C64 : ISpriteInspector, ITileInspector, ILayerInspector, IPaletteInspector, ISoundInspector
{
    [NonState] readonly SoundHistory _soundHistory = new(Sid.Voices);

    /// <summary>The CPU address of the VIC-II's 16 KB bank (CIA 2 port A bits 0-1, inverted).</summary>
    internal int VicBankBase => (3 - (Cia2.PortAOut & 3)) << 14;

    int ISpriteInspector.SpriteCount => 8;

    void ISpriteInspector.GetSprite(int index, out SpriteInfo info)
    {
        InspectGuard.Index(index, 8);
        Vic.InspectSprite(index, out info);
        info.Y -= FrameTopCut;
    }

    void ISpriteInspector.RenderSprite(int index, Span<uint> dest)
    {
        InspectGuard.Index(index, 8);
        Vic.InspectRenderSprite(index, dest);
    }

    int ITileInspector.TileSheetCount => 2;

    void ITileInspector.GetTileSheet(int sheet, out TileSheetInfo info)
    {
        InspectGuard.Index(sheet, 2);
        Vic.InspectSheet(sheet, out info);
    }

    void ITileInspector.RenderTileSheet(int sheet, int palette, Span<uint> dest)
    {
        InspectGuard.Index(sheet, 2);
        InspectGuard.Index(palette, 2);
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

    // palette 0: the 16 colours; palette 1: the colour registers $D020-$D02E (border, backgrounds 0-3, sprite multicolours, sprites 0-7)
    int IPaletteInspector.PaletteCount => 2;

    int IPaletteInspector.ColorsPerPalette => 16;

    string IPaletteInspector.PaletteName(int palette)
    {
        InspectGuard.Index(palette, 2);
        return palette == 0 ? "VIC-II colours" : "Registers $D020-$D02E";
    }

    uint IPaletteInspector.PaletteColor(int palette, int index)
    {
        InspectGuard.Index(palette, 2);
        InspectGuard.Index(index, 16);
        return palette == 0 ? VicII.Palette[index] : index < 15 ? VicII.Palette[Vic.InspectColourRegister(index)] : 0xFF000000u;
    }

    int IPaletteInspector.PaletteRawValue(int palette, int index)
    {
        InspectGuard.Index(palette, 2);
        InspectGuard.Index(index, 16);
        return palette == 0 ? index : index < 15 ? Vic.InspectColourRegister(index) : 0;
    }

    int ISoundInspector.SoundChannelCount => Sid.Voices;

    int ISoundInspector.SoundChannelMaxLevel(int channel)
    {
        InspectGuard.Index(channel, Sid.Voices);
        return 255;
    }

    string ISoundInspector.SoundChannelName(int channel)
    {
        InspectGuard.Index(channel, Sid.Voices);
        return $"SID voice {channel + 1}";
    }

    string ISoundInspector.SoundChannelState(int channel)
    {
        InspectGuard.Index(channel, Sid.Voices);
        return Sid.VoiceState(channel);
    }

    int ISoundInspector.SoundChannelLevel(int channel)
    {
        InspectGuard.Index(channel, Sid.Voices);
        return Sid.VoiceLevel(channel);
    }

    bool ISoundInspector.SoundChannelMuted(int channel)
    {
        InspectGuard.Index(channel, Sid.Voices);
        return (Sid.MuteMask >> channel & 1) != 0;
    }

    void ISoundInspector.SetSoundChannelMuted(int channel, bool muted)
    {
        InspectGuard.Index(channel, Sid.Voices);
        Sid.MuteMask = muted ? Sid.MuteMask | 1 << channel : Sid.MuteMask & ~(1 << channel);
    }

    void ISoundInspector.SetSoundHistory(bool on)
    {
        Sid.History = _soundHistory;
        _soundHistory.Set(on);
    }

    int ISoundInspector.SoundChannelHistory(int channel, Span<float> dest)
    {
        InspectGuard.Index(channel, Sid.Voices + 1);
        return _soundHistory.Copy(channel, dest);
    }

    string ISoundInspector.SoundDescription()
    {
        var sb = new StringBuilder();
        for (int v = 0; v < Sid.Voices; v++) sb.Append("Voice ").Append(v + 1).Append(": ").Append(Sid.VoiceState(v)).Append("\r\n");
        sb.Append(Sid.FilterState()).Append("\r\n");
        return sb.ToString();
    }
}
