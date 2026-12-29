namespace SnesCore;

/// <summary>Which timing the Super FX's loads and pixel cache follow (the host's setting, Emulation &gt; Super NES; kept in
/// the save state). The two agree on everything else (docs/cleanroom/SNESCHIPS.md "Instruction timing").</summary>
public enum SuperFxTiming : byte
{
    /// <summary>As Mesen 2, Mesen-S and bsnes were measured as black boxes (`gsutest --probe-rom`): a load from game RAM
    /// costs only its opcode bytes, and a row the pixel cache writes to RAM stalls the GSU until it is written. The default:
    /// three independent projects agree to within 0.15 clock.</summary>
    Emulators,
    /// <summary>As the SNES Development Manual book II gives it: loads take the RAM read (LM 14 clocks at 21.4 MHz, LDW 7 at
    /// 10.7 MHz), and the secondary pixel cache writes a row while the GSU goes on.</summary>
    Documentation,
}
