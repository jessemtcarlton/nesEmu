namespace NesCore.Audio;

/// <summary>
/// How a sound chip that blurs its samples with a 4-point Gaussian filter (the Super NES S-DSP, the PlayStation SPU) reads
/// between two of a voice's samples for the output. Gaussian is the console; the others change only what the host plays.
/// Kept in settings by its number: do not reorder.
/// </summary>
public enum SampleInterpolation
{
    /// <summary>The console's own 4-point Gaussian filter (its table): soft, the highs rolled off.</summary>
    Gaussian,
    /// <summary>4-point cubic Hermite (Catmull-Rom): through the samples, keeps more of the highs.</summary>
    Cubic,
    /// <summary>An 8-tap windowed sinc (a Lanczos window, a = 4): flat to near the sample's own Nyquist frequency.</summary>
    Sinc,
    /// <summary>A straight line between the two samples: no filter (but some of the highs lost between the samples).</summary>
    Linear,
}
