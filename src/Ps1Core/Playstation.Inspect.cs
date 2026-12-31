using System.Globalization;
using System.Text;
using NesCore.Inspect;

namespace Ps1Core;

/// <summary>
/// The PlayStation as the debug viewers see it (<see cref="NesCore.Inspect"/>): the whole 1024 x 512 VRAM as a layer (as 15-bit
/// colour, the display area marked), the texture page of the drawing mode as tiles in 4-bit, 8-bit and 15-bit form, the colour
/// tables (CLUTs) the last textured primitives used as palettes, and the SPU's 24 voices with a debug mute. No sprites: the GPU keeps no sprite table. Reads only.
/// </summary>
public sealed partial class Playstation : ILayerInspector, ITileInspector, IPaletteInspector, ISoundInspector, ISpriteInspector
{
    Gpu G => Machine.Gpu;

    // ---------------------------------------------------------------- sprites: none (the GPU draws rectangles from commands,
    // with no sprite table to list)

    int ISpriteInspector.SpriteCount => 0;

    void ISpriteInspector.GetSprite(int index, out SpriteInfo info) { InspectGuard.Index(index, 0); info = default; }

    void ISpriteInspector.RenderSprite(int index, Span<uint> dest) => InspectGuard.Index(index, 0);
    // ---------------------------------------------------------------- VRAM

    int ILayerInspector.LayerCount => 1;

    void ILayerInspector.GetLayer(int layer, out LayerInfo info)
    {
        InspectGuard.Index(layer, 1);
        var (w, h) = G.DisplaySize;
        info = new LayerInfo
        {
            Name = "VRAM (1024 x 512, 15-bit colour)", MapWidth = Gpu.VramWidth, MapHeight = Gpu.VramHeight,
            ScrollX = G.DisplayX, ScrollY = G.DisplayY, ViewWidth = w, ViewHeight = h, Enabled = !G.DisplayOff,
            Note = string.Create(CultureInfo.InvariantCulture,
                $"display area at ({G.DisplayX},{G.DisplayY}), {w} x {h}{((G.DisplayMode & 0x10) != 0 ? ", 24-bit colour" : "")}; drawing area ({G.DrawX1},{G.DrawY1})-({G.DrawX2},{G.DrawY2}), offset ({G.OffsetX},{G.OffsetY})"),
        };
    }

    void ILayerInspector.RenderLayer(int layer, Span<uint> dest)
    {
        InspectGuard.Index(layer, 1);
        var vram = G.Vram;
        int n = Math.Min(dest.Length, vram.Length);
        for (int i = 0; i < n; i++) dest[i] = Gpu.Rgb15(vram[i]);
    }

    string ILayerInspector.DescribeMapPosition(int layer, int x, int y)
    {
        InspectGuard.Index(layer, 1);
        if ((uint)x >= Gpu.VramWidth || (uint)y >= Gpu.VramHeight) return "";
        ushort p = G.Vram[y * Gpu.VramWidth + x];
        return string.Create(CultureInfo.InvariantCulture,
            $"({x},{y})  ${p:X4}  r{p & 0x1F} g{(p >> 5) & 0x1F} b{(p >> 10) & 0x1F}{((p & 0x8000) != 0 ? " mask" : "")}  texture page {x / 64 + (y / 256) * 16}");
    }

    // ---------------------------------------------------------------- the texture page

    static readonly string[] Depths = ["4-bit (CLUT)", "8-bit (CLUT)", "15-bit"];

    int ITileInspector.TileSheetCount => 3;

