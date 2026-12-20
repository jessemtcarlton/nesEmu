namespace CommodoreCore;

/// <summary>Which VIC the machine has: the NTSC 6560 or the PAL 6561 (MOS 6560 / 6561 data sheet).</summary>
public enum VicModel
{
    /// <summary>MOS 6560 (NTSC): 14.31818 MHz / 14 = 1.022727 MHz, 65 cycles x 261 lines (non-interlaced), about 60.3 Hz.</summary>
    Ntsc6560,
    /// <summary>MOS 6561 (PAL): 4.43361875 MHz (the colour subcarrier) = 1.108405 MHz x 4, 71 cycles x 312 lines, about 50.0 Hz.</summary>
    Pal6561,
}
