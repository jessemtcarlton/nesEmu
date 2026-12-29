using System.Globalization;
using System.Text;
using NesCore;
using NesCore.Inspect;

namespace AtariCore;

/// <summary>
/// The 5200 and the 8-bit computers as the debug viewers see them (<see cref="NesCore.Inspect"/>). The playfield layer is ANTIC's
/// display list run once more on copies of ANTIC and GTIA (Antic.Inspect.cs, Gtia.Inspect.cs) with no players or missiles. From the
/// first time it is asked for, the machine notes at each line's start the colour registers, PRIOR, CHBASE, CHACTL and HSCROL
/// (<see cref="_lineRegs"/>, one check of a field a line before that), and the copies take them line by line, so a display list
/// interrupt's changes are repeated; a change in the middle of a line shows from the next line. The character
/// set is CHBASE's; the four players and four missiles are drawn down the whole screen from their DMA memory (or from their
/// graphics registers without DMA); the 256 GTIA colours and the nine colour registers; POKEY's four channels with a debug mute.
/// Reads only: the copies have their own memory reader (PeekBus), the real chips are not touched. The members are public rather than
/// explicit because the class is the base of two machines (CA1033).
/// </summary>
public abstract partial class AnticMachine : ISpriteInspector, ITileInspector, ILayerInspector, IPaletteInspector, ISoundInspector
{
    const int PaletteRows = 16, RegisterPalette = 16;

    [NonState] readonly SoundHistory _soundHistory = new(4);
    [NonState] Antic? _shadowAntic;
    [NonState] Gtia? _shadowGtia;
    [NonState] uint[]? _shadowVideo;

    /// <summary>Per line, the registers at its start (<see cref="LineRegBytes"/> each), and whether the line was noted; null until a
    /// viewer asks for the playfield.</summary>
    [NonState] byte[]? _lineRegs;
    [NonState] bool[]? _lineNoted;
    const int LineRegBytes = 13;

    /// <summary>Notes the registers of the line that starts now (EndLine, when <see cref="_lineRegs"/> is set).</summary>
    void NoteLineRegisters()
    {
        if (Line >= _lineNoted!.Length) return;
        int o = Line * LineRegBytes;
        Gtia.Colour.CopyTo(_lineRegs!, o);
        _lineRegs![o + 9] = Gtia.Prior;
        _lineRegs[o + 10] = Antic.Chbase;
        _lineRegs[o + 11] = Antic.Chactl;
        _lineRegs[o + 12] = Antic.Hscrol;
        _lineNoted[Line] = true;
    }

    void RecordSoundHistory(float output)
    {
        for (int c = 0; c < 4; c++) _soundHistory.Put(c, Pokey.ChannelLevel(c) / 15f);
        _soundHistory.Put(4, Math.Clamp(output * 2 - 1, -1f, 1f));
        _soundHistory.Next();
    }

    double MachineClock => Pal ? 1773447.0 : 1789773.0;

    // ---------------------------------------------------------------- the playfield

    /// <summary>The playfield as ANTIC and GTIA draw it now without players and missiles, 320 x 240 (lines 8-247).</summary>
    uint[] InspectPlayfield()
    {
        if (_shadowAntic == null)
        {
            _shadowAntic = new Antic();
            _shadowAntic.Attach(a => PeekBus(a & 0xFFFF));
            _shadowGtia = new Gtia();
            _shadowVideo = new uint[Gtia.Width * PictureHeight];
            _shadowGtia.Attach(_shadowAntic, _shadowVideo);
        }
        var antic = _shadowAntic;
        var gtia = _shadowGtia!;
        antic.CopyFrom(Antic);
        antic.Dmactl &= 0x23; // the display list and playfield DMA; no player or missile DMA
        gtia.CopyPlayfieldFrom(Gtia);
        if (_lineRegs == null) { _lineRegs = new byte[Lines * LineRegBytes]; _lineNoted = new bool[Lines]; }
        for (int line = Antic.FirstLine; line < Antic.VblankLine; line++)
        {
            if (_lineNoted![line])
            {
                int o = line * LineRegBytes;
                Array.Copy(_lineRegs, o, gtia.Colour, 0, 9);
                gtia.Prior = _lineRegs[o + 9];
                antic.Chbase = _lineRegs[o + 10];
                antic.Chactl = _lineRegs[o + 11];
                antic.Hscrol = _lineRegs[o + 12];
            }
            antic.BeginLine(line, []);
            gtia.BeginLine(line, line - Antic.FirstLine);
            gtia.RenderTo(Antic.Clocks);
        }
        return _shadowVideo!;
    }

