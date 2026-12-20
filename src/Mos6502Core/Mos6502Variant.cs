namespace Mos6502Core;

/// <summary>Which member of the 6502 family a <see cref="Mos6502"/> is.</summary>
public enum Mos6502Variant
{
    /// <summary>The NMOS 6502 (also the 6507 and 6510, which differ only in their pins): decimal flags from the binary sum,
    /// the undocumented opcodes, the JMP (abs) page wrap, the double write of read-modify-write instructions.</summary>
    Nmos,
    /// <summary>The 65SC02 (Synertek and VLSI; the Atari Lynx's CPU): the CMOS instruction set without the bit instructions
    /// (RMB / SMB / BBR / BBS) and without WAI / STP.</summary>
    Cmos65SC02,
    /// <summary>The Rockwell 65C02: the 65SC02 plus the bit instructions.</summary>
    Rockwell65C02,
    /// <summary>The WDC 65C02: the Rockwell set plus WAI and STP.</summary>
    Wdc65C02,
}
