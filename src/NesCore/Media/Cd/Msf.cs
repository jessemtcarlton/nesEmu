namespace NesCore.Media;

/// <summary>CD time: minutes, seconds and frames (75 a second) of the disc, and the logical sector numbers (LBA) the tables use,
/// with LBA 0 at MSF 00:02:00 (the 150-sector lead-in gap before the first track's INDEX 01, as the Red Book lays a disc out).
/// BCD helpers for the subchannel and the drive's status.</summary>
public static class Msf
{
    /// <summary>Sectors (frames) a second.</summary>
    public const int FramesPerSecond = 75;
    /// <summary>The 2-second offset between MSF and LBA.</summary>
    public const int LeadInOffset = 150;

    /// <summary>The MSF of an LBA (negative LBAs are the pregap of track 1).</summary>
    public static (int M, int S, int F) FromLba(int lba)
    {
        int a = lba + LeadInOffset;
        if (a < 0) a = 0;
        return (a / (60 * FramesPerSecond), a / FramesPerSecond % 60, a % FramesPerSecond);
    }

    /// <summary>The LBA of an MSF.</summary>
    public static int ToLba(int m, int s, int f) => (m * 60 + s) * FramesPerSecond + f - LeadInOffset;

    /// <summary>A length or position in frames from "mm:ss:ff" (a cue sheet's INDEX / PREGAP times). Throws
    /// <see cref="FormatException"/> for anything else.</summary>
    public static int ParseFrames(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var p = text.Split(':');
        if (p.Length != 3 || !int.TryParse(p[0], out int m) || !int.TryParse(p[1], out int s) || !int.TryParse(p[2], out int f)
            || m is < 0 or > 99 || s is < 0 or > 59 || f is < 0 or >= FramesPerSecond)
            throw new FormatException($"Bad CD time \"{text}\" (mm:ss:ff expected)");
        return (m * 60 + s) * FramesPerSecond + f;
    }

    /// <summary>Two BCD digits of 0-99.</summary>
    public static byte ToBcd(int v) => (byte)((v / 10 % 10) << 4 | v % 10);

    /// <summary>The value of two BCD digits (invalid digits read as their binary value, as a lenient decoder would).</summary>
    public static int FromBcd(int b) => (b >> 4 & 0xF) * 10 + (b & 0xF);
}
