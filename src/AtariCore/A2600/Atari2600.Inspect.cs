using System.Globalization;
using System.Text;
using NesCore;
using NesCore.Inspect;

namespace AtariCore;

/// <summary>
/// The 2600 as the debug viewers see it (<see cref="NesCore.Inspect"/>). The TIA has no video memory: what it drew is the only
/// record, so once a viewer has asked, the TIA notes for each pixel which objects were on and the colour registers then
/// (Tia.Inspect.cs), and the viewers show the last frame finished after that. Layers: the whole frame with every line (the
/// picture's window marked) and the playfield, ball, players and missiles each by itself in its colour; sprites: the five objects,
/// each as drawn down the shown picture (its box from the first to the last pixel it lit); the 128 colours by hue and the four
/// colour registers; the two sound channels with a debug mute. No tiles. Reads only.
/// </summary>
public sealed partial class Atari2600 : ISpriteInspector, ITileInspector, ILayerInspector, IPaletteInspector, ISoundInspector
{
    static readonly string[] ObjectNames = ["Player 0", "Player 1", "Missile 0", "Missile 1", "Ball"];
    static readonly int[] ObjectBits = [Tia.ObjP0, Tia.ObjP1, Tia.ObjM0, Tia.ObjM1, Tia.ObjBl];
    static readonly string[] LayerNames = ["Frame (every line)", "Playfield", "Ball", "Player 0", "Player 1", "Missile 0", "Missile 1"];
    static readonly int[] LayerBits = [0, Tia.ObjPf, Tia.ObjBl, Tia.ObjP0, Tia.ObjP1, Tia.ObjM0, Tia.ObjM1];
    const int Hues = 16, RegisterPalette = 16;

    [NonState] SoundHistory? _soundHistory;

    uint[] Palette => Region switch { Region2600.Pal => AtariPalettes.Pal, Region2600.Secam => AtariPalettes.Secam, _ => AtariPalettes.Ntsc };

    /// <summary>The object words of the last frame; asking starts the recording (empty until a frame has been drawn with it).</summary>
    ReadOnlySpan<uint> Objects()
    {
        Tia.RecordObjects();
        return Tia.ObjectFrame;
    }

    /// <summary>The colour object bit <paramref name="bit"/> shows in object word <paramref name="w"/> at TIA pixel x.</summary>
    static int ObjectColour(uint w, int bit, int x) => bit switch
    {
        Tia.ObjP0 or Tia.ObjM0 => (int)(w >> 8 & 0xFF),
        Tia.ObjP1 or Tia.ObjM1 => (int)(w >> 16 & 0xFF),
        Tia.ObjPf when (w & Tia.ObjScore) != 0 => (int)(x < 80 ? w >> 8 & 0xFF : w >> 16 & 0xFF),
        _ => (int)(w >> 24),
    };

    // ---------------------------------------------------------------- layers

    int ILayerInspector.LayerCount => LayerNames.Length;

    void ILayerInspector.GetLayer(int layer, out LayerInfo info)
    {
        InspectGuard.Index(layer, LayerNames.Length);
        bool recorded = Tia.ObjectFrame != null;
        info = new LayerInfo
        {
            Name = LayerNames[layer], MapWidth = PictureWidth, MapHeight = Tia.MaxLines, ViewWidth = PictureWidth, ViewHeight = _videoHeight,
            ScrollX = 0, ScrollY = ShownTop, Enabled = true,
            Note = layer == 0
                ? string.Create(CultureInfo.InvariantCulture, $"{Tia.LastFrameLines} lines, picture from line {ShownTop}, VBLANK off on lines {Tia.FirstVisible}-{Tia.LastVisible}")
                : recorded ? "the last frame, this object alone in its colour" : "recorded from the next frame on",
        };
    }

