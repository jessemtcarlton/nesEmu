using NesCore;

namespace AtariCore;

/// <summary>
/// The TIA (Television Interface Adaptor) of the 2600 and, for its sound alone, the 7800: one call of <see cref="Clock"/> per colour
/// clock (228 a line, 160 of them visible). Playfield, two players, two missiles and the ball are drawn from position counters
/// that the motion clock advances in the visible part of the line and HMOVE's extra pulses advance in the blanking, as the
/// hardware does (Andrew Towers' TIA hardware notes, the Stella Programmer's Guide): object positions come out of the timing of
/// RESPx / HMOVE writes, the late HBLANK of an HMOVE at the start of a line blanks 8 pixels, and objects moved in odd places of
/// the line move as the counters say. Collisions are latched per pixel; the input ports (paddle capacitors, fire buttons with
/// their latch) are here too. See docs/cleanroom/ATARI.md.
/// </summary>
public sealed partial class Tia
{
    public const int LineClocks = 228, HBlank = 68, Width = 160;
    /// <summary>Lines kept for one frame before the picture is cut out of them.</summary>
    public const int MaxLines = 320;

    // registers
    public byte Vsync, Vblank, Nusiz0, Nusiz1, Colup0, Colup1, Colupf, Colubk, Ctrlpf, Refp0, Refp1, Pf0, Pf1, Pf2;
    public byte Grp0New, Grp0Old, Grp1New, Grp1Old, Enam0, Enam1, EnablNew, EnablOld, Hmp0, Hmp1, Hmm0, Hmm1, Hmbl;
    public byte Vdelp0, Vdelp1, Vdelbl, Resmp0, Resmp1;
    /// <summary>The collision latches, bit n per pair (the C... constants below).</summary>
    public int Collisions;

    /// <summary>The colour clock within the line (0..227) and the line since the frame started.</summary>
    public int Hc, Line;
    /// <summary>The object position counters (0..159): player 0, player 1, missile 0, missile 1, ball.</summary>
    public int CntP0, CntP1, CntM0, CntM1, CntBl;
    /// <summary>A RESPx / RESMx happened since the counter last wrapped: the main copy is not drawn on that pass.</summary>
    public bool NoMainP0, NoMainP1, NoMainM0, NoMainM1;
    /// <summary>The main copy is being drawn on this pass of the counter.</summary>
    public bool MainP0, MainP1, MainM0, MainM1;
    /// <summary>HMOVE: the latch that makes the late HBLANK, the clock it was written and the pulses each object has left.</summary>
    public bool HmoveLatch, LateHblank, HmoveActive;
    public long HmoveStart;
    public int MoveP0, MoveP1, MoveM0, MoveM1, MoveBl;
    /// <summary>WSYNC was written: the CPU is held until the line ends.</summary>
    public bool WsyncHold;

    // input ports
    /// <summary>The paddle capacitors: dumped while VBLANK bit 7 is set; the colour clock their charge started.</summary>
    public long DumpReleased;
    /// <summary>Colour clocks since power on.</summary>
    public long Clocks;
    /// <summary>Clocks each paddle (INPT0..3) needs to charge; 0 = no paddle (reads high at once).</summary>
    public readonly int[] PaddleCharge = new int[4];
    /// <summary>Fire buttons (INPT4 / INPT5): pressed now, and latched low while VBLANK bit 6 is set.</summary>
    public bool Fire0, Fire1, Fire0Latched, Fire1Latched;
    /// <summary>Other inputs on INPT0..3 when no paddle is connected (keypad columns, booster grip): true = reads low.</summary>
    public readonly bool[] InptLow = new bool[4];

    /// <summary>A frame was finished (VSYNC started, or the line limit) since the flag was cleared.</summary>
    public bool FrameDone;
    /// <summary>Lines of the last finished frame, and the first and last line VBLANK was off in it.</summary>
    public int LastFrameLines, FirstVisible = -1, LastVisible = -1, CurFirstVisible = -1, CurLastVisible = -1;

    /// <summary>The colour index (0..255, NTSC/PAL hue-luminance byte) of every pixel of the frame being drawn.</summary>
    [NonState] public readonly byte[] Lines = new byte[MaxLines * Width];
    /// <summary>The finished frame, handed over when a frame ends.</summary>
    [NonState] public readonly byte[] Finished = new byte[MaxLines * Width];

    public readonly TiaAudio Audio = new();

    /// <summary>Collision bits as read back: register (0..7) and bit 7 / bit 6.</summary>
    public const int CM0P1 = 1, CM0P0 = 2, CM1P0 = 4, CM1P1 = 8, CP0PF = 16, CP0BL = 32, CP1PF = 64, CP1BL = 128, CM0PF = 256,
        CM0BL = 512, CM1PF = 1024, CM1BL = 2048, CBLPF = 4096, CP0P1 = 8192, CM0M1 = 16384;

    static readonly int[][] CopyStarts =
    [
        [0], [0, 16], [0, 32], [0, 16, 32], [0, 64], [0], [0, 32, 64], [0],
    ];

