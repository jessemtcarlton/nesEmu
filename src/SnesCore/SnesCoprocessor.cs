namespace SnesCore;

/// <summary>An enhancement chip on the cartridge, reached through the cartridge map's <see cref="SnesCartridge.PageChip"/> pages.
/// Its fields are console state (saved by the save-state walker with the rest of <see cref="Snes"/>).</summary>
public abstract class SnesCoprocessor
{
    /// <summary>A read of register <paramref name="register"/> (as the cartridge map numbers them); <paramref name="openBus"/>
    /// where nothing answers.</summary>
    public abstract byte Read(int register, byte openBus);

    /// <summary>A write to register <paramref name="register"/>.</summary>
    public abstract void Write(int register, byte value);

    /// <summary>The console's reset line.</summary>
    public abstract void Reset();
}
