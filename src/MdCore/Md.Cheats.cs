using NesCore;
using NesCore.Systems;

namespace MdCore;

/// <summary>Cheat codes: the ROM codes (Game Genie, Action Replay below 400000h) replace the cartridge's words and bytes as
/// the 68000, the Z80's bank window, the VDP's DMA and the 32X read them, by cartridge address. RAM codes need nothing here
/// (<see cref="CheatSet.ApplyTo"/>).</summary>
public sealed partial class Md : ICheatCore
{
    [NonState] CheatPatches? _cheatPatches;

    /// <inheritdoc/>
    public CheatPatches? CheatPatches
    {
        get => _cheatPatches;
        set
        {
            _cheatPatches = value;
            Cpu.InvalidateCode(0, 0x3FFFFF); // the 68000 fetches patched ROM through the bus (Md.Code.cs)
        }
    }
}
