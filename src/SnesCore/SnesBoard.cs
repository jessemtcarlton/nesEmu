namespace SnesCore;

/// <summary>
/// A cartridge with its own memory controller in front of the game: the Sufami Turbo adapter and the Satellaview BS-X
/// cartridge. When <see cref="Snes.Board"/> is set the board answers every cartridge access instead of
/// <see cref="SnesCartridge"/>'s page table (which then only carries the title, region and battery RAM), plus the
/// $5000-$5FFF area of banks 00-3F / 80-BF and the B-bus registers no chip of the console answers. Boards are save-state
/// data: their RAM and registers are saved, their ROMs are <see cref="NesCore.NonStateAttribute"/>.
/// </summary>
public abstract class SnesBoard
{
    /// <summary>Reads cartridge space (everything the console does not answer itself).</summary>
    public abstract byte Read(uint address, byte openBus);

    /// <summary>Writes cartridge space.</summary>
    public abstract void Write(uint address, byte value);

    /// <summary>Reads without side effects (RAM search, debugger, achievements).</summary>
    public virtual byte Peek(uint address, byte openBus) => Read(address, openBus);

    /// <summary>Writes RAM only (RAM search, cheats); ROM and registers are left alone.</summary>
    public virtual void Poke(uint address, byte value) { }

    /// <summary>Reads $4400-$5FFF of banks 00-3F / 80-BF (open bus on a plain cartridge).</summary>
    public virtual byte ReadLow(uint address, byte openBus) => openBus;

    /// <summary>Writes $4400-$5FFF of banks 00-3F / 80-BF.</summary>
    public virtual void WriteLow(uint address, byte value) { }

    /// <summary>Reads a B-bus register ($21xx) that no console chip answers.</summary>
    public virtual byte ReadB(int register, byte openBus) => openBus;

    /// <summary>Writes a B-bus register ($21xx) that no console chip answers.</summary>
    public virtual void WriteB(int register, byte value) { }

    /// <summary>The reset button or power on (the board's registers return to their power-on values).</summary>
    public virtual void Reset() { }

    /// <summary>A WDM instruction ran with its signature byte at <paramref name="address"/>; the built-in BIOS's traps.</summary>
    internal virtual void Trap(Snes snes, uint address) { }

    /// <summary>Rebuilds what a state load does not restore (derived tables).</summary>
    public virtual void AfterStateLoad() { }

    /// <summary>Second battery-backed RAM the board holds besides the cartridge's (the Sufami Turbo's slot B), or null.</summary>
    public virtual byte[]? SecondBattery => null;
}