    public void PowerOn()
    {
        Vsync = Vblank = Nusiz0 = Nusiz1 = Colup0 = Colup1 = Colupf = Colubk = Ctrlpf = Refp0 = Refp1 = Pf0 = Pf1 = Pf2 = 0;
        Grp0New = Grp0Old = Grp1New = Grp1Old = Enam0 = Enam1 = EnablNew = EnablOld = Hmp0 = Hmp1 = Hmm0 = Hmm1 = Hmbl = 0;
        Vdelp0 = Vdelp1 = Vdelbl = Resmp0 = Resmp1 = 0;
        Collisions = 0;
        Hc = Line = 0;
        CntP0 = CntP1 = CntM0 = CntM1 = CntBl = 0;
        NoMainP0 = NoMainP1 = NoMainM0 = NoMainM1 = false;
        MainP0 = MainP1 = MainM0 = MainM1 = true;
        HmoveLatch = LateHblank = HmoveActive = false;
        HmoveStart = 0;
        MoveP0 = MoveP1 = MoveM0 = MoveM1 = MoveBl = 0;
        WsyncHold = false;
        DumpReleased = 0;
        Clocks = 0;
        Fire0 = Fire1 = Fire0Latched = Fire1Latched = false;
        Array.Clear(PaddleCharge);
        Array.Clear(InptLow);
        FrameDone = false;
        LastFrameLines = 262;
        FirstVisible = LastVisible = CurFirstVisible = CurLastVisible = -1;
        Array.Clear(Lines);
        Audio.PowerOn();
    }

    // ---------------------------------------------------------------- the clock

    /// <summary>One colour clock.</summary>
    public void Clock()
    {
        int hc = Hc;
        // the HMOVE latch is cleared at the start of each line: an HMOVE at the end of the previous line (cycle 73-74) moves
        // the objects without the bar, one at the start of this line blanks its first 8 pixels
        if (hc == 0) HmoveLatch = false;
        if (hc == HBlank) LateHblank = HmoveLatch;
        bool blank = hc < HBlank || (LateHblank && hc < HBlank + 8);

        // HMOVE: one extra motion pulse every 4 clocks for each object that still has some
        if (HmoveActive)
        {
            long t = Clocks - HmoveStart;
            if (t >= 0 && (t & 3) == 0)
            {
                if (t >> 2 >= 16) HmoveActive = false;
                else ExtraPulses();
            }
        }

        if (!blank)
        {
            DrawPixel(hc - HBlank);
            TickP0(); TickP1(); TickM0(); TickM1(); TickBl();
        }
        else if (hc >= HBlank)
        {
            // the HMOVE bar: blank, and no collisions
            int row = Line;
            if (row < MaxLines) { Lines[row * Width + hc - HBlank] = 0; if (_objLines != null) _objLines[row * Width + hc - HBlank] = 0; }
        }

        if (hc == 9 || hc == 9 + LineClocks / 2) Audio.Clock();

        Clocks++;
        if (++Hc == LineClocks)
        {
            Hc = 0;
            WsyncHold = false;
            if ((Vblank & 2) == 0 && Line < MaxLines)
            {
                if (CurFirstVisible < 0) CurFirstVisible = Line;
                CurLastVisible = Line;
            }
            if (++Line >= MaxLines + 80) EndFrame();       // no VSYNC: cut the frame anyway
        }
    }

    /// <summary>One step of HMOVE's pulse counter (in the visible part of the line the extra pulse adds to the motion clock).</summary>
    void ExtraPulses()
    {
        if (MoveP0 > 0) { MoveP0--; TickP0(); }
        if (MoveP1 > 0) { MoveP1--; TickP1(); }
        if (MoveM0 > 0) { MoveM0--; TickM0(); }
        if (MoveM1 > 0) { MoveM1--; TickM1(); }
        if (MoveBl > 0) { MoveBl--; TickBl(); }
    }

    void TickP0()
    {
        if (++CntP0 == Width) { CntP0 = 0; MainP0 = !NoMainP0; NoMainP0 = false; }
        if (Resmp0 != 0) CntM0 = MissileLock(CntP0, Nusiz0);
    }

    void TickP1()
    {
        if (++CntP1 == Width) { CntP1 = 0; MainP1 = !NoMainP1; NoMainP1 = false; }
        if (Resmp1 != 0) CntM1 = MissileLock(CntP1, Nusiz1);
    }

    void TickM0()
    {
        if (Resmp0 != 0) return;
        if (++CntM0 == Width) { CntM0 = 0; MainM0 = !NoMainM0; NoMainM0 = false; }
    }

    void TickM1()
    {
        if (Resmp1 != 0) return;
        if (++CntM1 == Width) { CntM1 = 0; MainM1 = !NoMainM1; NoMainM1 = false; }
    }

    void TickBl()
    {
        if (++CntBl == Width) CntBl = 0;
    }

    /// <summary>RESMPx: the missile sits at the middle of its player (3, 6 or 10 pixels in for the three widths).</summary>
    static int MissileLock(int playerCount, byte nusiz)
    {
        int n = nusiz & 7;
        int off = n == 5 ? 7 : n == 7 ? 11 : 3;
        int c = playerCount - off;
        return c < 0 ? c + Width : c;
    }

