using NesCore;
using NesCore.Systems;

namespace GbaCore;

/// <summary>Cheat codes: the ROM codes (GameShark ROM patches, raw codes at 08000000h) replace the game pak's halfwords as
/// the CPU and DMA read them, by offset in the pak (the 0A000000h and 0C000000h mirrors included). RAM codes need nothing here
/// (<see cref="CheatSet.ApplyTo"/>).</summary>
public sealed partial class Gba : ICheatCore
{
    [NonState] CheatPatches? _cheatPatches;

    /// <inheritdoc/>
    public CheatPatches? CheatPatches { get => _cheatPatches; set => _cheatPatches = value; }
}
