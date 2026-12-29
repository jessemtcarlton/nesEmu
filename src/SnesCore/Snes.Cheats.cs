using NesCore;
using NesCore.Systems;

namespace SnesCore;

/// <summary>Cheat codes: the ROM codes (Game Genie, Pro Action Replay outside work RAM) replace what the main CPU and DMA read on
/// the A bus, by full 24-bit address, as the devices do on the cartridge connector (the SA-1 and Super FX read past them).
/// RAM codes need nothing here (<see cref="CheatSet.ApplyTo"/>).</summary>
public sealed partial class Snes : ICheatCore
{
    [NonState] CheatPatches? _cheatPatches;

    /// <inheritdoc/>
    public CheatPatches? CheatPatches { get => _cheatPatches; set => _cheatPatches = value; }
}
