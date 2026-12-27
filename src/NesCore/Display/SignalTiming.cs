using NesCore.Systems;

namespace NesCore.Display;

/// <summary>
/// How a console's picture lines up with the TV's colour subcarrier, for the signal stage's RGB encoder (<see cref="RgbSignal"/>).
/// Every figure is in subcarrier cycles and comes from the console's own clocks: its dot clock against the colour clock and its
/// line length (master clocks per line). Where the figures are not known the documented default is a broadcast line: 227.5
/// cycles per NTSC line (the carrier turns half a cycle from line to line and from frame to frame), 283.75 per PAL line.
/// </summary>
/// <param name="ActiveCycles">Subcarrier cycles across the console's whole picture width (the front's 256 columns, whatever the
/// console's own width: a Mega Drive 320-pixel line and a 256-pixel one fill the same part of a TV line).</param>
/// <param name="LinePhase">The carrier's advance from one line to the next, in cycles, whole cycles left out (0 = the
/// artifacts stand still down the screen, as on the Mega Drive's 228-cycle lines).</param>
/// <param name="OddFramePhase">Extra phase of every odd frame (the NES's and the Super NES's short line; 0.5 for a 262.5-line
/// broadcast field).</param>
/// <param name="Pal">PAL: Y'UV with the V axis turned over on every other line, instead of NTSC's Y'IQ.</param>
public readonly record struct SignalTiming(double ActiveCycles, double LinePhase, double OddFramePhase, bool Pal)
{
    /// <summary>A broadcast NTSC line: 227.5 cycles (half a cycle per line and per frame), a picture 47.7 µs wide.</summary>
    public static readonly SignalTiming NtscDefault = new(170.67, 0.5, 0.5, false);
    /// <summary>A broadcast PAL line: 283.75 cycles, a picture 48 µs wide.</summary>
    public static readonly SignalTiming PalDefault = new(213.3, 0.75, 0, true);

    /// <summary>The carrier's phase at the start of line <paramref name="line"/> of frame <paramref name="frame"/>, 0..1 cycles.</summary>
    public double PhaseAt(long frame, int line)
    {
        double p = (frame & 1) * OddFramePhase + line * LinePhase;
        return p - Math.Floor(p);
    }

    /// <summary>
    /// The timing of <paramref name="system"/>'s video. <paramref name="frameRate"/> below 55 Hz is a PAL machine. The figures
    /// (cycles per line from the master clock's division, the dot clock against the colour clock):
    /// NES 341 dots of 2/3 cycle (227.33: a third of a cycle per line, the short odd frame); Super NES 1364 master clocks of 1/6
    /// cycle (the same); Mega Drive and Master System 3420 master clocks of 1/15 cycle (228 exactly: the artifacts stand still);
    /// MSX and Atari 8-bit 228 colour clocks a line; PC Engine 1365 master clocks of 1/6 (227.5) (unverified); the Commodores
    /// the broadcast default (unverified); every other system the broadcast default.
    /// </summary>
    public static SignalTiming For(ConsoleSystem system, double frameRate = 60)
    {
        bool pal = frameRate > 0 && frameRate < 55;
        return system switch
        {
            ConsoleSystem.Nes => pal ? new(213.33, 1.0 / 6, 0, true) : new(170.67, 1.0 / 3, 2.0 / 3, false),
            ConsoleSystem.SuperNes => pal ? new(213.33, 1.0 / 6, 0, true) : new(170.67, 1.0 / 3, 2.0 / 3, false),
            ConsoleSystem.MegaDrive or ConsoleSystem.Sega32X or ConsoleSystem.SegaCd or ConsoleSystem.MasterSystem or ConsoleSystem.Sg1000
                => pal ? new(213.33, 0, 0, true) : new(170.67, 0, 0, false),
            ConsoleSystem.Msx or ConsoleSystem.Msx2 or ConsoleSystem.Atari8Bit => pal ? PalDefault : new(170.67, 0, 0, false),
            ConsoleSystem.PcEngine or ConsoleSystem.SuperGrafx or ConsoleSystem.PcEngineCd => new(170.67, 0.5, 0.5, false),
            _ => pal ? PalDefault : NtscDefault,
        };
    }
}
