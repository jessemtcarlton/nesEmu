namespace PceCore;

// The chip debugger's clock: master clocks (21.48 MHz) since power-on, counted as the CPU runs. Not state: a capture's time
// stamps only need to grow while it runs.
public sealed partial class Pce
{
    /// <summary>Master clocks run since power-on (the chip debugger's time stamps). Not state.</summary>
    [NesCore.NonState] public long ChipClock;
}