    static string ModeName(int mode) => mode switch
    {
        2 => "2 (text)", 3 => "3 (text, descenders)", 4 => "4 (4-colour text)", 5 => "5 (tall 4-colour text)", 6 => "6 (wide text)",
        7 => "7 (tall wide text)", _ => $"{mode:X} (map)",
    };

    /// <summary>The display list's mode lines and LMS / DLI counts, read without running it.</summary>
    string DisplayListSummary()
    {
        int at = Antic.Dlist, lines = 0, dli = 0;
        var modes = new SortedSet<int>();
        for (int i = 0; i < 240 && lines < 240; i++)
        {
            int ir = PeekBus(at);
            at = (at & 0xFC00) | ((at + 1) & 0x3FF);
            int mode = ir & 15;
            if ((ir & 0x80) != 0) dli++;
            if (mode == 1) break;
            if (mode == 0) { lines += ((ir >> 4) & 7) + 1; continue; }
            if ((ir & 0x40) != 0) at = (at & 0xFC00) | ((at + 2) & 0x3FF);
            modes.Add(mode);
            lines += mode switch { 2 or 4 or 6 or 8 => 8, 3 => 10, 5 or 7 => 16, 9 or 0xA => 4, 0xB or 0xD => 2, _ => 1 };
        }
        return string.Create(CultureInfo.InvariantCulture,
            $"display list ${Antic.Dlist:X4}  modes {string.Join(", ", modes.Select(ModeName))}{(dli > 0 ? $"  {dli} DLIs (their changes are not shown)" : "")}");
    }

    /// <inheritdoc/>
    public int LayerCount => 1;

    /// <inheritdoc/>
    public void GetLayer(int layer, out LayerInfo info)
    {
        InspectGuard.Index(layer, 1);
        int width = Antic.Dmactl & 3;
        info = new LayerInfo
        {
            Name = "Playfield", MapWidth = Gtia.Width, MapHeight = PictureHeight, ViewWidth = Gtia.Width, ViewHeight = PictureHeight,
            Enabled = (Antic.Dmactl & 0x20) != 0 && width != 0,
            Note = string.Create(CultureInfo.InvariantCulture,
                $"{DisplayListSummary()}  {(width switch { 1 => "narrow", 2 => "normal", 3 => "wide", _ => "no" })} playfield  CHBASE ${Antic.Chbase:X2}  scroll {Antic.Hscrol},{Antic.Vscrol}  PRIOR ${Gtia.Prior:X2}"),
        };
    }

    /// <inheritdoc/>
    public void RenderLayer(int layer, Span<uint> dest)
    {
        InspectGuard.Index(layer, 1);
        InspectPlayfield().AsSpan().CopyTo(dest);
    }

    /// <inheritdoc/>
    public string DescribeMapPosition(int layer, int x, int y)
    {
        InspectGuard.Index(layer, 1);
        if ((uint)x >= Gtia.Width || (uint)y >= PictureHeight) return "";
        return string.Create(CultureInfo.InvariantCulture, $"line {y + Antic.FirstLine}  colour clock ${x / 2 + Gtia.FirstClock:X2}");
    }

    // ---------------------------------------------------------------- characters

    /// <inheritdoc/>
    public int TileSheetCount => 2;

    /// <inheritdoc/>
    public void GetTileSheet(int sheet, out TileSheetInfo info)
    {
        InspectGuard.Index(sheet, 2);
        int at = (Antic.Chbase & 0xFC) << 8;
        info = new TileSheetInfo
        {
            Name = sheet == 0
                ? string.Create(CultureInfo.InvariantCulture, $"Characters at ${at:X4} (modes 2, 3, 6, 7)")
                : string.Create(CultureInfo.InvariantCulture, $"Characters at ${at:X4} as 4 colours (modes 4, 5)"),
            Columns = 16, Rows = 8, BitsPerPixel = sheet == 0 ? 1 : 2, BaseAddress = at, BytesPerTile = 8,
        };
    }

