namespace NesCore.Inspect.Cpu;

/// <summary>
/// A core whose picture position the processor debugger can run to: "run to the next frame", "to the next line", "to line n"
/// (<see cref="CpuDebugSession.RunToFrame"/>, <see cref="CpuDebugSession.RunToScanline"/>). Read on the emulation thread
/// before an instruction while such a step is asked for, and nowhere else; reading it changes nothing.
/// </summary>
public interface IDebugRaster
{
    /// <summary>Frames since power on (any count that goes up by one a frame).</summary>
    long DebugFrame { get; }

    /// <summary>The line the video chip is on now, 0 at the top of the frame (the console's own numbering; the vertical blank
    /// lines follow the picture's). Read only when <see cref="DebugHasLines"/>.</summary>
    int DebugScanline { get; }

    /// <summary>False for a picture that is not drawn line by line (the Virtual Boy's mirror scan, an LCD written whole): the core has
    /// frame steps only.</summary>
    bool DebugHasLines => true;
}
