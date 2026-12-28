namespace GbCore;

// The chip debugger's clock: dots (4.19 MHz, the APU's base clock in either CPU speed) since power-on.
public sealed partial class GameBoy
{
    /// <summary>Dots run since power-on, from the frame count and the dots into the frame (the chip debugger's time stamps).</summary>
    public long ChipClockDots => FrameCount * DotsPerFrame + _dotsSinceFrame;
}
