using System.Globalization;
using System.Text;

namespace NesCore.Systems;

/// <summary>
/// Optional changes to a console that make games look or run better than on the real one ("enhancements"). Every one is off by
/// default: off is the real console. A host keeps one set per family (<see cref="EnhancementFamily"/>) and hands the running core
/// its family's set before each pass of frames (<see cref="EnhancementGate"/>).
/// <list type="bullet">
/// <item><see cref="NoSpriteLimit"/>: the video chip draws every sprite of a line, past the per-line limit (less flicker). The
/// overflow / collision flags and the timing still follow the real chip's limit, so games run exactly as on the console; only
/// the picture changes. Games that use the limit to hide sprites on purpose are listed in <see cref="SpriteLimitExceptions"/>
/// and keep it.</item>
/// <item><see cref="Overclock"/>: extra main-CPU time per frame, in percent of a frame (25, 50, 100), given while the picture is
/// held after its last visible line, so games whose logic overruns a frame slow down less. Video, sound and every other chip keep
/// their timing. It changes how the game runs, so it is refused in RetroAchievements hardcore mode.</item>
/// <item><see cref="ColourCorrection"/>: the colours of a handheld's LCD (Game Boy Color, Game Boy Advance) instead of the raw
/// RGB values; picture only.</item>
/// <item><see cref="HiResAffine"/>: the rotated and scaled layers (the Super NES's Mode 7, the GBA's affine backgrounds and
/// sprites) drawn at 2, 3 or 4 times the console's resolution, each output pixel sampled at its own place on the layer, in an
/// extra picture (<see cref="IHiResPictureCore"/>); <see cref="SmoothPerspective"/> (Super NES) also blends the Mode 7 matrix of
/// one line into the next for the sub-lines in between. Picture only: the console's own picture and state stay as they are.</item>
/// </list>
/// Sprites and overclock change what two consoles show or do, so netplay sessions run with the host's set and movies record the
/// set they were made with ("enhance" block, <see cref="Movie"/>). Colour correction and the high-resolution layers are personal
/// display choices and are neither (<see cref="Picture"/>).
/// </summary>
public readonly record struct Enhancements(bool NoSpriteLimit, int Overclock, bool ColourCorrection, int HiResAffine = 0, bool SmoothPerspective = false)
{
    /// <summary>The scales <see cref="HiResAffine"/> offers (0 = off: the console's resolution).</summary>
    public static readonly int[] HiResSteps = [0, 2, 3, 4];

    /// <summary><paramref name="scale"/> as an offered step (settings are untrusted): 2-4, else 0.</summary>
    public static int ClampHiRes(int scale) => scale is >= 2 and <= 4 ? scale : 0;

    /// <summary>The overclock's name in every app's menus, the NES's "reduce slowdown" too (one name; "&amp;" before the access key).</summary>
    public const string OverclockMenuText = "&Overclock CPU (reduce slowdown)";
    /// <summary>The overclock levels offered, in percent of a frame's CPU time added (0 = off).</summary>
    public static readonly int[] OverclockSteps = [0, 25, 50, 100];

    /// <summary>Frames after power-on without the overclock (3 s at 60 Hz). Games that time a loop between two frames at start-up
    /// to tell a 50 Hz console from a 60 Hz one or to calibrate a delay (several European Master System games, found by the
    /// enhancement sweep) hang or pick the wrong setting when the CPU gets more done in a frame; they do it while booting. The
    /// cores count it with their frame counter, which is part of the state, so a netplay peer that joins later agrees.</summary>
    public const int SettleFrames = 180;

    /// <summary>All off: the real console.</summary>
    public static Enhancements Off => default;

    /// <summary>Nothing is changed from the real console.</summary>
    public bool IsOff => !NoSpriteLimit && Overclock == 0 && !ColourCorrection && HiResAffine == 0 && !SmoothPerspective;

    /// <summary>The parts that change what two consoles show or compute (netplay and movies carry them): sprites and overclock.</summary>
    public Enhancements Shared => this with { ColourCorrection = false, HiResAffine = 0, SmoothPerspective = false };

    /// <summary>This set with <paramref name="local"/>'s display choices (colour correction, the high-resolution layers): what a
    /// movie or a netplay host decides never changes how this player's picture looks.</summary>
    public Enhancements Picture(Enhancements local) =>
        this with { ColourCorrection = local.ColourCorrection, HiResAffine = local.HiResAffine, SmoothPerspective = local.SmoothPerspective };

    /// <summary>What <paramref name="core"/> really runs of its set, in the <see cref="Shared"/> parts: the overclock is dropped
    /// while it is blocked (hardcore) and where the core does not offer it, the sprite limit where it is not offered. A movie
    /// records this and a netplay host sends it, so no peer replays an overclock that never ran.</summary>
    public static Enhancements Applied(IEnhancedCore core)
    {
        ArgumentNullException.ThrowIfNull(core);
        var s = core.Enhancements.Shared;
        if (core.OverclockBlocked || (core.Offered & EnhancementKinds.Overclock) == 0) s = s with { Overclock = 0 };
        if ((core.Offered & EnhancementKinds.NoSpriteLimit) == 0) s = s with { NoSpriteLimit = false };
        return s;
    }

    /// <summary><paramref name="percent"/> moved to the nearest offered step at or below it (states and settings are untrusted).</summary>
    public static int ClampOverclock(int percent)
    {
        int best = 0;
        foreach (int s in OverclockSteps) if (s <= percent) best = s;
        return best;
    }

    /// <summary>Settings text: "sprites", "oc=50", "colour", "hires=3", "smooth", separated by spaces; "" when off.</summary>
    public string ToText()
    {
        var sb = new StringBuilder();
        if (NoSpriteLimit) sb.Append("sprites");
        if (Overclock > 0) sb.Append(sb.Length > 0 ? " " : "").Append("oc=").Append(Overclock.ToString(CultureInfo.InvariantCulture));
        if (ColourCorrection) sb.Append(sb.Length > 0 ? " " : "").Append("colour");
        if (HiResAffine > 0) sb.Append(sb.Length > 0 ? " " : "").Append("hires=").Append(HiResAffine.ToString(CultureInfo.InvariantCulture));
        if (SmoothPerspective) sb.Append(sb.Length > 0 ? " " : "").Append("smooth");
        return sb.ToString();
    }

    /// <summary>Reads <see cref="ToText"/>'s format; unknown words are ignored, a bad number is off.</summary>
    public static Enhancements Parse(string? text)
    {
        var e = Off;
        if (string.IsNullOrWhiteSpace(text)) return e;
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (word == "sprites") e = e with { NoSpriteLimit = true };
            else if (word == "colour") e = e with { ColourCorrection = true };
            else if (word == "smooth") e = e with { SmoothPerspective = true };
            else if (word.StartsWith("hires=", StringComparison.Ordinal) && int.TryParse(word.AsSpan(6), NumberStyles.None, CultureInfo.InvariantCulture, out int h))
                e = e with { HiResAffine = ClampHiRes(h) };
            else if (word.StartsWith("oc=", StringComparison.Ordinal) && int.TryParse(word.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out int p))
                e = e with { Overclock = ClampOverclock(p) };
        }
        return e;
    }

    /// <summary>Wire / file form of <see cref="Shared"/>: u8 flags (bit 0 sprites), u8 overclock percent.</summary>
    public void Write(BinaryWriter w)
    {
        ArgumentNullException.ThrowIfNull(w);
        w.Write((byte)(NoSpriteLimit ? 1 : 0));
        w.Write((byte)Overclock);
    }

    /// <summary>Reads <see cref="Write"/>'s form (from a peer or a file: the overclock is moved to an offered step).</summary>
    public static Enhancements Read(BinaryReader r)
    {
        ArgumentNullException.ThrowIfNull(r);
        int flags = r.ReadByte(), oc = r.ReadByte();
        return new Enhancements((flags & 1) != 0, ClampOverclock(oc), false);
    }
}

