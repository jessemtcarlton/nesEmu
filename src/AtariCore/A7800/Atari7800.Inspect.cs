using System.Globalization;
using System.Text;
using NesCore;
using NesCore.Inspect;

namespace AtariCore;

/// <summary>
/// The 7800 as the debug viewers see it (<see cref="NesCore.Inspect"/>). MARIA draws from display lists, so the viewers walk them
/// as they are in memory now (Maria.Inspect.cs): every object header of every zone is a sprite, drawn line by line by a copy of
/// MARIA; the layer is the whole screen drawn again by that copy from the lists, with each line's colours, CTRL and CHARBASE as
/// the machine noted them from the first time the layer was asked for (<see cref="_lineRegs"/>; one check of a field a line before
/// that), so a display list interrupt's changes are repeated; the tiles are the 256 characters at CHARBASE, 8 lines high, in 160A; the palettes are MARIA's eight with
/// the background colour; the sound is the TIA's two channels and, on a cartridge with one, POKEY's four. Reads only.
/// </summary>
public sealed partial class Atari7800 : ISpriteInspector, ITileInspector, ILayerInspector, IPaletteInspector, ISoundInspector
{
    [NonState] Maria? _shadow;
    [NonState] List<Maria.ObjectEntry>? _objects;
    [NonState] long _objectsFrame = -1;
    [NonState] SoundHistory? _soundHistory;

    /// <summary>Per line: BACKGRND, the 32 colour registers and CTRL as the line was drawn, and CHARBASE and CTRL as its DMA ran
    /// (<see cref="LineRegBytes"/> each), and whether the line was noted; null until a viewer asks for the layer.</summary>
    [NonState] byte[]? _lineRegs;
    [NonState] bool[]? _lineNoted;
    const int LineRegBytes = 36;

    /// <summary>Notes the colours of the line about to be drawn (EndLine, when <see cref="_lineRegs"/> is set).</summary>
    void NoteLineColours(int line)
    {
        if ((uint)line >= (uint)_lineNoted!.Length) return;
        int o = line * LineRegBytes;
        _lineRegs![o] = Maria.Backgrnd;
        Maria.Colour.CopyTo(_lineRegs, o + 1);
        _lineRegs[o + 33] = Maria.Ctrl;
        _lineNoted[line] = true;
    }

    /// <summary>Notes CHARBASE and CTRL as the line's DMA runs.</summary>
    void NoteLineDma(int line)
    {
        if ((uint)line >= (uint)_lineNoted!.Length) return;
        _lineRegs![line * LineRegBytes + 34] = Maria.Charbase;
        _lineRegs[line * LineRegBytes + 35] = Maria.Ctrl;
    }

    uint[] Palette => Pal ? AtariPalettes.Pal16 : AtariPalettes.Ntsc16;

    Maria Shadow()
    {
        if (_shadow == null)
        {
            _shadow = new Maria();
            _shadow.Attach(a => PeekBus(a & 0xFFFF));
        }
        _shadow.CopyFrom(Maria);
        return _shadow;
    }

    /// <summary>The object headers now (walked once a frame; with DMA off, none).</summary>
    List<Maria.ObjectEntry> Objects()
    {
        if (_objects == null || _objectsFrame != FrameCount)
        {
            _objects = Maria.DmaOn ? Maria.WalkObjects(a => PeekBus(a & 0xFFFF), FirstDmaLine, LastDmaLine) : [];
            _objectsFrame = FrameCount;
        }
        return _objects;
    }

    uint Shown(byte entry, Maria m)
    {
        byte c = m.ColourOf(entry);
        return Palette[m.ColourKill ? c & 0x0F : c];
    }

    // ---------------------------------------------------------------- the screen

    int ILayerInspector.LayerCount => 1;

    void ILayerInspector.GetLayer(int layer, out LayerInfo info)
    {
        InspectGuard.Index(layer, 1);
        int zones = 0, last = -1;
        foreach (var o in Objects()) if (o.Zone != last) { zones++; last = o.Zone; }
        info = new LayerInfo
        {
            Name = "Display lists", MapWidth = Maria.Width, MapHeight = VideoHeight, ViewWidth = Maria.Width, ViewHeight = VideoHeight,
            Enabled = Maria.DmaOn,
            Note = string.Create(CultureInfo.InvariantCulture,
                $"DLL ${Maria.Dpph:X2}{Maria.Dppl:X2}, {Objects().Count} objects in {zones} zones, CTRL ${Maria.Ctrl:X2} (read mode {Maria.Ctrl & 3}), CHARBASE ${Maria.Charbase:X2}; display list interrupts' changes are not shown"),
        };
    }

