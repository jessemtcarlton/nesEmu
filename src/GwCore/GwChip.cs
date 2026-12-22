namespace GwCore;

/// <summary>The Sharp microcontroller a Game &amp; Watch unit is built around, told apart by the size of its program ROM.</summary>
public enum GwChip
{
    /// <summary>SM-5A: 1,827-byte ROM (29 pages of 63 steps, 1,856 bytes as dumped), 65 words of RAM, 1/2-duty LCD driver of
    /// 72 segments fed from the W and W' shift registers.</summary>
    Sm5a,
    /// <summary>SM510: 2,772-byte ROM (44 pages of 63 steps, dumped as 4,096 bytes), 128 words of RAM of which 32 drive the
    /// 1/4-duty LCD of 132 segments.</summary>
    Sm510,
}
