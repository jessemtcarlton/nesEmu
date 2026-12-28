using System.Globalization;

namespace MusicCore.Studio;

/// <summary>
/// One cell of a pattern: a note (0 none, 1-96 C-0 to B-7, <see cref="Off"/> to release), an instrument (-1 none), a volume (-1
/// none, 0-15) and an effect letter with its parameter. Written "C-4 01 F A04" (empty parts as dots).
/// <para>Effects: 0xy arpeggio (x and y semitones up, cycling per tick), 1xx slide up and 2xx slide down (xx/16 semitones a tick),
/// 4xy vibrato (speed x, depth y/16 semitones), Axy volume slide (x up or y down a tick, in 1/16 steps), Bxx jump to order xx,
/// Dxx break to the next order at row xx, Fxx speed (ticks a row).</para>
/// </summary>
public record struct Cell(byte Note, short Instrument = -1, sbyte Volume = -1, char Effect = '\0', byte Param = 0)
{
    /// <summary>The note value that releases the note playing.</summary>
    public const byte Off = 97;
    /// <summary>An empty cell.</summary>
    public static Cell Empty => new(0);
    /// <summary>True when the cell holds nothing.</summary>
    public readonly bool IsEmpty => Note == 0 && Instrument < 0 && Volume < 0 && Effect == '\0';

    static readonly string[] Names = ["C-", "C#", "D-", "D#", "E-", "F-", "F#", "G-", "G#", "A-", "A#", "B-"];
    const string Effects = "0124ABDF";

    /// <summary>The MIDI key of note <paramref name="note"/> (1 = C-0 = key 12; A-4 = key 69).</summary>
    public static int MidiKey(int note) => note + 11;
    /// <summary>The note of MIDI key <paramref name="key"/>, clamped to C-0 .. B-7.</summary>
    public static byte NoteOfKey(int key) => (byte)Math.Clamp(key - 11, 1, 96);
    /// <summary>A note's pitch in Hz (equal temperament, A-4 = 440 Hz).</summary>
    public static double Hz(double note) => 440.0 * Math.Pow(2, (note - 58) / 12.0);

    /// <summary>"C-4", "===" (off), "---" (none).</summary>
    public static string NoteText(int note) => note switch
    {
        0 => "---",
        Off => "===",
        >= 1 and <= 96 => Names[(note - 1) % 12] + ((note - 1) / 12).ToString(CultureInfo.InvariantCulture),
        _ => "???",
    };

    /// <summary>The cell as text.</summary>
    public override readonly string ToString() =>
        NoteText(Note) + " " + (Instrument >= 0 ? Instrument.ToString("X2", CultureInfo.InvariantCulture) : "..") + " "
        + (Volume >= 0 ? Volume.ToString("X", CultureInfo.InvariantCulture) : ".") + " "
        + (Effect != '\0' ? Effect + Param.ToString("X2", CultureInfo.InvariantCulture) : "...");

    /// <summary>Reads a cell's text (the form <see cref="ToString"/> gives; parts may be left out from the right). Throws
    /// <see cref="FormatException"/> with what was wrong.</summary>
    public static Cell Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var c = Empty;
        if (parts.Length > 0) c.Note = ParseNote(parts[0]);
        if (parts.Length > 1 && !parts[1].All(ch => ch == '.'))
        {
            if (!int.TryParse(parts[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int i) || i >= Song.MaxInstruments) throw new FormatException($"Instrument '{parts[1]}' is not 00-FF.");
            c.Instrument = (short)i;
        }
        if (parts.Length > 2 && !parts[2].All(ch => ch == '.'))
        {
            if (!int.TryParse(parts[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v) || v > 15) throw new FormatException($"Volume '{parts[2]}' is not 0-F.");
            c.Volume = (sbyte)v;
        }
        if (parts.Length > 3 && !parts[3].All(ch => ch == '.'))
        {
            string e = parts[3].ToUpperInvariant();
            if (e.Length != 3 || !Effects.Contains(e[0], StringComparison.Ordinal) || !byte.TryParse(e.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte p))
                throw new FormatException($"Effect '{parts[3]}' is not one of 0xy 1xx 2xx 4xy Axy Bxx Dxx Fxx.");
            c.Effect = e[0]; c.Param = p;
        }
        if (parts.Length > 4) throw new FormatException("A cell has at most four parts: note, instrument, volume, effect.");
        return c;
    }

    /// <summary>Reads a note: "C-4", "C#4", "===" / "OFF" (off), "---" / "..." (none).</summary>
    public static byte ParseNote(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        s = s.ToUpperInvariant();
        if (s is "---" or "..." or "-" or ".") return 0;
        if (s is "===" or "OFF" or "^^^") return Off;
        if (s.Length == 3)
        {
            int n = Array.IndexOf(Names, s[..2]);
            if (n < 0 && s[1] == '-') n = Array.IndexOf(Names, s[0] + "-");
            if (n >= 0 && s[2] is >= '0' and <= '7') return (byte)(1 + n + 12 * (s[2] - '0'));
        }
        throw new FormatException($"Note '{s}' is not C-0 to B-7, === or ---.");
    }
}