    void ILayerInspector.RenderLayer(int layer, Span<uint> dest)
    {
        InspectGuard.Index(layer, LayerNames.Length);
        var pal = Palette;
        int size = Tia.MaxLines * Tia.Width;
        if (layer == 0)
        {
            var src = Tia.Finished;
            for (int i = 0; i < size; i++) dest[2 * i] = dest[2 * i + 1] = pal[src[i]];
            return;
        }
        var obj = Objects();
        int bit = LayerBits[layer];
        for (int i = 0; i < size; i++)
        {
            uint w = obj.Length > 0 ? obj[i] : 0;
            dest[2 * i] = dest[2 * i + 1] = (w & bit) != 0 ? pal[ObjectColour(w, bit, i % Tia.Width)] : 0xFF000000u;
        }
    }

    string ILayerInspector.DescribeMapPosition(int layer, int x, int y)
    {
        InspectGuard.Index(layer, LayerNames.Length);
        if ((uint)x >= PictureWidth || (uint)y >= Tia.MaxLines) return "";
        var obj = Tia.ObjectFrame;
        var sb = new StringBuilder(string.Create(CultureInfo.InvariantCulture, $"line {y}  pixel {x / 2}  colour ${Tia.Finished[y * Tia.Width + x / 2]:X2}"));
        if (obj != null)
        {
            uint w = obj[y * Tia.Width + x / 2];
            for (int i = 1; i < LayerNames.Length; i++) if ((w & LayerBits[i]) != 0) sb.Append("  ").Append(LayerNames[i].ToLowerInvariant());
        }
        return sb.ToString();
    }

    // ---------------------------------------------------------------- tiles: none

    int ITileInspector.TileSheetCount => 0;

    void ITileInspector.GetTileSheet(int sheet, out TileSheetInfo info)
    {
        InspectGuard.Index(sheet, 0);
        info = default;
    }

    void ITileInspector.RenderTileSheet(int sheet, int palette, Span<uint> dest) => InspectGuard.Index(sheet, 0);

    // ---------------------------------------------------------------- the five objects

    /// <summary>Object <paramref name="o"/>'s box in the shown picture (TIA pixels and picture rows); empty: Width 0.</summary>
    (int X, int Y, int W, int H) ObjectBox(int o)
    {
        var obj = Tia.ObjectFrame;
        int bit = ObjectBits[o];
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
        if (obj != null)
            for (int y = 0; y < _videoHeight; y++)
            {
                int line = ShownTop + y;
                if ((uint)line >= Tia.MaxLines) continue;
                for (int x = 0; x < Tia.Width; x++)
                    if ((obj[line * Tia.Width + x] & bit) != 0)
                    {
                        if (x < x0) x0 = x;
                        if (x > x1) x1 = x;
                        if (y < y0) y0 = y;
                        y1 = y;
                    }
            }
        return x1 < 0 ? (0, 0, 0, 0) : (x0, y0, x1 - x0 + 1, y1 - y0 + 1);
    }

    int ISpriteInspector.SpriteCount => ObjectNames.Length;

    void ISpriteInspector.GetSprite(int index, out SpriteInfo info)
    {
        InspectGuard.Index(index, ObjectNames.Length);
        Objects();
        var (x, y, w, h) = ObjectBox(index);
        bool shown = w > 0;
        int pos = index switch { 0 => Tia.CntP0, 1 => Tia.CntP1, 2 => Tia.CntM0, 3 => Tia.CntM1, _ => Tia.CntBl };
        byte nusiz = index is 0 or 2 ? Tia.Nusiz0 : Tia.Nusiz1;
        info = new SpriteInfo
        {
            RawX = pos, RawY = 0, X = 2 * x, Y = y, Width = Math.Max(2, 2 * w), Height = Math.Max(1, h), Tile = -1, Palette = RegisterPalette,
            Note = string.Create(CultureInfo.InvariantCulture,
                $"{ObjectNames[index]}: {(shown ? $"drawn on rows {y}-{y + h - 1}" : "not drawn in the shown picture")}{(index < 4 ? $", NUSIZ{index & 1} ${nusiz:X2}" : $", CTRLPF ${Tia.Ctrlpf:X2}")}, counter {pos} now"),
        };
    }