/// <summary>Which enhancements a core offers (<see cref="IEnhancedCore.Offered"/>).</summary>
[Flags]
public enum EnhancementKinds
{
    None = 0,
    NoSpriteLimit = 1,
    Overclock = 2,
    ColourCorrection = 4,
    /// <summary>The rotated and scaled layers at 2-4 times the resolution (<see cref="Enhancements.HiResAffine"/>).</summary>
    HiResAffine = 8,
    /// <summary>The Mode 7 matrix blended between lines (<see cref="Enhancements.SmoothPerspective"/>).</summary>
    SmoothPerspective = 16,
}

/// <summary>The systems that share one set of enhancement settings (one menu each in the apps).</summary>
public enum EnhancementFamily
{
    None,
    /// <summary>SG-1000, Master System, Game Gear.</summary>
    Sega8,
    /// <summary>Mega Drive / Genesis, 32X, Sega CD.</summary>
    MegaDrive,
    /// <summary>PC Engine, SuperGrafx, CD-ROM².</summary>
    PcEngine,
    /// <summary>Game Boy and Game Boy Color.</summary>
    GameBoy,
    SuperNes,
    GameBoyAdvance,
    /// <summary>MSX and MSX2.</summary>
    Msx,
    /// <summary>Atari 400 / 800 / XL / XE computers (overclock only).</summary>
    Atari8,
}