    /// <inheritdoc/>
    public void RenderTileSheet(int sheet, int palette, Span<uint> dest)
    {
        InspectGuard.Index(sheet, 2);
        InspectGuard.Index(palette, PaletteRows + 1);
        int at = (Antic.Chbase & 0xFC) << 8;
        var pal = Gtia.PaletteTable;
        uint bk = pal[Gtia.Colour[8]], pf0 = pal[Gtia.Colour[4]], pf1 = pal[Gtia.Colour[5]], pf2 = pal[Gtia.Colour[6]];
        for (int t = 0; t < 128; t++)
            for (int r = 0; r < 8; r++)
            {
                byte p = PeekBus((at + t * 8 + r) & 0xFFFF);
                int o = ((t >> 4) * 8 + r) * 128 + (t & 15) * 8;
                for (int c = 0; c < 8; c++)
                    dest[o + c] = sheet == 0
                        ? (p & (0x80 >> c)) != 0 ? 0xFFFFFFFFu : 0xFF000000u
                        : ((p >> (6 - (c & 6))) & 3) switch { 0 => bk, 1 => pf0, 2 => pf1, _ => pf2 };
            }
    }

    // ---------------------------------------------------------------- players and missiles

    static int SizeOf(int code) => code == 1 ? 2 : code == 3 ? 4 : 1;

    bool PmDma(bool player) => player ? (Antic.Dmactl & 0x08) != 0 && (Gtia.Gractl & 2) != 0 : (Antic.Dmactl & 0x0C) != 0 && (Gtia.Gractl & 1) != 0;

    /// <summary>The graphics byte player <paramref name="p"/> (4: the missiles) shows on line <paramref name="line"/>.</summary>
    byte PmByte(int p, int line)
    {
        if (!PmDma(p < 4)) return p < 4 ? Gtia.Grafp[p] : Gtia.Grafm;
        bool one = (Antic.Dmactl & 0x10) != 0;
        int baseAddr = one ? (Antic.Pmbase & 0xF8) << 8 : (Antic.Pmbase & 0xFC) << 8;
        int y = one ? line : line >> 1;
        int off = p < 4 ? (one ? 0x400 + p * 0x100 : 0x200 + p * 0x80) : one ? 0x300 : 0x180;
        return PeekBus((baseAddr + off + y) & 0xFFFF);
    }

    /// <inheritdoc/>
    public int SpriteCount => 8;

    /// <inheritdoc/>
    public void GetSprite(int index, out SpriteInfo info)
    {
        InspectGuard.Index(index, 8);
        bool player = index < 4;
        int n = index & 3;
        int pos = player ? Gtia.Hposp[n] : Gtia.Hposm[n];
        int w = player ? SizeOf(Gtia.Sizep[n]) : SizeOf(Gtia.Sizem >> 2 * n & 3);
        bool fifth = !player && (Gtia.Prior & 0x10) != 0;
        int colour = fifth ? Gtia.Colour[7] : Gtia.Colour[n];
        info = new SpriteInfo
        {
            RawX = pos, RawY = 0, X = (pos - Gtia.FirstClock) * 2, Y = 0, Width = (player ? 8 : 2) * w * 2, Height = PictureHeight,
            Tile = -1, Palette = RegisterPalette,
            Note = string.Create(CultureInfo.InvariantCulture,
                $"colour ${colour:X2}{(fifth ? " (fifth player: COLPF3)" : "")}, {(w == 1 ? "normal" : w == 2 ? "double" : "quadruple")} width, {(PmDma(player) ? (Antic.Dmactl & 0x10) != 0 ? "DMA, one-line" : "DMA, two-line" : "graphics register")}"),
        };
    }

