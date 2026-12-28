namespace NesCore.Systems;

/// <summary>
/// A console other than the NES that lets cheat codes replace what its main CPU reads from the cartridge (Game Genie style
/// ROM codes): the core passes every cartridge read of its CPU through <see cref="CheatPatches"/> while it is set, as a cheat
/// device between the cartridge and the console does. RAM codes need nothing from the core: they are written through its
/// <see cref="MemoryKind.Bus"/> space before each frame (<see cref="CheatSet.ApplyTo"/>). The NES does both itself
/// (<see cref="CheatSet"/>). Implemented in a partial file of the core (for example GameBoy.Cheats.cs).
/// </summary>
public interface ICheatCore
{
    /// <summary>The ROM codes to apply, or null (no cost but one test per cartridge read). Set by the host on the emulation
    /// thread before a frame; not part of save states.</summary>
    CheatPatches? CheatPatches { get; set; }
}
