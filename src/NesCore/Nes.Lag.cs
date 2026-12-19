namespace NesCore;

// Lag frames (TAS tools): a frame during which the game never read $4016/$4017 is a "lag frame" - input given for it is ignored.
public sealed partial class Nes
{
    /// <summary>The last completed frame was a lag frame (no controller port read during it). Part of save states.</summary>
    public bool LagFrame;
    /// <summary>Lag frames since power on / the last <see cref="ResetLagCount"/>. Part of save states.</summary>
    public int LagCount;
    bool _portPolled, _frameOpen;

    public void ResetLagCount() => LagCount = 0;

    /// <summary>Called at the start of every RunFrame (resuming a frame the debugger stopped keeps the poll flag).</summary>
    void LagBeginFrame()
    {
        if (_frameOpen) return;
        _frameOpen = true;
        _portPolled = false;
    }

    void LagEndFrame()
    {
        _frameOpen = false;
        LagFrame = !_portPolled;
        if (LagFrame) LagCount++;
        AdaptExtraTime(); // "Reduce slowdown" (Nes.Slowdown.cs)
    }
}
