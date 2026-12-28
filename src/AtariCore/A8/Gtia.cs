namespace AtariCore;

/// <summary>
/// GTIA (C014805), the colour and player / missile chip of the 5200 and the 8-bit computers, from the Altirra Hardware
/// Reference Manual (chapter 6) and De Re Atari: nine colour registers; four players and four missiles with positions in colour
/// clocks, three widths, the graphics latches loaded by ANTIC's DMA (GRACTL, VDELAY) or by the CPU; the priority logic as the
/// manual's equations give it (PRIOR bits 0-3, the fifth player, multicolour players, the black of conflicting priorities);
/// hi-res playfields (PF2 with PF1's luminance); the three GTIA modes (16 luminances, 9 colours, 16 hues); the 60 collision
/// latches (HITCLR); the four triggers with their latch; CONSOL and the PAL register.
/// <para>A line is drawn colour clock by colour clock as far as the CPU has run (<see cref="RenderTo"/> before each register
/// write and at the end of the line), so mid-line colour and position changes land where they were made. Colour clock x is
/// shown at pixel 2 (x - <see cref="FirstClock"/>) of the picture.</para>
/// </summary>
public sealed partial class Gtia
{
    public const int FirstClock = 0x30, LastClock = 0xD0, Width = (LastClock - FirstClock) * 2;

    public readonly byte[] Hposp = new byte[4], Hposm = new byte[4], Sizep = new byte[4], Grafp = new byte[4];
    public byte Sizem, Grafm, Prior, Vdelay, Gractl, ConsolOut;
    /// <summary>COLPM0-3, COLPF0-3, COLBK.</summary>
    public readonly byte[] Colour = new byte[9];
    public readonly byte[] Mpf = new byte[4], Ppf = new byte[4], Mpl = new byte[4], Ppl = new byte[4];
    /// <summary>The trigger inputs (pressed) and their latches (GRACTL bit 2).</summary>
    public readonly bool[] Trigger = new bool[4], TriggerLatched = new bool[4];
    /// <summary>The console switches pressed (bit 0 Start, 1 Select, 2 Option).</summary>
    public byte ConsoleKeys;
    public bool Pal;
    /// <summary>The colour clock drawn up to on this line.</summary>
    public int RenderedClock;

    [NesCore.NonState] uint[] _video = [];
    [NesCore.NonState] uint[] _palette = AtariPalettes.Ntsc16;
    [NesCore.NonState] int _row = -1;
    [NesCore.NonState] Antic? _antic;
    [NesCore.NonState] bool _visible;

    const int Bak = 8;

    public void Attach(Antic antic, uint[] video)
    {
        _antic = antic;
        _video = video;
    }

    public void SetPalette(uint[] palette) => _palette = palette;

    public void PowerOn()
    {
        Array.Clear(Hposp); Array.Clear(Hposm); Array.Clear(Sizep); Array.Clear(Grafp);
        Sizem = Grafm = Prior = Vdelay = Gractl = ConsolOut = 0;
        Array.Clear(Colour);
        ClearCollisions();
        Array.Clear(Trigger); Array.Clear(TriggerLatched);
        ConsoleKeys = 0;
        RenderedClock = 0;
    }

    void ClearCollisions()
    {
        Array.Clear(Mpf); Array.Clear(Ppf); Array.Clear(Mpl); Array.Clear(Ppl);
    }

    public void Write(int reg, byte v)
    {
        reg &= 0x1F;
        switch (reg)
        {
            case < 4: Hposp[reg] = v; break;
            case < 8: Hposm[reg - 4] = v; break;
            case < 0x0C: Sizep[reg - 8] = (byte)(v & 3); break;
            case 0x0C: Sizem = v; break;
            case < 0x11: Grafp[reg - 0x0D] = v; break;
            case 0x11: Grafm = v; break;
            case < 0x1B: Colour[reg - 0x12] = (byte)(v & 0xFE); break;
            case 0x1B: Prior = v; break;
            case 0x1C: Vdelay = v; break;
            case 0x1D:
                Gractl = (byte)(v & 7);
                if ((v & 4) == 0) Array.Clear(TriggerLatched);
                break;
            case 0x1E: ClearCollisions(); break;
            default: ConsolOut = (byte)(v & 0x0F); break;
        }
    }

    public byte Read(int reg)
    {
        reg &= 0x1F;
        return reg switch
        {
            < 4 => Mpf[reg],
            < 8 => Ppf[reg - 4],
            < 0x0C => Mpl[reg - 8],
            < 0x10 => Ppl[reg - 0x0C],
            < 0x14 => (byte)(TriggerDown(reg - 0x10) ? 0 : 1),
            0x14 => (byte)(Pal ? 0x01 : 0x0F),
            0x1F => (byte)(~ConsoleKeys & ~ConsolOut & 0x0F),
            _ => 0x0F,
        };
    }

