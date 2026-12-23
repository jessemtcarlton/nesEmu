namespace NesCore.Display;

/// <summary>How a red / blue (or red / cyan) 3-D picture drawn by the game itself is shown in a two-eye view (the Cardboard view).</summary>
public enum AnaglyphMode
{
    /// <summary>The picture goes to both eyes as it is.</summary>
    Off,
    /// <summary>Split while the picture looks like a red / blue 3-D one (<see cref="AnaglyphDetector"/>).</summary>
    Auto,
    /// <summary>Always split.</summary>
    On,
}

/// <summary>
/// Red / blue 3-D pictures. Some games draw their own 3-D mode for paper glasses: the left eye's picture in red, the right eye's
/// in blue (or cyan), both in one frame (The 3-D Battles of WorldRunner's 3-D mode), or on alternate frames (Rad Racer's: a red frame, then a blue or
/// green one, every frame). The
/// glasses' red filter passes the red picture to the left eye and the blue one the rest to the right eye. <see cref="Split"/>
/// does the same for a two-eye view: the left eye gets the red channel, the right eye the stronger of green and blue, each as
/// grey. Parts drawn in neither colour (white, grey, purple) reach both eyes, as through the glasses.
/// </summary>
public static class Anaglyph
{
    /// <summary>Splits a 0xAARRGGBB picture into the two eyes' grey pictures (each as long as the source).</summary>
    public static void Split(ReadOnlySpan<uint> src, Span<uint> left, Span<uint> right)
    {
        if (left.Length < src.Length || right.Length < src.Length) throw new ArgumentException("eye pictures shorter than the source");
        for (int i = 0; i < src.Length; i++)
        {
            uint p = src[i];
            uint r = (p >> 16) & 0xFF, g = (p >> 8) & 0xFF, b = p & 0xFF;
            uint c = Math.Max(g, b);
            left[i] = 0xFF000000u | r * 0x010101u;
            right[i] = 0xFF000000u | c * 0x010101u;
        }
    }

    /// <summary>What a pixel is for <see cref="Classify"/>.</summary>
    public enum Hue : byte { Neutral, Red, Blue, Other }

    /// <summary>
    /// A pixel's part in a red / blue picture: Red (red, little green or blue), Blue (blue or cyan, little red), Neutral (dark, or
    /// close to grey, or purple: what both eyes see) or Other (green, yellow, orange, brown: colours a red / blue 3-D picture has
    /// none of).
    /// </summary>
    public static Hue Classify(uint p)
    {
        int r = (int)((p >> 16) & 0xFF), g = (int)((p >> 8) & 0xFF), b = (int)(p & 0xFF);
        int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        if (max < 64 || max - min < 48) return Hue.Neutral; // dark or greyish
        int c = Math.Max(g, b);
        if (r >= 3 * c) return Hue.Red;
        if (c >= 2 * r) return g > b + 48 && b < g / 2 ? Hue.Other : Hue.Blue; // a clear green is no anaglyph colour
        if (b >= g && r >= b / 2 && b >= r / 2) return Hue.Neutral; // purple / magenta: red and blue together, seen by both eyes
        return Hue.Other;
    }

    /// <summary>Counts of a picture's pixels by <see cref="Classify"/>, every <paramref name="step"/>th pixel in both directions.</summary>
    public static (int Red, int Blue, int Other, int Total) Census(ReadOnlySpan<uint> px, int w, int h, int step = 4)
    {
        int red = 0, blue = 0, other = 0, total = 0;
        for (int y = 0; y < h; y += step)
            for (int x = 0; x < w; x += step)
            {
                total++;
                switch (Classify(px[y * w + x]))
                {
                    case Hue.Red: red++; break;
                    case Hue.Blue: blue++; break;
                    case Hue.Other: other++; break;
                }
            }
        return (red, blue, other, total);
    }

    /// <summary>Whether one picture looks like a red / blue 3-D one: red at least a tenth of the picture and blue at least 8% (the
    /// US Rad Racer's 3-D mode measures red 20-26%, blue 10%; Goal! and Sqoon, mostly blue pictures with some red players or
    /// sprites, measure red 5-8%), each under 60% (a picture that is mostly one colour is not a 3-D one), hardly any other
    /// colour (under a tenth of the red and blue together, and under 3% of the picture), and at least 45% dark, grey or purple: the two
    /// eyes' pictures are drawn on a dark ground (Rad Racer's 3-D mode is 64-73% dark; Pinball Quest's red ground and blue table,
    /// 27% red and 50% blue, are 20-40% dark and pass the colour shares alone).</summary>
    public static bool Looks(ReadOnlySpan<uint> px, int w, int h) => Looks(Census(px, w, h));

    /// <summary><see cref="Looks(ReadOnlySpan{uint}, int, int)"/> from a <see cref="Census"/> (a front end that counts its own
    /// pixel format).</summary>
    public static bool Looks((int Red, int Blue, int Other, int Total) c) =>
        c.Total > 0 && c.Red * 10 >= c.Total && c.Blue * 100 >= c.Total * 8
        && c.Red * 5 <= c.Total * 3 && c.Blue * 5 <= c.Total * 3
        && c.Other * 10 < c.Red + c.Blue && c.Other * 100 < c.Total * 3
        && (c.Total - c.Red - c.Blue - c.Other) * 100 >= c.Total * 45;
}

/// <summary>
/// <see cref="AnaglyphMode.Auto"/>: follows <see cref="Anaglyph.Looks(ReadOnlySpan{uint}, int, int)"/> over the frames through a
/// running share of the frames that look red / blue (each frame weighs 1/20): on above <see cref="OnShare"/>, off below
/// <see cref="OffShare"/>, so a game that draws its 3-D picture on every other frame still counts, and a single frame (a
/// flash, a fade) does not flip the view. From a steady picture it turns on after about 8 frames and off after about 30.
/// Tested with <c>NesTest anaglyphprobe</c>: it follows the US Rad Racer's 3-D mode (Select while racing) on and off. It is
/// only used by Auto for the games on <see cref="AnaglyphGames"/> marked Detect: on any other game the picture is not split
/// unless the setting is On. The 3-D Battles of WorldRunner's 3-D mode is not detected (its green status bar, and blue drawn
/// too dark), so it is listed as Split.
/// </summary>
public sealed class AnaglyphDetector
{
    /// <summary>The share above which it turns on.</summary>
    public const double OnShare = 0.35;
    /// <summary>The share below which it turns off.</summary>
    public const double OffShare = 0.1;
    const double Weight = 0.05;
    double _share;

    /// <summary>The current answer.</summary>
    public bool Active { get; private set; }

    /// <summary>Feeds one frame; returns <see cref="Active"/>.</summary>
    public bool Feed(ReadOnlySpan<uint> px, int w, int h) => Feed(Anaglyph.Looks(px, w, h));

    /// <summary>Feeds one frame's answer of <see cref="Anaglyph.Looks(ReadOnlySpan{uint}, int, int)"/>; returns <see cref="Active"/>.</summary>
    public bool Feed(bool looks)
    {
        _share += ((looks ? 1 : 0) - _share) * Weight;
        if (!Active && _share > OnShare) Active = true;
        else if (Active && _share < OffShare) Active = false;
        return Active;
    }

    public void Reset() { Active = false; _share = 0; }
}