    /// <inheritdoc/>
    public void RenderSprite(int index, Span<uint> dest)
    {
        InspectGuard.Index(index, 8);
        ((ISpriteInspector)this).GetSprite(index, out var s);
        bool player = index < 4;
        int n = index & 3, w = s.Width / ((player ? 8 : 2) * 2);
        bool fifth = !player && (Gtia.Prior & 0x10) != 0;
        uint colour = Gtia.PaletteTable[fifth ? Gtia.Colour[7] : Gtia.Colour[n]];
        for (int r = 0; r < s.Height; r++)
        {
            int g = PmByte(player ? n : 4, r + Antic.FirstLine);
            for (int px = 0; px < s.Width; px++)
            {
                int d = (px >> 1) / w;
                bool on = player ? (g >> (7 - d) & 1) != 0 : (g >> (2 * n + 1 - d) & 1) != 0;
                dest[r * s.Width + px] = on ? colour : 0;
            }
        }
    }

    // ---------------------------------------------------------------- colours

    /// <inheritdoc/>
    public int PaletteCount => PaletteRows + 1;

    /// <inheritdoc/>
    public int ColorsPerPalette => 16;

    /// <inheritdoc/>
    public string PaletteName(int palette)
    {
        InspectGuard.Index(palette, PaletteRows + 1);
        return palette == RegisterPalette ? "Colour registers (COLPM0-3, COLPF0-3, COLBK)" : string.Create(CultureInfo.InvariantCulture, $"Hue {palette:X}");
    }

    /// <inheritdoc/>
    public uint PaletteColor(int palette, int index)
    {
        InspectGuard.Index(palette, PaletteRows + 1);
        InspectGuard.Index(index, 16);
        if (palette != RegisterPalette) return Gtia.PaletteTable[palette * 16 + index];
        return index < 9 ? Gtia.PaletteTable[Gtia.Colour[index]] : 0xFF000000u;
    }

    /// <inheritdoc/>
    public int PaletteRawValue(int palette, int index)
    {
        InspectGuard.Index(palette, PaletteRows + 1);
        InspectGuard.Index(index, 16);
        return palette != RegisterPalette ? palette * 16 + index : index < 9 ? Gtia.Colour[index] : 0;
    }

    // ---------------------------------------------------------------- POKEY

    /// <inheritdoc/>
    public int SoundChannelCount => 4;

    /// <inheritdoc/>
    public int SoundChannelMaxLevel(int channel)
    {
        InspectGuard.Index(channel, 4);
        return 15;
    }

    /// <inheritdoc/>
    public string SoundChannelName(int channel)
    {
        InspectGuard.Index(channel, 4);
        return $"POKEY {channel + 1}";
    }

    /// <inheritdoc/>
    public string SoundChannelState(int channel)
    {
        InspectGuard.Index(channel, 4);
        return Pokey.ChannelState(channel, MachineClock);
    }

    /// <inheritdoc/>
    public int SoundChannelLevel(int channel)
    {
        InspectGuard.Index(channel, 4);
        return Pokey.ChannelLevel(channel);
    }

    /// <inheritdoc/>
    public bool SoundChannelMuted(int channel)
    {
        InspectGuard.Index(channel, 4);
        return (Pokey.MuteMask >> channel & 1) != 0;
    }

    /// <inheritdoc/>
    public void SetSoundChannelMuted(int channel, bool muted)
    {
        InspectGuard.Index(channel, 4);
        Pokey.MuteMask = muted ? Pokey.MuteMask | 1 << channel : Pokey.MuteMask & ~(1 << channel);
    }

    /// <inheritdoc/>
    public void SetSoundHistory(bool on) => _soundHistory.Set(on);

    /// <inheritdoc/>
    public int SoundChannelHistory(int channel, Span<float> dest)
    {
        InspectGuard.Index(channel, 5);
        return _soundHistory.Copy(channel, dest);
    }

    /// <inheritdoc/>
    public string SoundDescription()
    {
        var sb = new StringBuilder();
        var snd = (ISoundInspector)this;
        for (int c = 0; c < 4; c++) sb.Append(snd.SoundChannelName(c)).Append(": ").Append(snd.SoundChannelState(c)).Append("\r\n");
        sb.Append(string.Create(CultureInfo.InvariantCulture, $"AUDCTL ${Pokey.Audctl:X2}{((Pokey.Audctl & 1) != 0 ? ", 15 kHz base" : ", 64 kHz base")}\r\n"));
        return sb.ToString();
    }
}
