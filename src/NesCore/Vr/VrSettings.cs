namespace NesCore.Vr;

/// <summary>How the game's screen is placed in the headset (desktop View &gt; VR headset settings). Immutable; lengths in metres.</summary>
public sealed record VrSettings
{
    /// <summary>Width of the virtual screen (3 m at 2.5 m: about 62 degrees across, a large TV seen up close).</summary>
    public double ScreenWidth { get; init; } = 3.0;
    /// <summary>How far in front of the head the screen is.</summary>
    public double Distance { get; init; } = 2.5;
    /// <summary>The screen's centre above (+) or below (-) eye height.</summary>
    public double Height { get; init; }
    /// <summary>The screen follows the head (a head-up display) instead of staying where it was put (world-locked, the default).</summary>
    public bool HeadLocked { get; init; }
    /// <summary>A dim room around the screen instead of black.</summary>
    public bool DimRoom { get; init; }
    /// <summary>Light scanlines over the picture (the only effect in VR).</summary>
    public bool CrtLite { get; init; }
    /// <summary>The TV or handheld frame around the picture (when the window shows one).</summary>
    public bool ShowFrame { get; init; } = true;

    /// <summary>Limits of <see cref="ScreenWidth"/>, <see cref="Distance"/> and <see cref="Height"/> (metres).</summary>
    public const double MinScreenWidth = 0.3, MaxScreenWidth = 20, MinDistance = 0.5, MaxDistance = 20, MaxHeight = 3;

    /// <summary>The values clamped to what makes sense (settings files are untrusted).</summary>
    public VrSettings Clamped() => this with
    {
        ScreenWidth = Math.Clamp(double.IsFinite(ScreenWidth) ? ScreenWidth : 3, MinScreenWidth, MaxScreenWidth),
        Distance = Math.Clamp(double.IsFinite(Distance) ? Distance : 2.5, MinDistance, MaxDistance),
        Height = Math.Clamp(double.IsFinite(Height) ? Height : 0, -MaxHeight, MaxHeight),
    };
}
