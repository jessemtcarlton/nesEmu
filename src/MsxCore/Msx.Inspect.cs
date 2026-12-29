using System.Globalization;
using System.Text;
using NesCore;
using NesCore.Inspect;
using SmsCore;

namespace MsxCore;

/// <summary>
/// The MSX as the debug viewers see it (<see cref="NesCore.Inspect"/>): the MSX1's TMS9918A through the Sega core's chip
/// (SmsVdp.Inspect.cs: its 16 colours, VRAM as patterns, the name table in its mode, 32 sprites) or the MSX2's V9938
/// (V9938.Inspect.cs), and the sound channels: the PSG's three, the SCC's five when the cartridge has one, the FM unit's nine
/// when it is plugged in. Reads only; the mutes change what the host plays, never the machine.
/// </summary>
public sealed partial class Msx : ISpriteInspector, ITileInspector, ILayerInspector, IPaletteInspector, ISoundInspector
{
    const int MaxChannels = 3 + 5 + Ym2413.Channels;

    [NonState] readonly SoundHistory _soundHistory = new(MaxChannels);

    SmsVdp? Tms => (Vdp as TmsVdp)?.Chip;
    V9938? V2 => Vdp as V9938;
    Scc? SccChip => Cart?.Scc;
    int SccChannels => SccChip != null ? 5 : 0;
    int ChannelCount => 3 + SccChannels + (FmUnit ? Ym2413.Channels : 0);

    /// <summary>Channel <paramref name="c"/> as (chip, its channel): 0 PSG, 1 SCC, 2 FM.</summary>
    (int Chip, int N) Channel(int c) => c < 3 ? (0, c) : c < 3 + SccChannels ? (1, c - 3) : (2, c - 3 - SccChannels);

    float ChannelValue(int c)
    {
        var (chip, n) = Channel(c);
        return chip switch { 0 => Psg.ChannelValue(n), 1 => SccChip!.ChannelValue(n), _ => Fm.ChannelValue(n) };
    }

    void RecordSoundHistory(float mix)
    {
        int n = ChannelCount;
        for (int c = 0; c < n; c++) _soundHistory.Put(c, ChannelValue(c));
        _soundHistory.Put(MaxChannels, Math.Clamp(mix * 2, -1f, 1f));
        _soundHistory.Next();
    }

    // ---------------------------------------------------------------- video

    int ISpriteInspector.SpriteCount => Tms?.InspectSpriteCount ?? V9938.InspectSprites;

    void ISpriteInspector.GetSprite(int index, out SpriteInfo info)
    {
        InspectGuard.Index(index, ((ISpriteInspector)this).SpriteCount);
        if (Tms is { } t) t.InspectSprite(index, out info);
        else V2!.InspectSprite(index, out info);
    }

    void ISpriteInspector.RenderSprite(int index, Span<uint> dest)
    {
        InspectGuard.Index(index, ((ISpriteInspector)this).SpriteCount);
        if (Tms is { } t) t.InspectRenderSprite(index, dest);
        else V2!.InspectRenderSprite(index, dest);
    }

    int ITileInspector.TileSheetCount => Tms?.InspectSheetCount ?? V9938.InspectSheets;

    void ITileInspector.GetTileSheet(int sheet, out TileSheetInfo info)
    {
        InspectGuard.Index(sheet, ((ITileInspector)this).TileSheetCount);
        if (Tms is { } t) t.InspectSheet(sheet, out info);
        else V2!.InspectSheet(sheet, out info);
    }

    void ITileInspector.RenderTileSheet(int sheet, int palette, Span<uint> dest)
    {
        InspectGuard.Index(sheet, ((ITileInspector)this).TileSheetCount);
        InspectGuard.Index(palette, ((IPaletteInspector)this).PaletteCount);
        if (Tms is { } t) t.InspectTiles(sheet, palette, dest);
        else V2!.InspectTiles(sheet, dest);
    }

    int ILayerInspector.LayerCount => 1;

    void ILayerInspector.GetLayer(int layer, out LayerInfo info)
    {
        InspectGuard.Index(layer, 1);
        if (Tms is { } t) t.InspectLayer(out info);
        else V2!.InspectLayer(out info);
    }

    void ILayerInspector.RenderLayer(int layer, Span<uint> dest)
    {
        InspectGuard.Index(layer, 1);
        if (Tms is { } t) t.InspectRenderLayer(dest);
        else V2!.InspectRenderLayer(dest);
    }

    string ILayerInspector.DescribeMapPosition(int layer, int x, int y)
    {
        InspectGuard.Index(layer, 1);
        return Tms is { } t ? t.InspectDescribe(x, y) : V2!.InspectDescribe(x, y);
    }

