using System.Globalization;
using NesCore;
using NesCore.Inspect;
using SmsCore;

namespace MdCore;

/// <summary>
/// The Mega Drive as the debug viewers see it (<see cref="NesCore.Inspect"/>): 80 sprites with their link list, VRAM as four tile
/// sheets, planes A and B and the window, CRAM as four palettes, and the YM2612's six FM channels plus the PSG's four with a debug
/// mute. With the 32X: its two frame buffers as layers, its 256 palette entries as 16 more palettes and the PWM's two sides; with
/// the Sega CD: Word RAM as four more tile sheets (as laid out in 2M mode) and the RF5C164's eight PCM channels. Reads only
/// (MdVdp.Inspect.cs, Ym2612.Inspect.cs, SmsPsg.Inspect.cs, Mars.Inspect.cs, Rf5c164.Inspect.cs).
/// </summary>
public sealed partial class Md : ISpriteInspector, ITileInspector, ILayerInspector, IPaletteInspector, ISoundInspector
{
    const int MdSheets = 4, MdLayers = 3, MdPalettes = 4, FmChannels = 6, MdChannels = 10, WordRamSheets = 4, MarsPalettes = 16;

    [NonState] readonly SoundHistory _soundHistory = new(MdChannels + 2 + 8);

    /// <summary>Bit 0: the 32X's left PWM side is left out of the output, bit 1 the right. Debug only, as the other mutes.</summary>
    [NonState] public int PwmMuteMask;

    int SheetCount => MdSheets + (Mcd != null ? WordRamSheets : 0);
    int LayerCount => MdLayers + (Mars != null ? 2 : 0);
    int PaletteCount => MdPalettes + (Mars != null ? MarsPalettes : 0);
    int ChannelCount => MdChannels + (Mars != null ? 2 : 0) + (Mcd != null ? 8 : 0);
    int PcmFirst => MdChannels + (Mars != null ? 2 : 0);
    double ShClock => (Pal ? PalMaster : NtscMaster) * 3 / 7;

    /// <summary>Colour <paramref name="index"/> of viewer palette <paramref name="palette"/> (the VDP's four, then the 32X's).</summary>
    uint ViewerColour(int palette, int index) =>
        palette < MdPalettes ? Vdp.InspectColor(palette * 16 + index) : Mars!.Rgb(Mars.PaletteEntry((palette - MdPalettes) * 16 + index));

