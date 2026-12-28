using NesCore;
using NesCore.Systems;

namespace SmsCore;

/// <summary>Cheat codes: the ROM codes (Game Genie) replace what the Z80 reads from the cartridge (0000h-BFFFh), by CPU
/// address, as the device does between the cartridge and the console. RAM codes need nothing here (<see cref="CheatSet.ApplyTo"/>).</summary>
public sealed partial class Sms : ICheatCore
{
    [NonState] CheatPatches? _cheatPatches;

    /// <inheritdoc/>
    public CheatPatches? CheatPatches { get => _cheatPatches; set => _cheatPatches = value; }
}
