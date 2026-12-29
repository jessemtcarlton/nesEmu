using NesCore;
using NesCore.Systems;

namespace GbCore;

/// <summary>Cheat codes: the ROM codes (Game Genie) replace what the CPU and the OAM DMA read from the cartridge's ROM area
/// (0000h-7FFFh), as the device does between the cartridge and the console. RAM codes need nothing here
/// (<see cref="CheatSet.ApplyTo"/>).</summary>
public sealed partial class GameBoy : ICheatCore
{
    [NonState] CheatPatches? _cheatPatches;

    /// <inheritdoc/>
    public CheatPatches? CheatPatches { get => _cheatPatches; set => _cheatPatches = value; }
}