    void ITileInspector.GetTileSheet(int sheet, out TileSheetInfo info)
    {
        InspectGuard.Index(sheet, 3);
        var (px, py) = G.TexturePageOrigin;
        info = new TileSheetInfo
        {
            Name = string.Create(CultureInfo.InvariantCulture, $"Texture page {px / 64 + py / 256 * 16} at ({px},{py}) as {Depths[sheet]}{(G.TexturePageDepth == sheet ? " (the drawing mode's)" : "")}"),
            Columns = 32, Rows = 32, BitsPerPixel = sheet switch { 0 => 4, 1 => 8, _ => 16 },
            BaseAddress = py * Gpu.VramWidth + px, BytesPerTile = 8 * 8 * (sheet switch { 0 => 4, 1 => 8, _ => 16 }) / 8,
        };
    }

    void ITileInspector.RenderTileSheet(int sheet, int palette, Span<uint> dest)
    {
        InspectGuard.Index(sheet, 3);
        InspectGuard.Index(palette, PaletteCount);
        var (cx, cy) = ClutAt(palette);
        G.RenderTexturePage(sheet, cx, cy, dest);
    }

    // ---------------------------------------------------------------- CLUTs

    int PaletteCount => Math.Max(1, G.RecentClutCount);

    /// <summary>The VRAM position of palette <paramref name="palette"/>'s CLUT (the first one at (0,0) before any is used).</summary>
    (int X, int Y) ClutAt(int palette)
    {
        if (G.RecentClutCount == 0) return (0, 0);
        int k = G.RecentCluts[palette];
        return ((k & 0x3F) * 16, (k >> 6) & 0x1FF);
    }

    int IPaletteInspector.PaletteCount => PaletteCount;

    int IPaletteInspector.ColorsPerPalette => 16;

    string IPaletteInspector.PaletteName(int palette)
    {
        InspectGuard.Index(palette, PaletteCount);
        var (x, y) = ClutAt(palette);
        bool eight = G.RecentClutCount > 0 && (G.RecentCluts[palette] >> 15 & 1) != 0;
        return string.Create(CultureInfo.InvariantCulture, $"CLUT at ({x},{y}){(eight ? ", 8-bit (first 16 of 256)" : G.RecentClutCount > 0 ? ", 4-bit" : " (none used yet)")}");
    }

    uint IPaletteInspector.PaletteColor(int palette, int index) => Gpu.Rgb15((ushort)((IPaletteInspector)this).PaletteRawValue(palette, index));

    int IPaletteInspector.PaletteRawValue(int palette, int index)
    {
        InspectGuard.Index(palette, PaletteCount);
        InspectGuard.Index(index, 16);
        var (x, y) = ClutAt(palette);
        return G.Vram[y * Gpu.VramWidth + ((x + index) & (Gpu.VramWidth - 1))];
    }

    // ---------------------------------------------------------------- sound

    Spu S => Machine.Spu;

    int ISoundInspector.SoundChannelCount => Spu.Voices;

    int ISoundInspector.SoundChannelMaxLevel(int channel)
    {
        InspectGuard.Index(channel, Spu.Voices);
        return 32767;
    }

    string ISoundInspector.SoundChannelName(int channel)
    {
        InspectGuard.Index(channel, Spu.Voices);
        return string.Create(CultureInfo.InvariantCulture, $"Voice {channel + 1}");
    }

    string ISoundInspector.SoundChannelState(int channel)
    {
        InspectGuard.Index(channel, Spu.Voices);
        return S.VoiceState(channel);
    }

    int ISoundInspector.SoundChannelLevel(int channel)
    {
        InspectGuard.Index(channel, Spu.Voices);
        return S.Level[channel];
    }

    bool ISoundInspector.SoundChannelMuted(int channel)
    {
        InspectGuard.Index(channel, Spu.Voices);
        return (S.MuteMask >> channel & 1) != 0;
    }

    void ISoundInspector.SetSoundChannelMuted(int channel, bool muted)
    {
        InspectGuard.Index(channel, Spu.Voices);
        S.MuteMask = muted ? S.MuteMask | 1 << channel : S.MuteMask & ~(1 << channel);
    }

    void ISoundInspector.SetSoundHistory(bool on)
    {
        S.History ??= new SoundHistory(Spu.Voices);
        S.History.Set(on);
    }

    int ISoundInspector.SoundChannelHistory(int channel, Span<float> dest)
    {
        InspectGuard.Index(channel, Spu.Voices + 1);
        return S.History?.Copy(channel, dest) ?? 0;
    }

    string ISoundInspector.SoundDescription()
    {
        var sb = new StringBuilder();
        var s = (ISoundInspector)this;
        for (int c = 0; c < Spu.Voices; c++) sb.Append(s.SoundChannelName(c)).Append(": ").Append(s.SoundChannelState(c)).Append("\r\n");
        sb.Append(S.Description());
        return sb.ToString();
    }
}