    int IPaletteInspector.PaletteCount => Tms?.InspectPaletteCount ?? V9938.InspectPalettes;

    int IPaletteInspector.ColorsPerPalette => 16;

    string IPaletteInspector.PaletteName(int palette)
    {
        InspectGuard.Index(palette, ((IPaletteInspector)this).PaletteCount);
        return Tms != null ? "TMS9918A colours" : V2!.InspectPaletteName(palette);
    }

    uint IPaletteInspector.PaletteColor(int palette, int index)
    {
        InspectGuard.Index(palette, ((IPaletteInspector)this).PaletteCount);
        InspectGuard.Index(index, 16);
        return Tms is { } t ? t.InspectColor(palette, index) : V2!.InspectColor(palette, index);
    }

    int IPaletteInspector.PaletteRawValue(int palette, int index)
    {
        InspectGuard.Index(palette, ((IPaletteInspector)this).PaletteCount);
        InspectGuard.Index(index, 16);
        return Tms is { } t ? t.InspectRaw(palette, index) : V2!.InspectRaw(palette, index);
    }

    // ---------------------------------------------------------------- sound

    int ISoundInspector.SoundChannelCount => ChannelCount;

    int ISoundInspector.SoundChannelMaxLevel(int channel)
    {
        InspectGuard.Index(channel, ChannelCount);
        return 15;
    }

    string ISoundInspector.SoundChannelName(int channel)
    {
        InspectGuard.Index(channel, ChannelCount);
        var (chip, n) = Channel(channel);
        return chip switch { 0 => $"PSG {(char)('A' + n)}", 1 => $"SCC {n + 1}", _ => Fm.ChannelName(n) };
    }

    string ISoundInspector.SoundChannelState(int channel)
    {
        InspectGuard.Index(channel, ChannelCount);
        var (chip, n) = Channel(channel);
        return chip switch { 0 => Psg.ChannelState(n, ClockHz / 2), 1 => SccChip!.ChannelState(n, ClockHz), _ => Fm.ChannelState(n) };
    }

    int ISoundInspector.SoundChannelLevel(int channel)
    {
        InspectGuard.Index(channel, ChannelCount);
        var (chip, n) = Channel(channel);
        return chip switch { 0 => Psg.ChannelValue(n) > 0 ? Psg.ChannelLevel(n) : 0, 1 => SccChip!.ChannelLevel(n), _ => Fm.ChannelLevel(n) };
    }

    bool ISoundInspector.SoundChannelMuted(int channel)
    {
        InspectGuard.Index(channel, ChannelCount);
        var (chip, n) = Channel(channel);
        int mask = chip switch { 0 => Psg.MuteMask, 1 => SccChip!.MuteMask, _ => Fm.MuteMask };
        return (mask >> n & 1) != 0;
    }

    void ISoundInspector.SetSoundChannelMuted(int channel, bool muted)
    {
        InspectGuard.Index(channel, ChannelCount);
        var (chip, n) = Channel(channel);
        static int Set(int mask, int n, bool on) => on ? mask | 1 << n : mask & ~(1 << n);
        switch (chip)
        {
            case 0: Psg.MuteMask = Set(Psg.MuteMask, n, muted); break;
            case 1: SccChip!.MuteMask = Set(SccChip.MuteMask, n, muted); break;
            default: Fm.MuteMask = Set(Fm.MuteMask, n, muted); break;
        }
    }

    void ISoundInspector.SetSoundHistory(bool on) => _soundHistory.Set(on);

    int ISoundInspector.SoundChannelHistory(int channel, Span<float> dest)
    {
        int n = ChannelCount;
        InspectGuard.Index(channel, n + 1);
        return _soundHistory.Copy(channel == n ? MaxChannels : channel, dest);
    }

    string ISoundInspector.SoundDescription()
    {
        var sb = new StringBuilder();
        var snd = (ISoundInspector)this;
        for (int c = 0; c < ChannelCount; c++) sb.Append(snd.SoundChannelName(c)).Append(": ").Append(snd.SoundChannelState(c)).Append("\r\n");
        sb.Append("PSG mixer (R7): ").Append(Psg.Regs[7].ToString("X2", CultureInfo.InvariantCulture))
          .Append(", envelope period ").Append(Psg.Regs[11] | Psg.Regs[12] << 8).Append("\r\n");
        if (SccChip == null) sb.Append("No SCC on this cartridge\r\n");
        if (!FmUnit) sb.Append("No FM unit plugged in\r\n");
        return sb.ToString();
    }
}