    void ILayerInspector.RenderLayer(int layer, Span<uint> dest)
    {
        InspectGuard.Index(layer, 1);
        var m = Shadow();
        uint bg = Shown(0, m);
        dest[..(Maria.Width * VideoHeight)].Fill(bg);
        if (!Maria.DmaOn) return;
        if (_lineRegs == null) { _lineRegs = new byte[Lines * LineRegBytes]; _lineNoted = new bool[Lines]; }
        m.StartFrame();
        for (int line = FirstDmaLine; line <= LastDmaLine; line++)
        {
            bool noted = _lineNoted![line];
            int o = line * LineRegBytes;
            if (noted) { m.Charbase = _lineRegs[o + 34]; m.Ctrl = _lineRegs[o + 35]; }
            m.RunLine();
            int y = line - ShownTop;
            if ((uint)y >= (uint)VideoHeight) continue;
            if (noted) { m.Backgrnd = _lineRegs[o]; Array.Copy(_lineRegs, o + 1, m.Colour, 0, 32); m.Ctrl = _lineRegs[o + 33]; }
            for (int x = 0; x < Maria.Width; x++) dest[y * Maria.Width + x] = Shown(m.Buffer[x], m);
        }
    }

    string ILayerInspector.DescribeMapPosition(int layer, int x, int y)
    {
        InspectGuard.Index(layer, 1);
        if ((uint)x >= Maria.Width || (uint)y >= VideoHeight) return "";
        int line = y + ShownTop;
        var sb = new StringBuilder(string.Create(CultureInfo.InvariantCulture, $"line {line}  x {x / 2} (160 mode)"));
        var list = Objects();
        for (int i = 0; i < list.Count; i++)
            if (line >= list[i].Line && line < list[i].Line + list[i].Height)
            {
                sb.Append(string.Create(CultureInfo.InvariantCulture, $"  zone {list[i].Zone}"));
                break;
            }
        return sb.ToString();
    }

    // ---------------------------------------------------------------- characters

    int ITileInspector.TileSheetCount => 1;

    void ITileInspector.GetTileSheet(int sheet, out TileSheetInfo info)
    {
        InspectGuard.Index(sheet, 1);
        info = new TileSheetInfo
        {
            Name = string.Create(CultureInfo.InvariantCulture, $"Characters at ${Maria.Charbase:X2}00 (8 lines, 160A)"),
            Columns = 16, Rows = 16, BitsPerPixel = 2, BaseAddress = Maria.Charbase << 8, BytesPerTile = 8,
        };
    }

    void ITileInspector.RenderTileSheet(int sheet, int palette, Span<uint> dest)
    {
        InspectGuard.Index(sheet, 1);
        InspectGuard.Index(palette, 8);
        var pal = Palette;
        for (int t = 0; t < 256; t++)
            for (int r = 0; r < 8; r++)
            {
                // a zone of 8 lines starts at offset 7: the character's top line is the highest page
                byte d = PeekBus(((Maria.Charbase + 7 - r) & 0xFF) << 8 | t);
                int o = ((t >> 4) * 8 + r) * 128 + (t & 15) * 8;
                for (int p = 0; p < 4; p++)
                {
                    int c = d >> (6 - 2 * p) & 3;
                    uint v = pal[c == 0 ? Maria.Backgrnd : Maria.Colour[palette * 4 + c]];
                    dest[o + 2 * p] = dest[o + 2 * p + 1] = v;
                }
            }
    }

    // ---------------------------------------------------------------- objects

    int ISpriteInspector.SpriteCount => Objects().Count;

    void ISpriteInspector.GetSprite(int index, out SpriteInfo info)
    {
        var list = Objects();
        InspectGuard.Index(index, list.Count);
        var o = list[index];
        var m = Shadow();
        info = new SpriteInfo
        {
            RawX = o.Hpos, RawY = o.Line, X = o.Hpos * 2 >= Maria.Width + 192 ? o.Hpos * 2 - 512 : o.Hpos * 2, Y = o.Line - ShownTop,
            Width = Math.Max(1, m.ObjectPixels(o)), Height = o.Height, Tile = o.Hi << 8 | o.Lo, Palette = o.Palette,
            Note = string.Create(CultureInfo.InvariantCulture,
                $"zone {o.Zone}, header ${o.Header:X4}, {(o.Indirect ? "characters" : "direct")} at ${o.Hi:X2}{o.Lo:X2}, {o.Width} bytes, palette {o.Palette}{(o.WriteMode ? ", write mode" : "")}{(o.H16 || o.H8 ? ", holey DMA" : "")}"),
        };
    }

