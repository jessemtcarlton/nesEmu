namespace NesCore;

/// <summary>
/// "Reduce slowdown" setting (<see cref="Nes.ReduceSlowdown"/>): extra CPU time given to the game each frame, while the picture
/// is held, so a game whose logic overruns a frame can finish it. Off is the real console. The fixed amounts are a fraction of
/// a whole frame's CPU time; Adaptive adds time only while the game is dropping frames (lag frames).
/// </summary>
public enum SlowdownReduction
{
    /// <summary>Real console timing.</summary>
    Off,
    /// <summary>Extra time rises while the game lags and falls back after it stops (up to one extra frame's worth).</summary>
    Adaptive,
    /// <summary>A quarter of a frame's CPU time added to every frame.</summary>
    Fixed25,
    /// <summary>Half a frame's CPU time added to every frame.</summary>
    Fixed50,
    /// <summary>A whole frame's CPU time added to every frame (the CPU runs twice as fast).</summary>
    Fixed100,
}
