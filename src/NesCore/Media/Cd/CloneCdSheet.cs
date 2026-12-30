using System.Globalization;
using System.Text;

namespace NesCore.Media;

/// <summary>
/// A CloneCD control file (.ccd) read as a cue sheet for its image (.img, the same name beside it): the [TRACK n] sections give
/// each track's MODE (0 audio, 1 mode 1, 2 mode 2) and INDEX 0 / INDEX 1 (sector numbers in the image, which starts at the
/// first track's INDEX 01); the [Entry n] records of points 01h-63h give a track's start when its section has no INDEX 1, and
/// their Control nibble the pre-emphasis and copy flags. Every sector in the image is 2352 bytes. The .sub file (raw subchannel
/// data) is not read: the subchannel Q is made from the layout, as for a cue sheet. Format as publicly described (the CloneCD
/// control file's sections and keys).
/// </summary>
public static class CloneCdSheet
{
    /// <summary>The image file a control file reads (its name with .img).</summary>
    public static string ImageName(string ccdName) => Path.ChangeExtension(Path.GetFileName(ccdName), ".img");

    /// <summary>Reads a control file's text as a cue sheet over <paramref name="imageName"/>. Throws
    /// <see cref="InvalidDataException"/> when it names no tracks.</summary>
    public static CueSheet Parse(string text, string imageName)
    {
        ArgumentNullException.ThrowIfNull(text);
        var modes = new SortedDictionary<int, int>();
        var index1 = new Dictionary<int, int>();
        var index0 = new Dictionary<int, int>();
        var entryStart = new Dictionary<int, int>();
        var entryControl = new Dictionary<int, int>();
        int section = 0, track = 0, point = -1, plba = int.MinValue, control = 0;
        void EndEntry()
        {
            if (section == 1 && point is >= 1 and <= 99)
            {
                if (plba != int.MinValue) entryStart[point] = plba;
                entryControl[point] = control;
            }
            point = -1; plba = int.MinValue; control = 0;
        }
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            if (line[0] == '[')
            {
                EndEntry();
                string name = line.Trim('[', ']').Trim();
                section = 0;
                if (name.StartsWith("Entry", StringComparison.OrdinalIgnoreCase)) section = 1;
                else if (name.StartsWith("TRACK", StringComparison.OrdinalIgnoreCase) && int.TryParse(name.AsSpan(5).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out track) && track is >= 1 and <= 99) section = 2;
                continue;
            }
            int eq = line.IndexOf('=');
            if (eq < 0) continue;
            string key = line[..eq].Trim(), val = line[(eq + 1)..].Trim();
            if (!TryNumber(val, out int v)) continue;
            if (section == 1)
            {
                if (key.Equals("Point", StringComparison.OrdinalIgnoreCase)) point = v;
                else if (key.Equals("PLBA", StringComparison.OrdinalIgnoreCase)) plba = v;
                else if (key.Equals("Control", StringComparison.OrdinalIgnoreCase)) control = v;
            }
            else if (section == 2)
            {
                if (key.Equals("MODE", StringComparison.OrdinalIgnoreCase)) modes[track] = v;
                else if (key.Equals("INDEX 1", StringComparison.OrdinalIgnoreCase)) index1[track] = v;
                else if (key.Equals("INDEX 0", StringComparison.OrdinalIgnoreCase)) index0[track] = v;
            }
        }
        EndEntry();
        foreach (var n in entryStart.Keys) if (!modes.ContainsKey(n)) modes[n] = (entryControl.GetValueOrDefault(n) & 4) != 0 ? 1 : 0;
        if (modes.Count == 0) throw new InvalidDataException("The CloneCD control file names no tracks.");
        var sb = new StringBuilder();
        sb.Append("FILE \"").Append(imageName).Append("\" BINARY\n");
        foreach (var (n, mode) in modes)
        {
            int start = index1.TryGetValue(n, out int i1) ? i1 : entryStart.TryGetValue(n, out int e) ? e
                : throw new InvalidDataException($"Track {n} of the CloneCD control file has no start.");
            sb.Append(CultureInfo.InvariantCulture, $"  TRACK {n:00} {mode switch { 0 => "AUDIO", 2 => "MODE2/2352", _ => "MODE1/2352" }}\n");
            int c = entryControl.GetValueOrDefault(n);
            if ((c & 3) != 0) sb.Append("    FLAGS").Append((c & 1) != 0 ? " PRE" : "").Append((c & 2) != 0 ? " DCP" : "").Append('\n');
            // INDEX 0 before the image's start (-150: the first track's pregap, which the image does not hold) is left out
            if (index0.TryGetValue(n, out int i0) && i0 < start && i0 >= 0) sb.Append("    INDEX 00 ").Append(Frames(i0)).Append('\n');
            sb.Append("    INDEX 01 ").Append(Frames(start)).Append('\n');
        }
        return CueSheet.Parse(sb.ToString());
    }

    static bool TryNumber(string s, out int v) => s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
        ? int.TryParse(s.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)
        : int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);

    static string Frames(int f)
    {
        if (f < 0) throw new InvalidDataException("The CloneCD control file has a track before the image's start.");
        return string.Create(CultureInfo.InvariantCulture, $"{f / 4500:00}:{f / 75 % 60:00}:{f % 75:00}");
    }
}
