namespace NesCore.Systems;

/// <summary>
/// What the apps use from a cartridge console other than the NES (Game Boy, Super NES, Game Boy Advance) beyond
/// <see cref="IConsoleCore"/>: the frame counter (autofire phase, the OSD) and the battery save file, which for some cartridges
/// holds more than the live <see cref="IConsoleCore.BatteryRam"/> (the Game Boy's MBC3 clock).
/// </summary>
public interface ICartridgeCore : IConsoleCore
{
    /// <summary>Frames completed since power on.</summary>
    long FrameCount { get; }
    /// <summary>The loaded cartridge keeps a battery save.</summary>
    bool HasBattery { get; }
    /// <summary>A copy of the battery save as it goes into the save file, or null when there is none (yet).</summary>
    byte[]? GetBatteryRam();
    /// <summary>Loads a save file (as <see cref="GetBatteryRam"/> writes it, or another emulator's of the same game); call before
    /// power on or reset.</summary>
    void LoadBatteryRam(ReadOnlySpan<byte> data);
}