    void ISpriteInspector.RenderSprite(int index, Span<uint> dest)
    {
        InspectGuard.Index(index, ObjectNames.Length);
        var obj = Objects();
        var (x0, y0, w, h) = ObjectBox(index);
        int sw = Math.Max(2, 2 * w), sh = Math.Max(1, h);
        dest[..(sw * sh)].Clear();
        if (w == 0) return;
        var pal = Palette;
        int bit = ObjectBits[index];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                uint word = obj[(ShownTop + y0 + y) * Tia.Width + x0 + x];
                if ((word & bit) == 0) continue;
                uint c = pal[ObjectColour(word, bit, x0 + x)];
                dest[y * sw + 2 * x] = dest[y * sw + 2 * x + 1] = c;
            }
    }

    // ---------------------------------------------------------------- colours

    int IPaletteInspector.PaletteCount => Hues + 1;

    int IPaletteInspector.ColorsPerPalette => 8;

    string IPaletteInspector.PaletteName(int palette)
    {
        InspectGuard.Index(palette, Hues + 1);
        return palette == RegisterPalette ? "Colour registers (COLUP0, COLUP1, COLUPF, COLUBK)" : string.Create(CultureInfo.InvariantCulture, $"Hue {palette:X}");
    }

    int RegisterValue(int index) => index switch { 0 => Tia.Colup0, 1 => Tia.Colup1, 2 => Tia.Colupf, 3 => Tia.Colubk, _ => -1 };

    uint IPaletteInspector.PaletteColor(int palette, int index)
    {
        InspectGuard.Index(palette, Hues + 1);
        InspectGuard.Index(index, 8);
        if (palette != RegisterPalette) return Palette[palette * 16 + index * 2];
        int v = RegisterValue(index);
        return v < 0 ? 0xFF000000u : Palette[v];
    }

    int IPaletteInspector.PaletteRawValue(int palette, int index)
    {
        InspectGuard.Index(palette, Hues + 1);
        InspectGuard.Index(index, 8);
        return palette != RegisterPalette ? palette * 16 + index * 2 : Math.Max(0, RegisterValue(index));
    }

    // ---------------------------------------------------------------- sound

    double AudioClock => Region == Region2600.Ntsc ? 3579545.0 / 114 : 3546894.0 / 114;

    int ISoundInspector.SoundChannelCount => 2;

    int ISoundInspector.SoundChannelMaxLevel(int channel) { InspectGuard.Index(channel, 2); return 15; }

    string ISoundInspector.SoundChannelName(int channel) { InspectGuard.Index(channel, 2); return channel == 0 ? "TIA 1" : "TIA 2"; }

    string ISoundInspector.SoundChannelState(int channel) { InspectGuard.Index(channel, 2); return Tia.Audio.ChannelState(channel, AudioClock); }

    int ISoundInspector.SoundChannelLevel(int channel) { InspectGuard.Index(channel, 2); return Tia.Audio.ChannelLevel(channel); }

    bool ISoundInspector.SoundChannelMuted(int channel) { InspectGuard.Index(channel, 2); return (Tia.Audio.MuteMask >> channel & 1) != 0; }

    void ISoundInspector.SetSoundChannelMuted(int channel, bool muted)
    {
        InspectGuard.Index(channel, 2);
        var a = Tia.Audio;
        a.MuteMask = muted ? a.MuteMask | 1 << channel : a.MuteMask & ~(1 << channel);
    }

    void ISoundInspector.SetSoundHistory(bool on)
    {
        _soundHistory ??= new SoundHistory(2);
        _soundHistory.Set(on);
        Tia.Audio.History = _soundHistory;
    }

    int ISoundInspector.SoundChannelHistory(int channel, Span<float> dest)
    {
        InspectGuard.Index(channel, 3);
        return _soundHistory?.Copy(channel, dest) ?? 0;
    }

    string ISoundInspector.SoundDescription() =>
        "TIA 1: " + Tia.Audio.ChannelState(0, AudioClock) + "\r\nTIA 2: " + Tia.Audio.ChannelState(1, AudioClock) + "\r\n";
}