    // ---------------------------------------------------------------- pixels

    static bool PlayerBit(int cnt, byte nusiz, byte grp, bool reflect, bool main)
    {
        int n = nusiz & 7;
        int w = n == 5 ? 2 : n == 7 ? 4 : 1;
        int delay = w > 1 ? 1 : 0;
        foreach (int s in CopyStarts[n])
        {
            if (s == 0 && !main) continue;
            int d = cnt - s - delay;
            if (d < 0 || d >= 8 * w) continue;
            int bit = d / w;
            return (grp >> (reflect ? bit : 7 - bit) & 1) != 0;
        }
        return false;
    }

    static bool MissileBit(int cnt, byte nusiz, bool main)
    {
        int n = nusiz & 7;
        int w = 1 << (nusiz >> 4 & 3);
        foreach (int s in CopyStarts[n])
        {
            if (s == 0 && !main) continue;
            int d = cnt - s;
            if (d >= 0 && d < w) return true;
        }
        return false;
    }

    bool PlayfieldBit(int x)
    {
        int q = (x < 80 ? x : x - 80) >> 2;
        if (x >= 80 && (Ctrlpf & 1) != 0) q = 19 - q;
        return q < 4 ? (Pf0 >> (4 + q) & 1) != 0 : q < 12 ? (Pf1 >> (11 - q) & 1) != 0 : (Pf2 >> (q - 12) & 1) != 0;
    }

    void DrawPixel(int x)
    {
        bool p0 = PlayerBit(CntP0, Nusiz0, Vdelp0 != 0 ? Grp0Old : Grp0New, (Refp0 & 8) != 0, MainP0);
        bool p1 = PlayerBit(CntP1, Nusiz1, Vdelp1 != 0 ? Grp1Old : Grp1New, (Refp1 & 8) != 0, MainP1);
        bool m0 = (Enam0 & 2) != 0 && Resmp0 == 0 && MissileBit(CntM0, Nusiz0, MainM0);
        bool m1 = (Enam1 & 2) != 0 && Resmp1 == 0 && MissileBit(CntM1, Nusiz1, MainM1);
        bool bl = ((Vdelbl != 0 ? EnablOld : EnablNew) & 2) != 0 && CntBl < 1 << (Ctrlpf >> 4 & 3);
        bool pf = PlayfieldBit(x);

        if (p0 | p1 | m0 | m1 | bl)
        {
            int c = 0;
            if (m0) c |= (p1 ? CM0P1 : 0) | (p0 ? CM0P0 : 0) | (pf ? CM0PF : 0) | (bl ? CM0BL : 0) | (m1 ? CM0M1 : 0);
            if (m1) c |= (p0 ? CM1P0 : 0) | (p1 ? CM1P1 : 0) | (pf ? CM1PF : 0) | (bl ? CM1BL : 0);
            if (p0) c |= (pf ? CP0PF : 0) | (bl ? CP0BL : 0) | (p1 ? CP0P1 : 0);
            if (p1) c |= (pf ? CP1PF : 0) | (bl ? CP1BL : 0);
            if (bl && pf) c |= CBLPF;
            Collisions |= c;
        }

        int row = Line;
        if (row >= MaxLines) return;
        byte colour;
        if ((Vblank & 2) != 0) colour = 0;
        else if (_viewEdit) colour = ViewColour(x, p0, p1, m0, m1, bl, pf); // the layer switches (Tia.View.cs): picture only
        else
        {
            // score mode colours the playfield with the player colour of its half (not when the playfield has priority)
            bool priority = (Ctrlpf & 4) != 0;
            byte pfColour = (Ctrlpf & 2) != 0 && !priority ? (x < 80 ? Colup0 : Colup1) : Colupf;
            if (priority)
                colour = pf ? pfColour : bl ? Colupf : p0 || m0 ? Colup0 : p1 || m1 ? Colup1 : Colubk;
            else
                colour = p0 || m0 ? Colup0 : p1 || m1 ? Colup1 : pf ? pfColour : bl ? Colupf : Colubk;
        }
        Lines[row * Width + x] = colour;
        if (_objLines != null) _objLines[row * Width + x] = (Vblank & 2) != 0 ? 0 : ObjectWord(p0, p1, m0, m1, bl, pf); // the viewers (Tia.Inspect.cs)
    }

    // ---------------------------------------------------------------- frames

    void EndFrame()
    {
        int lines = Math.Min(Line, MaxLines);
        Buffer.BlockCopy(Lines, 0, Finished, 0, lines * Width);
        if (lines < MaxLines) Array.Clear(Finished, lines * Width, (MaxLines - lines) * Width);
        if (_objLines != null) FinishObjects(lines);
        LastFrameLines = Line;
        FirstVisible = CurFirstVisible;
        LastVisible = CurLastVisible;
        CurFirstVisible = CurLastVisible = -1;
        Line = 0;
        FrameDone = true;
    }
}
