using NesCore;
using NesCore.Systems;

namespace PceCore;

/// <summary>Cheat codes: the ROM codes replace what the HuC6280 reads from the HuCard (physical pages 00h-7Fh), by physical
/// address. RAM codes need nothing here (<see cref="CheatSet.ApplyTo"/>).</summary>
public sealed partial class Pce : ICheatCore
{
    [NonState] CheatPatches? _cheatPatches;

    /// <inheritdoc/>
    public CheatPatches? CheatPatches { get => _cheatPatches; set => _cheatPatches = value; }
}
