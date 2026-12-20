namespace CommodoreCore;

/// <summary>
/// Which VIC-II is fitted (Bauer, "The MOS 6567/6569 video controller (VIC-II) and its application in the Commodore 64",
/// section 3.4): the chips differ only in the length of a line and of a frame and in where the sprite fetches of the end of
/// the line sit.
/// </summary>
public enum VicIIModel
{
    /// <summary>The PAL 6569 (and its 8565 successor): 63 cycles per line, 312 lines.</summary>
    Pal6569,
    /// <summary>The NTSC 6567R8 (and the 8562): 65 cycles per line, 263 lines.</summary>
    Ntsc6567R8,
    /// <summary>The early NTSC 6567R56A: 64 cycles per line, 262 lines.</summary>
    Ntsc6567R56A,
}