    bool TriggerDown(int i)
    {
        if (Trigger[i] && (Gractl & 4) != 0) TriggerLatched[i] = true;
        return Trigger[i] || TriggerLatched[i];
    }

    /// <summary>The start of a line: the players' and missiles' DMA bytes are latched (GRACTL, VDELAY on even lines).</summary>
    public void BeginLine(int line, int row)
    {
        if (_layers != null) LayerLine();
        RenderedClock = 0;
        _row = row;
        _visible = line >= Antic.FirstLine && line < Antic.VblankLine;
        var a = _antic!;
        bool odd = (line & 1) != 0;
        if ((Gractl & 2) != 0 && a.PlayerDma)
            for (int p = 0; p < 4; p++)
                if ((Vdelay & (0x10 << p)) == 0 || odd) Grafp[p] = a.PmData[p];
        if ((Gractl & 1) != 0 && a.MissileDma)
        {
            int g = Grafm;
            for (int m = 0; m < 4; m++)
                if ((Vdelay & (1 << m)) == 0 || odd) g = (g & ~(3 << 2 * m)) | (a.PmData[4] & (3 << 2 * m));
            Grafm = (byte)g;
        }
        for (int i = 0; i < 4; i++) if (Trigger[i] && (Gractl & 4) != 0) TriggerLatched[i] = true;
    }

    static int SizeOf(int code) => code == 1 ? 2 : code == 3 ? 4 : 1;

