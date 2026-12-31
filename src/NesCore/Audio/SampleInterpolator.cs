namespace NesCore.Audio;

/// <summary>
/// The tables of the output-only interpolations (<see cref="SampleInterpolation"/>), for a position 0-255 between sample 0 and
/// sample 1 (the S-DSP's and SPU's 8-bit fraction of the pitch counter). Weights are in 1/32768 units and every phase's weights
/// add up to exactly 32768, so a constant stays itself. Standard signal-processing formulas, computed once.
/// </summary>
public static class SampleInterpolator
{
    /// <summary>The fraction's steps (8 bits on both chips).</summary>
    public const int Phases = 256;
    /// <summary>The sinc's taps: samples -3 to +4 around sample 0 (the one at fraction 0).</summary>
    public const int SincTaps = 8;
    /// <summary>The first sinc tap's offset from sample 0.</summary>
    public const int SincFirst = -3;
    /// <summary>The weights' scale (1.0).</summary>
    public const int One = 32768;

    /// <summary>Catmull-Rom weights, 4 a phase, for samples -1, 0, +1, +2.</summary>
    public static readonly int[] Cubic = MakeCubic();
    /// <summary>Windowed sinc weights, <see cref="SincTaps"/> a phase, for samples -3 to +4.</summary>
    public static readonly int[] Sinc = MakeSinc();

    /// <summary>The settings key of each choice, in enum order (settings files and the libretro option values).</summary>
    public static readonly string[] Keys = ["gaussian", "cubic", "sinc", "linear"];
    /// <summary>The setting's description, in every app (at most 90 characters, docs/STYLE.md).</summary>
    public const string Tip = "Gaussian is the console's soft sound; the others are crisper. Changes only what you hear.";
    /// <summary>The name of each choice as the menus show it, in enum order.</summary>
    public static readonly string[] Names = ["Gaussian (console)", "Cubic", "Sinc", "None / linear"];

    /// <summary>The choice of a settings number, Gaussian for anything out of range (a hand-edited settings file).</summary>
    public static SampleInterpolation FromNumber(int n) => n is >= 0 and <= (int)SampleInterpolation.Linear ? (SampleInterpolation)n : SampleInterpolation.Gaussian;

    /// <summary>The choice of a settings key (<see cref="Keys"/>), Gaussian for anything else.</summary>
    public static SampleInterpolation FromKey(string? key)
    {
        int i = Array.IndexOf(Keys, key);
        return i < 0 ? SampleInterpolation.Gaussian : (SampleInterpolation)i;
    }

    /// <summary>The Catmull-Rom curve's weights at <paramref name="t"/> (0-1) for samples -1, 0, +1, +2.</summary>
    public static (double, double, double, double) CubicWeights(double t)
    {
        double t2 = t * t, t3 = t2 * t;
        return ((-t3 + 2 * t2 - t) / 2, (3 * t3 - 5 * t2 + 2) / 2, (-3 * t3 + 4 * t2 + t) / 2, (t3 - t2) / 2);
    }

    /// <summary>The windowed sinc's weight for a sample <paramref name="x"/> sample periods from the point read: sinc(x) times the
    /// Lanczos window sinc(x / 4), zero from |x| = 4.</summary>
    public static double SincWeight(double x)
    {
        const double a = SincTaps / 2;
        if (Math.Abs(x) >= a) return 0;
        static double Sinc1(double y) => y == 0 ? 1 : Math.Sin(Math.PI * y) / (Math.PI * y);
        return Sinc1(x) * Sinc1(x / a);
    }

    static int[] MakeCubic()
    {
        var w = new int[Phases * 4];
        for (int p = 0; p < Phases; p++)
        {
            var (a, b, c, d) = CubicWeights(p / (double)Phases);
            Normalise(w.AsSpan(p * 4, 4), [a, b, c, d]);
        }
        return w;
    }

    static int[] MakeSinc()
    {
        var w = new int[Phases * SincTaps];
        var f = new double[SincTaps];
        for (int p = 0; p < Phases; p++)
        {
            double t = p / (double)Phases;
            for (int k = 0; k < SincTaps; k++) f[k] = SincWeight(SincFirst + k - t);
            double sum = f.Sum();
            for (int k = 0; k < SincTaps; k++) f[k] /= sum; // unity at DC
            Normalise(w.AsSpan(p * SincTaps, SincTaps), f);
        }
        return w;
    }

    /// <summary>Rounds the weights to 1/32768 and puts the rounding's remainder on the largest, so they add up to exactly 1.</summary>
    static void Normalise(Span<int> dest, ReadOnlySpan<double> f)
    {
        int sum = 0, big = 0;
        for (int k = 0; k < f.Length; k++)
        {
            dest[k] = (int)Math.Round(f[k] * One);
            sum += dest[k];
            if (Math.Abs(f[k]) > Math.Abs(f[big])) big = k;
        }
        dest[big] += One - sum;
    }
}
