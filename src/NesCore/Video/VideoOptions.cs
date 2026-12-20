using System.Globalization;

namespace NesCore.Video;

/// <summary>What a recording shows: the console's pixels, or the picture as the game view draws it (filter and TV frame).</summary>
public enum VideoPicture { Raw = 0, AsDisplayed = 1 }

/// <summary>Bitrate presets of a recording (<see cref="VideoOptions.VideoBitrate"/>).</summary>
public enum VideoQuality { Small = 0, Good = 1, High = 2, Best = 3 }

/// <summary>
/// The recording settings both apps keep (desktop settings.json, Android preferences through <see cref="Serialize"/>). Treat an
/// instance handed to a recorder as fixed: Clone, edit, replace.
/// </summary>
public sealed class VideoOptions
{
    /// <summary>Raw pixels (crop, pixel aspect and rotation applied, no filter) or as displayed (the CPU filters and the TV frame).</summary>
    public VideoPicture Picture { get; set; } = VideoPicture.Raw;
    /// <summary>Output pixels per console line, 1 to 4 (the picture's height is the console's times this).</summary>
    public int Scale { get; set; } = 3;
    public VideoQuality Quality { get; set; } = VideoQuality.High;
    /// <summary>Record the game's sound (AAC) beside the picture.</summary>
    public bool Audio { get; set; } = true;

    public const int MinScale = 1, MaxScale = 4;
    /// <summary>AAC bitrate (mono).</summary>
    public const int AudioBitrate = 128_000;
    /// <summary>AAC bitrate for a stereo console's sound (the highest Windows' AAC encoder offers).</summary>
    public const int StereoAudioBitrate = 192_000;

    /// <summary>Menu names, indexed by the enums.</summary>
    public static readonly string[] PictureNames = ["Raw pixels", "As displayed (filter and TV frame)"];
    public static readonly string[] QualityNames = ["Small file", "Good", "High", "Best"];

    /// <summary>Bits per pixel and frame of each <see cref="VideoQuality"/> (H.264 needs a lot for pixel art's hard edges).</summary>
    static readonly double[] BitsPerPixel = [0.05, 0.10, 0.18, 0.35];

    public VideoOptions Clone() => (VideoOptions)MemberwiseClone();

    /// <summary>Clamps every field into its valid range (after loading).</summary>
    public VideoOptions Normalize()
    {
        Picture = Enum.IsDefined(Picture) ? Picture : VideoPicture.Raw;
        Quality = Enum.IsDefined(Quality) ? Quality : VideoQuality.High;
        Scale = Math.Clamp(Scale, MinScale, MaxScale);
        return this;
    }

    /// <summary>H.264 bitrate for a <paramref name="width"/> x <paramref name="height"/> picture at <paramref name="fps"/>, bits per
    /// second, between 1 and 60 Mbit/s.</summary>
    public int VideoBitrate(int width, int height, double fps)
    {
        double bpp = BitsPerPixel[(int)Normalize().Quality];
        return (int)Math.Clamp(bpp * width * height * fps, 1_000_000, 60_000_000);
    }

    /// <summary>Compact "key=value;..." form (Android preferences).</summary>
    public string Serialize() => string.Create(CultureInfo.InvariantCulture, $"p={(int)Picture};s={Scale};q={(int)Quality};a={(Audio ? 1 : 0)}");

    /// <summary>Reads <see cref="Serialize"/>'s form; unknown or bad parts keep the defaults.</summary>
    public static VideoOptions Parse(string? s)
    {
        var o = new VideoOptions();
        if (string.IsNullOrEmpty(s)) return o;
        foreach (var part in s.Split(';'))
        {
            int eq = part.IndexOf('=');
            if (eq < 1 || !int.TryParse(part.AsSpan(eq + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) continue;
            switch (part[..eq])
            {
                case "p": o.Picture = (VideoPicture)v; break;
                case "s": o.Scale = v; break;
                case "q": o.Quality = (VideoQuality)v; break;
                case "a": o.Audio = v != 0; break;
            }
        }
        return o.Normalize();
    }
}