    /// <summary>Draws the line from <see cref="RenderedClock"/> up to colour clock <paramref name="to"/>.</summary>
    public void RenderTo(int to)
    {
        if (to > Antic.Clocks) to = Antic.Clocks;
        var a = _antic!;
        var pf = a.Pf;
        bool hires = a.Hires;
        int gmode = Prior >> 6;
        bool p5 = (Prior & 0x10) != 0, multi = (Prior & 0x20) != 0;
        int pri = Prior & 0x0F;
        bool view = _viewEdit;
        if (view && _view.OnTop >= 0) pri = _view.OnTop == 0 ? 4 : 1; // the layer switches: playfield or players in front (PRIOR 4 / 1)
        bool pri0 = (pri & 1) != 0, pri1 = (pri & 2) != 0, pri2 = (pri & 4) != 0, pri3 = (pri & 8) != 0;
        bool pri01 = pri0 | pri1, pri12 = pri1 | pri2, pri23 = pri2 | pri3, pri03 = pri0 | pri3;
        int rowBase = _row >= 0 ? _row * Width : -1;
        for (int x = RenderedClock; x < to; x++)
        {
            // players and missiles
            int pl = 0, ms = 0;
            for (int p = 0; p < 4; p++)
            {
                int w = SizeOf(Sizep[p]);
                int d = x - Hposp[p];
                if (d >= 0 && d < 8 * w && (Grafp[p] >> (7 - d / w) & 1) != 0) pl |= 1 << p;
                int wm = SizeOf(Sizem >> 2 * p & 3);
                int dm = x - Hposm[p];
                if (dm >= 0 && dm < 2 * wm && (Grafm >> (2 * p + 1 - dm / wm) & 1) != 0) ms |= 1 << p;
            }
            if (!_visible) { pl = ms = 0; }
            byte v = pf[x];
            bool f0 = false, f1 = false, f2 = false, f3 = false;
            int nib = -1;
            if (gmode != 0)
            {
                int x0 = gmode == 2 ? (x - 1) & ~1 : x & ~1;
                if (x0 >= 0 && x0 + 1 < Antic.Clocks)
                {
                    int b0 = Bits(pf[x0], hires), b1 = Bits(pf[x0 + 1], hires);
                    bool inPf = hires ? pf[x0] != 0 || pf[x0 + 1] != 0 : true;
                    if (inPf) nib = b0 << 2 | b1;
                }
                if (gmode == 2 && nib >= 0)
                {
                    if ((nib & 0xC) != 8 && nib >= 4) { int k = nib & 3; f0 = k == 0; f1 = k == 1; f2 = k == 2; f3 = k == 3; }
                }
            }
            else if (hires) f2 = v != 0;
            else { f0 = v == 1; f1 = v == 2; f2 = v == 3; f3 = v == 4; }

            // collisions (in the visible part of the screen)
            if (_visible && x >= 0x22 && x < 0xDE && (pl | ms) != 0)
            {
                int pfBits;
                if (gmode == 1 || gmode == 3) pfBits = 0;
                else if (gmode == 2) pfBits = (f0 ? 1 : 0) | (f1 ? 2 : 0) | (f2 ? 4 : 0) | (f3 ? 8 : 0);
                else if (hires) pfBits = (v & 3) != 0 && v != 0 ? 4 : 0;
                else pfBits = v is >= 1 and <= 4 ? 1 << (v - 1) : 0;
                for (int i = 0; i < 4; i++)
                {
                    if ((ms & 1 << i) != 0) { Mpf[i] |= (byte)pfBits; Mpl[i] |= (byte)pl; }
                    if ((pl & 1 << i) != 0) { Ppf[i] |= (byte)pfBits; Ppl[i] |= (byte)(pl & ~(1 << i)); }
                }
            }

            if (view) ViewBits(ref pl, ref ms, ref v, ref f0, ref f1, ref f2, ref f3, ref nib); // the layer switches (Gtia.View.cs)
            // priority (the manual's equations; missiles are their players' colour unless they are the fifth player)
            int pmAll = p5 ? pl : pl | ms;
            bool P0 = (pmAll & 1) != 0, P1 = (pmAll & 2) != 0, P2 = (pmAll & 4) != 0, P3 = (pmAll & 8) != 0;
            bool five = p5 && ms != 0;
            bool F3 = f3 || five;
            bool pf01 = f0 | f1, pf23 = f2 | F3, p01 = P0 | P1, p23 = P2 | P3;
            int lShown = -1;
            int colour;
            if (gmode is 1 or 3 && nib >= 0 && pmAll == 0 && !five)
            {
                int bk = Colour[Bak];
                colour = gmode == 1 ? bk | nib : nib == 0 ? bk & 0xF0 : (nib << 4) | bk;
            }
            else
            {
                bool sp0 = P0 && !(pf01 && pri23) && !(pri2 && pf23);
                bool sp1 = P1 && !(pf01 && pri23) && !(pri2 && pf23) && (!P0 || multi);
                bool sp2 = P2 && !p01 && !(pf23 && pri12) && !(pf01 && !pri0);
                bool sp3 = P3 && !p01 && !(pf23 && pri12) && !(pf01 && !pri0) && (!P2 || multi);
                bool sf3 = F3 && !(p23 && pri03) && !(p01 && !pri2);
                bool sf0 = f0 && !(p23 && pri0) && !(p01 && pri01) && !sf3;
                bool sf1 = f1 && !(p23 && pri0) && !(p01 && pri01) && !sf3;
                bool sf2 = f2 && !(p23 && pri03) && !(p01 && !pri2) && !sf3;
                bool sb = !p01 && !p23 && !pf01 && !pf23;
                if (pri == 0)
                {
                    sp0 = P0; sp1 = P1 && (!P0 || multi); sp2 = P2 && !p01 && !pf01; sp3 = P3 && !p01 && !pf01 && (!P2 || multi);
                    sf3 = F3 && !p01; sf0 = f0 && !sf3; sf1 = f1 && !sf3; sf2 = f2 && !p01 && !sf3;
                }
                colour = 0;
                if (sp0) colour |= Colour[0];
                if (sp1) colour |= Colour[1];
                if (sp2) colour |= Colour[2];
                if (sp3) colour |= Colour[3];
                if (sf0) colour |= Colour[4];
                if (sf1) colour |= Colour[5];
                if (sf2) colour |= Colour[6];
                if (sf3) colour |= Colour[7];
                if (gmode == 2 && nib >= 0 && pmAll == 0 && !five && !f0 && !f1 && !f2 && !f3)
                    colour = nib < 4 ? Colour[nib] : Colour[Bak];
                else if (sb) colour |= Colour[Bak];
                if (gmode is 1 or 3 && nib >= 0 && five) colour = Colour[7] | (gmode == 1 ? nib : nib << 4);
                if (_layers != null) lShown = (sp0 || sp1 || sp2 || sp3 ? 1 : 0) | (sf0 || sf1 || sf2 || sf3 ? 2 : 0);
            }
            if (_layers != null && rowBase >= 0 && x >= FirstClock && x < LastClock) LayerPixel(pl, ms, f0 || f1 || f2 || f3 || (gmode is 1 or 3 && nib > 0), lShown, p5);
            if (rowBase < 0 || x < FirstClock || x >= LastClock) continue;
            int o = rowBase + (x - FirstClock) * 2;
            if (hires && gmode == 0 && v != 0)
            {
                int lum = Colour[5] & 0x0F;
                int left = (v & 2) != 0 ? (colour & 0xF0) | lum : colour, right = (v & 1) != 0 ? (colour & 0xF0) | lum : colour;
                _video[o] = _palette[left];
                _video[o + 1] = _palette[right];
            }
            else
            {
                uint c = _palette[colour & 0xFF];
                _video[o] = c;
                _video[o + 1] = c;
            }
        }
        if (to > RenderedClock) RenderedClock = to;
    }

    static int Bits(byte v, bool hires) => hires ? v & 3 : v == 0 ? 0 : v - 1;
}