    void RecordSoundHistory(float psg)
    {
        for (int c = 0; c < FmChannels; c++) _soundHistory.Put(c, Ym.LastOutput[c] / 256f);
        for (int c = 0; c < 4; c++) _soundHistory.Put(FmChannels + c, Psg.ChannelValue(c) * 4);
        int n = MdChannels;
        if (Mars is { } m) { _soundHistory.Put(n++, m.PwmLevel(0) * 2); _soundHistory.Put(n++, m.PwmLevel(1) * 2); }
        if (Mcd is { } cd) for (int c = 0; c < 8; c++) _soundHistory.Put(n++, cd.Pcm.ChannelValue(c) / 32768f);
        _soundHistory.Put(n, Math.Clamp(Ym.Left * FmGain + Ym.Right * FmGain + psg * 2, -2f, 2f) * 0.5f);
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

    int ITileInspector.TileSheetCount => SheetCount;

    void ITileInspector.GetTileSheet(int sheet, out TileSheetInfo info)
    {
        InspectGuard.Index(sheet, SheetCount);
        if (sheet >= MdSheets)
        {
            int k = sheet - MdSheets;
            info = new TileSheetInfo
            {
                Name = string.Create(CultureInfo.InvariantCulture, $"Word RAM ${k * 0x10000:X5}-${k * 0x10000 + 0xFFFF:X5} ({Mcd!.WordRamState})"),
                Columns = 16, Rows = 128, BitsPerPixel = 4, BaseAddress = k * 0x10000, BytesPerTile = 32,
            };
            return;
        }
        info = new TileSheetInfo
        {
            Name = string.Create(CultureInfo.InvariantCulture, $"VRAM ${sheet * 0x4000:X4}-${sheet * 0x4000 + 0x3FFF:X4} (tiles ${sheet * 512:X3}-${sheet * 512 + 511:X3})"),
            Columns = 16, Rows = 32, BitsPerPixel = 4, BaseAddress = sheet * 0x4000, BytesPerTile = 32,
        };
    }

    void ITileInspector.RenderTileSheet(int sheet, int palette, Span<uint> dest)
    {
        InspectGuard.Index(sheet, SheetCount);
        InspectGuard.Index(palette, PaletteCount);
        if (sheet < MdSheets && palette < MdPalettes) { Vdp.InspectTiles(sheet, palette, dest); return; }
        // Word RAM, or VRAM in a 32X palette: 4-bit tiles, 32 bytes each, the high nibble first
        ReadOnlySpan<byte> src = sheet < MdSheets ? Vdp.Vram.AsSpan(sheet * 0x4000, 0x4000) : Mcd!.WordRam.AsSpan((sheet - MdSheets) * 0x10000, 0x10000);
        int tiles = src.Length / 32;
        for (int t = 0; t < tiles; t++)
            for (int r = 0; r < 8; r++)
                for (int b = 0; b < 4; b++)
                {
                    byte v = src[t * 32 + r * 4 + b];
                    int o = ((t >> 4) * 8 + r) * 128 + (t & 15) * 8 + b * 2;
                    dest[o] = ViewerColour(palette, v >> 4);
                    dest[o + 1] = ViewerColour(palette, v & 15);
                }
    }

    int ILayerInspector.LayerCount => LayerCount;

    void ILayerInspector.GetLayer(int layer, out LayerInfo info)
    {
        InspectGuard.Index(layer, LayerCount);
        if (layer < MdLayers) { Vdp.InspectLayer(layer, out info); return; }
        var m = Mars!;
        int b = layer - MdLayers;
        info = new LayerInfo
        {
            Name = string.Create(CultureInfo.InvariantCulture, $"32X frame buffer {b}{(m.ShownBuffer == b ? " (shown)" : " (drawn)")}"),
            MapWidth = 320, MapHeight = 240, ViewWidth = 320, ViewHeight = 240, Enabled = m.PictureMode != 0,
            Note = string.Create(CultureInfo.InvariantCulture, $"{m.ModeName}, the picture {(m.PictureInFront ? "in front of" : "behind")} the Mega Drive's; index 0 drawn black"),
        };
    }

    void ILayerInspector.RenderLayer(int layer, Span<uint> dest)
    {
        InspectGuard.Index(layer, LayerCount);
        if (layer < MdLayers) Vdp.InspectRenderLayer(layer, dest);
        else Mars!.InspectFrameBuffer(layer - MdLayers, dest);
    }

    string ILayerInspector.DescribeMapPosition(int layer, int x, int y)
    {
        InspectGuard.Index(layer, LayerCount);
        if (layer < MdLayers) return Vdp.InspectDescribe(layer, x, y);
        if ((uint)x >= 320 || (uint)y >= 240) return "";
        return string.Create(CultureInfo.InvariantCulture, $"({x},{y})  line at word ${Mars!.LineAddress(layer - MdLayers, y):X4}");
    }

    int IPaletteInspector.PaletteCount => PaletteCount;

    int IPaletteInspector.ColorsPerPalette => 16;

    string IPaletteInspector.PaletteName(int palette)
    {
        InspectGuard.Index(palette, PaletteCount);
        return palette < MdPalettes ? $"Palette {palette}" : string.Create(CultureInfo.InvariantCulture, $"32X {(palette - MdPalettes) * 16}-{(palette - MdPalettes) * 16 + 15}");
    }

    uint IPaletteInspector.PaletteColor(int palette, int index)
    {
        InspectGuard.Index(palette, PaletteCount);
        InspectGuard.Index(index, 16);
        return ViewerColour(palette, index);
    }

    int IPaletteInspector.PaletteRawValue(int palette, int index)
    {
        InspectGuard.Index(palette, PaletteCount);
        InspectGuard.Index(index, 16);
        return palette < MdPalettes ? Vdp.Cram[palette * 16 + index] : Mars!.PaletteEntry((palette - MdPalettes) * 16 + index);
    }

    int ISoundInspector.SoundChannelCount => ChannelCount;

    /// <summary>Which add-on channel <paramref name="channel"/> is: 0 the console's, 1 a PWM side, 2 a PCM channel.</summary>
    int AddOn(int channel) => channel < MdChannels ? 0 : channel < PcmFirst ? 1 : 2;

    int ISoundInspector.SoundChannelMaxLevel(int channel)
    {
        InspectGuard.Index(channel, ChannelCount);
        return AddOn(channel) switch { 1 => 128, 2 => 128, _ => channel < FmChannels ? 256 : 15 };
    }

    string ISoundInspector.SoundChannelName(int channel)
    {
        InspectGuard.Index(channel, ChannelCount);
        return AddOn(channel) switch
        {
            1 => channel == MdChannels ? "PWM left" : "PWM right",
            2 => $"PCM {channel - PcmFirst + 1}",
            _ => channel < FmChannels ? $"FM {channel + 1}" : SmsPsg.ChannelName(channel - FmChannels),
        };
    }

    string ISoundInspector.SoundChannelState(int channel)
    {
        InspectGuard.Index(channel, ChannelCount);
        return AddOn(channel) switch
        {
            1 => Mars!.PwmState(channel - MdChannels, ShClock),
            2 => Mcd!.Pcm.ChannelState(channel - PcmFirst, MegaCd.SubClock / (double)Rf5c164.ClocksPerSample),
            _ => channel < FmChannels ? Ym.ChannelState(channel) : Psg.ChannelState(channel - FmChannels, (Pal ? PalMaster : NtscMaster) / 15),
        };
    }

    int ISoundInspector.SoundChannelLevel(int channel)
    {
        InspectGuard.Index(channel, ChannelCount);
        return AddOn(channel) switch
        {
            1 => Math.Min(128, (int)Math.Abs(Mars!.PwmLevel(channel - MdChannels) * 256)),
            2 => Math.Min(128, Math.Abs(Mcd!.Pcm.ChannelValue(channel - PcmFirst)) >> 8),
            _ => channel < FmChannels ? Math.Min(256, Math.Abs(Ym.LastOutput[channel])) : Psg.ChannelLevel(channel - FmChannels),
        };
    }

    bool ISoundInspector.SoundChannelMuted(int channel)
    {
        InspectGuard.Index(channel, ChannelCount);
        return AddOn(channel) switch
        {
            1 => (PwmMuteMask >> (channel - MdChannels) & 1) != 0,
            2 => (Mcd!.Pcm.MuteMask >> (channel - PcmFirst) & 1) != 0,
            _ => channel < FmChannels ? (Ym.MuteMask >> channel & 1) != 0 : (Psg.MuteMask >> (channel - FmChannels) & 1) != 0,
        };
    }

    void ISoundInspector.SetSoundChannelMuted(int channel, bool muted)
    {
        InspectGuard.Index(channel, ChannelCount);
        static int Set(int mask, int bit, bool on) => on ? mask | 1 << bit : mask & ~(1 << bit);
        switch (AddOn(channel))
        {
            case 1: PwmMuteMask = Set(PwmMuteMask, channel - MdChannels, muted); break;
            case 2: Mcd!.Pcm.MuteMask = Set(Mcd.Pcm.MuteMask, channel - PcmFirst, muted); break;
            default:
                if (channel < FmChannels) Ym.MuteMask = Set(Ym.MuteMask, channel, muted);
                else Psg.MuteMask = Set(Psg.MuteMask, channel - FmChannels, muted);
                break;
        }
    }

    void ISoundInspector.SetSoundHistory(bool on) => _soundHistory.Set(on);

    int ISoundInspector.SoundChannelHistory(int channel, Span<float> dest)
    {
        InspectGuard.Index(channel, ChannelCount + 1);
        return _soundHistory.Copy(channel, dest);
    }

    string ISoundInspector.SoundDescription()
    {
        var sb = new System.Text.StringBuilder();
        var snd = (ISoundInspector)this;
        for (int c = 0; c < ChannelCount; c++) sb.Append(snd.SoundChannelName(c)).Append(": ").Append(snd.SoundChannelState(c)).Append("\r\n");
        sb.Append(Ym.Describe());
        return sb.ToString();
    }
}
