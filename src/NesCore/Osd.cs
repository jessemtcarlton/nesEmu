using System.Text;
using System.Globalization;

namespace NesCore;

/// <summary>On-screen display items (TAS tools): desktop View > On-screen display and its hotkeys, Android menu > TAS tools.</summary>
[Flags]
public enum OsdItems { None = 0, FrameCounter = 1, LagCounter = 2, InputDisplay = 4, Rerecords = 8, MovieMode = 16 }

/// <summary>What the on-screen display shows (read without the emulation lock: values may be one frame apart).</summary>
public readonly record struct OsdInfo(int Frame, int Total, int LagCount, bool LagFrame, uint Rerecords, string Mode, uint Pads, int PadCount, bool HasMovie)
{
    /// <summary>Snapshot from the console and the movie session (frontends with a TAS editor build their own while it is open).</summary>
    public static OsdInfo From(Nes nes, MovieSession movies)
    {
        uint pads = 0;
        for (int i = 0; i < 4; i++) pads |= (uint)nes.Pads[i].Buttons << (i * 8);
        int padCount = nes.InputConfig.PlayerCount;
        var m = movies.Movie;
        if (movies.Active && m != null)
            return new OsdInfo(movies.Frame, m.Length, nes.LagCount, nes.LagFrame, m.Rerecords, movies.ModeText, pads, padCount, true);
        return new OsdInfo((int)nes.Ppu.FrameCount, -1, nes.LagCount, nes.LagFrame, 0, "", pads, padCount, false);
    }

    /// <summary>Snapshot for any core (the NES's own when it is one): its ports' buttons, the movie's frame and lag counts.
    /// <paramref name="frameCount"/>: the core's frames since power on, shown when no movie runs.</summary>
    public static OsdInfo From(Systems.IConsoleCore core, MovieSession movies, long frameCount)
    {
        ArgumentNullException.ThrowIfNull(core);
        ArgumentNullException.ThrowIfNull(movies);
        if (core is Nes nes) return From(nes, movies);
        int n = Math.Min(4, core.Input.Ports.Count);
        uint pads = 0;
        for (int i = 0; i < n; i++) pads |= (core.GetPortButtons(i) & 0xFF) << (i * 8);
        var m = movies.Movie;
        if (movies.Active && m != null)
            return new OsdInfo(movies.Frame, m.Length, m.LagFrameCount, core.LagFrame, m.Rerecords, movies.ModeText, pads, n, true);
        return new OsdInfo((int)frameCount, -1, 0, core.LagFrame, 0, "", pads, n, false);
    }
}

public enum OsdColor { White, Red, Green, Cyan }

/// <summary>One OSD text line; <see cref="Mono"/> = draw with a fixed-width font (counters, input display).</summary>
public readonly record struct OsdLine(string Text, OsdColor Color, bool Mono);

/// <summary>The OSD text, shared by the desktop HUD and the Android overlay so both show the same thing.</summary>
public static class Osd
{
    // bk2 order (BizHawk input display): Up Down Left Right Start Select B A
    static readonly (byte Bit, char Ch)[] PadChars =
    {
        (Controller.Up, 'U'), (Controller.Down, 'D'), (Controller.Left, 'L'), (Controller.Right, 'R'),
        (Controller.Start, 'S'), (Controller.Select, 's'), (Controller.B, 'B'), (Controller.A, 'A'),
    };

    /// <summary>Lines for the enabled <paramref name="items"/>, in display order (movie mode, frame, lag, rerecords, pads).</summary>
    public static List<OsdLine> Lines(OsdItems items, in OsdInfo o)
    {
        var lines = new List<OsdLine>(8);
        if (items == OsdItems.None) return lines;
        if ((items & OsdItems.MovieMode) != 0 && o.Mode.Length > 0)
            lines.Add(new(o.Mode, o.Mode.Contains("REC") ? OsdColor.Red : o.Mode.StartsWith("TAS", StringComparison.Ordinal) ? OsdColor.Cyan : OsdColor.Green, false));
        if ((items & OsdItems.FrameCounter) != 0) lines.Add(new(o.Total >= 0 ? $"{o.Frame}/{o.Total}" : o.Frame.ToString(CultureInfo.InvariantCulture), OsdColor.White, true));
        if ((items & OsdItems.LagCounter) != 0) lines.Add(new("Lag " + o.LagCount, o.LagFrame ? OsdColor.Red : OsdColor.White, true));
        if ((items & OsdItems.Rerecords) != 0 && o.HasMovie) lines.Add(new("Rerecords " + o.Rerecords, OsdColor.White, true));
        if ((items & OsdItems.InputDisplay) != 0)
        {
            var sb = new StringBuilder(12);
            for (int p = 0; p < o.PadCount; p++)
            {
                sb.Clear().Append('P').Append(p + 1).Append(' ');
                byte b = (byte)(o.Pads >> (p * 8));
                foreach (var (bit, ch) in PadChars) sb.Append((b & bit) != 0 ? ch : '.');
                lines.Add(new(sb.ToString(), OsdColor.White, true));
            }
        }
        return lines;
    }
}
