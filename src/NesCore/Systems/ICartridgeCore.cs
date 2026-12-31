namespace NesCore.Systems;

/// <summary>
/// What the apps use from a cartridge console other than the NES (Game Boy, Super NES, Game Boy Advance, the Sega 8-bit consoles) beyond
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

/// <summary>Rules both apps apply to battery saves of the cartridge consoles other than the NES.</summary>
public static class CartridgeSaves
{
    /// <summary>Throws <see cref="InvalidDataException"/> when a save file of <paramref name="length"/> bytes cannot be the running
    /// game's: the Game Boy takes the RAM optionally followed by a 44 / 48-byte MBC3 clock block, the Super NES exactly its RAM, the
    /// GBA one of its save chips' sizes (512 bytes EEPROM up to 128 KB flash), the Sega 8-bit consoles 8, 16 or 32 KB, the Mega
    /// Drive 128 bytes (EEPROM) to 128 KB, the Virtual Boy and the Pokémon Mini (its EEPROM) exactly 8 KB.</summary>
    public static void CheckImport(ICartridgeCore core, int length)
    {
        ArgumentNullException.ThrowIfNull(core);
        if (core is PluginConsoleCore plugin) { plugin.CheckSaveSize(length); return; } // the plugin platform's own sizes
        int need = core.BatteryRam?.Length ?? 0;
        switch (core.System)
        {
            case ConsoleSystem.SuperNes:
                if (length != need) throw new InvalidDataException($"Size mismatch: file is {length} bytes, this game needs {need}.");
                break;
            case ConsoleSystem.GameBoyAdvance:
                if (length is not (512 or 8192 or 32768 or 65536 or 131072))
                    throw new InvalidDataException($"A Game Boy Advance save is 512 bytes, 8, 32, 64 or 128 KB; this file has {length} bytes.");
                break;
            case ConsoleSystem.MegaDrive:
            case ConsoleSystem.Sega32X:
                if (length is < 128 or > 0x20000)
                    throw new InvalidDataException($"A Mega Drive save is 128 bytes to 128 KB; this file has {length} bytes.");
                break;
            case ConsoleSystem.SegaCd:
                if (length != need)
                    throw new InvalidDataException($"A Sega CD save is the 8 KB backup RAM (and the RAM cartridge's, when one is set); this file has {length} bytes, this console needs {need}.");
                break;
            case ConsoleSystem.PcEngine:
            case ConsoleSystem.SuperGrafx:
            case ConsoleSystem.PcEngineCd:
                if (length is < 0x800 or > 0x2000)
                    throw new InvalidDataException($"A PC Engine backup RAM save is 2 KB (8 KB with some emulators); this file has {length} bytes.");
                break;
            case ConsoleSystem.Sg1000:
            case ConsoleSystem.MasterSystem:
            case ConsoleSystem.GameGear:
                if (length is not (8192 or 16384 or 32768))
                    throw new InvalidDataException($"A Master System / Game Gear save is 8, 16 or 32 KB; this file has {length} bytes.");
                break;
            case ConsoleSystem.VirtualBoy:
                if (length != 8192)
                    throw new InvalidDataException($"A Virtual Boy save is 8 KB (8192 bytes); this file has {length} bytes.");
                break;
            case ConsoleSystem.PokemonMini:
                if (length != 8192)
                    throw new InvalidDataException($"A Pokémon Mini save (its EEPROM) is 8 KB (8192 bytes); this file has {length} bytes.");
                break;
            case ConsoleSystem.Nintendo64:
                // the raw save (EEPROM, SRAM, FlashRAM) or, with Controller Paks, the same followed by 32 KB per pak and a 16-byte footer
                if (length is not (512 or 2048 or 32768 or 131072) && (length - 16) % 32768 is not (0 or 512 or 2048))
                    throw new InvalidDataException($"A Nintendo 64 save is 512 or 2048 bytes (EEPROM), 32 KB (SRAM) or 128 KB (FlashRAM), with any Controller Paks after it; this file has {length} bytes.");
                break;
            default:
                if (length != need && length != need + 44 && length != need + 48)
                    throw new InvalidDataException($"Size mismatch: file is {length} bytes, this game needs {need} (plus 48 with a clock).");
                break;
        }
    }
}