    void ISpriteInspector.RenderSprite(int index, Span<uint> dest)
    {
        var list = Objects();
        InspectGuard.Index(index, list.Count);
        var o = list[index];
        var m = Shadow();
        int w = Math.Max(1, m.ObjectPixels(o));
        for (int r = 0; r < o.Height; r++)
        {
            m.DrawObjectLine(o, o.Height - 1 - r);
            for (int x = 0; x < w; x++)
            {
                byte e = m.Buffer[x];
                dest[r * w + x] = e == 0 ? 0 : Shown(e, m);
            }
        }
    }

    // ---------------------------------------------------------------- colours

    int IPaletteInspector.PaletteCount => 8;

    int IPaletteInspector.ColorsPerPalette => 4;

    string IPaletteInspector.PaletteName(int palette)
    {
        InspectGuard.Index(palette, 8);
        return string.Create(CultureInfo.InvariantCulture, $"P{palette} (colour 0: BACKGRND)");
    }

    uint IPaletteInspector.PaletteColor(int palette, int index)
    {
        InspectGuard.Index(palette, 8);
        InspectGuard.Index(index, 4);
        return Palette[((IPaletteInspector)this).PaletteRawValue(palette, index)];
    }

    int IPaletteInspector.PaletteRawValue(int palette, int index)
    {
        InspectGuard.Index(palette, 8);
        InspectGuard.Index(index, 4);
        return index == 0 ? Maria.Backgrnd : Maria.Colour[palette * 4 + index];
    }

    // ---------------------------------------------------------------- sound

    bool HasPokey => Cart.PokeyAt4000 || Cart.PokeyAt450;

    int Channels => HasPokey ? 6 : 2;

    double TiaClock => (Pal ? 1773447.0 : 1789773.0) / 57;

    void RecordSoundHistory(SoundHistory h, float output)
    {
        var a = Tia.Audio;
        h.Put(0, a.ChannelLevel(0) / 15f);
        h.Put(1, a.ChannelLevel(1) / 15f);
        int n = 2;
        if (HasPokey) for (int c = 0; c < 4; c++) h.Put(n++, Pokey.ChannelLevel(c) / 15f);
        h.Put(n, Math.Clamp(output * 2 - 1, -1f, 1f));
        h.Next();
    }

    int ISoundInspector.SoundChannelCount => Channels;

    int ISoundInspector.SoundChannelMaxLevel(int channel) { InspectGuard.Index(channel, Channels); return 15; }

    string ISoundInspector.SoundChannelName(int channel)
    {
        InspectGuard.Index(channel, Channels);
        return channel < 2 ? $"TIA {channel + 1}" : $"POKEY {channel - 1}";
    }

    string ISoundInspector.SoundChannelState(int channel)
    {
        InspectGuard.Index(channel, Channels);
        return channel < 2 ? Tia.Audio.ChannelState(channel, TiaClock) : Pokey.ChannelState(channel - 2, Pal ? 1773447.0 : 1789773.0);
    }

    int ISoundInspector.SoundChannelLevel(int channel)
    {
        InspectGuard.Index(channel, Channels);
        return channel < 2 ? Tia.Audio.ChannelLevel(channel) : Pokey.ChannelLevel(channel - 2);
    }

    bool ISoundInspector.SoundChannelMuted(int channel)
    {
        InspectGuard.Index(channel, Channels);
        return channel < 2 ? (Tia.Audio.MuteMask >> channel & 1) != 0 : (Pokey.MuteMask >> (channel - 2) & 1) != 0;
    }

    void ISoundInspector.SetSoundChannelMuted(int channel, bool muted)
    {
        InspectGuard.Index(channel, Channels);
        static int Set(int mask, int bit, bool on) => on ? mask | 1 << bit : mask & ~(1 << bit);
        if (channel < 2) Tia.Audio.MuteMask = Set(Tia.Audio.MuteMask, channel, muted);
        else Pokey.MuteMask = Set(Pokey.MuteMask, channel - 2, muted);
    }

    void ISoundInspector.SetSoundHistory(bool on)
    {
        _soundHistory ??= new SoundHistory(6);
        _soundHistory.Set(on);
    }

    int ISoundInspector.SoundChannelHistory(int channel, Span<float> dest)
    {
        InspectGuard.Index(channel, Channels + 1);
        return _soundHistory?.Copy(channel, dest) ?? 0;
    }

    string ISoundInspector.SoundDescription()
    {
        var sb = new StringBuilder();
        var s = (ISoundInspector)this;
        for (int c = 0; c < Channels; c++) sb.Append(s.SoundChannelName(c)).Append(": ").Append(s.SoundChannelState(c)).Append("\r\n");
        if (!HasPokey) sb.Append("no POKEY on this cartridge\r\n");
        return sb.ToString();
    }
}
