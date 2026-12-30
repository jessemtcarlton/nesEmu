namespace NesCore.Systems;

/// <summary>
/// A console whose BIOS the user chooses: BeamRacer's built-in one or the user's copy of the original (the Famicom Disk System's
/// disksys.rom, the Game Boy Advance's gba_bios.bin, the 32X's three boot ROMs). The BIOS is code the game runs, but it is not part of the emulated state
/// (it is a ROM, like the game), so two consoles in the same state run differently when their BIOSes differ: a game is often
/// inside the BIOS at the end of a frame (the GBA's VBlankIntrWait, the FDS's NMI and disk routines).
/// <para>So the BIOS's identity travels with what must replay exactly. Full save states carry it; loading one made with another
/// BIOS switches to that BIOS when it is available here (the built-in one always is; an original when the user's copy has the
/// same CRC) and is refused with a message naming it otherwise. Movies from power-on carry it in a "bios" block, and netplay's
/// start state is a full state, so a joiner runs the host's BIOS or is told which one it lacks. States and movies made before
/// the identity was stored load as they always did.</para>
/// </summary>
public interface IBiosCore
{
    /// <summary>The BIOS the loaded game runs on: <see cref="BiosIds.BuiltIn"/> (0), or the CRC32 of the user's original image;
    /// null when the game needs no BIOS (a NES cartridge).</summary>
    uint? BiosId { get; }

    /// <summary>Makes the loaded game run on the BIOS <paramref name="id"/> from now on (before a power on or a full state load:
    /// switching under a running game is like swapping a chip). True when it is the BIOS already or was found; false when it is
    /// not available here (an original with that CRC was not found). The user's BIOS setting applies again at the next game load.</summary>
    bool UseBios(uint id);
}

/// <summary>Names for BIOS identities (<see cref="IBiosCore.BiosId"/>), for messages.</summary>
public static class BiosIds
{
    /// <summary>The identity of the built-in BIOS.</summary>
    public const uint BuiltIn = 0;

    /// <summary>"the built-in BIOS" or "the original BIOS (gba_bios.bin, CRC 81977335)".</summary>
    public static string Describe(ConsoleSystem system, uint id)
    {
        if (id == BuiltIn) return "BeamRacer's built-in BIOS";
        string file = system switch
        {
            ConsoleSystem.GameBoyAdvance => "gba_bios.bin",
            ConsoleSystem.PokemonMini => "bios.min",
            ConsoleSystem.SuperNes => "the Sufami Turbo or BS-X BIOS",
            ConsoleSystem.Sega32X => "32X_G_BIOS.BIN, 32X_M_BIOS.BIN and 32X_S_BIOS.BIN",
            ConsoleSystem.SegaCd => "the Sega CD / Mega-CD BIOS (bios_CD_U.bin, bios_CD_E.bin or bios_CD_J.bin)",
            ConsoleSystem.Commodore64 => "the Commodore 64 KERNAL, BASIC and character ROM from your own files",
            ConsoleSystem.Vic20 => "the VIC-20 KERNAL, BASIC and character ROM from your own files",
            ConsoleSystem.PlayStation => "a PlayStation BIOS (SCPH-xxxx)",
            ConsoleSystem.Saturn => "a Saturn BIOS (sega_101.bin, mpr-17933.bin ...)",
            _ => Platforms.Find(system)?.Info?.Bios is { Count: > 0 } pb ? pb[0].FileName : "disksys.rom",
        };
        return $"the original BIOS ({file}, CRC {id:X8})";
    }

    /// <summary>The note for the user after a state load switched the BIOS (<paramref name="before"/>: <see cref="IBiosCore.BiosId"/>
    /// before the load), or null when it did not.</summary>
    public static string? SwitchNote(IConsoleCore core, uint? before)
    {
        if (core is not IBiosCore bc || bc.BiosId is not { } now || before is not { } was || now == was) return null;
        return $"This state was made with {Describe(core.System, now)}: the game runs on it until it is loaded again.";
    }

    /// <summary>The message for a state or movie made with a BIOS that is not available here.</summary>
    public static string Missing(ConsoleSystem system, uint id, string what) =>
        $"This {what} was made with {Describe(system, id)}, which was not found here. "
        + system switch
        {
            ConsoleSystem.GameBoyAdvance => "To use it, set that gba_bios.bin as the BIOS (Game Boy Advance menu) or put it next to the game.",
            ConsoleSystem.PokemonMini => "To use it, set that bios.min as the BIOS (Pokémon Mini menu) or put it next to the game.",
            ConsoleSystem.SuperNes => "To use it, set that BIOS in the Super NES menu or put it next to the game.",
            ConsoleSystem.Sega32X => "To use it, put those three 32X BIOS files in the BIOS folder (32X menu) or next to the game.",
            ConsoleSystem.SegaCd => "To use it, put that Sega CD BIOS file in the BIOS folder (Sega CD menu) or next to the disc.",
            ConsoleSystem.Commodore64 => "To use it, set those ROMs in the Firmware setting (desktop: Firmware, Set C64 ROMs; Android: Import C64 ROM set) or put them next to the game.",
            ConsoleSystem.Vic20 => "To use it, set those ROMs in the Firmware setting (desktop: Firmware, Set VIC-20 ROMs; Android: Import VIC-20 ROM set) or put them next to the game.",
            ConsoleSystem.PlayStation => "To use it, choose that BIOS in the PlayStation settings, add its folder to the library, or put it next to the disc.",
            ConsoleSystem.Saturn => "To use it, choose that BIOS in the Saturn settings, add its folder to the library, or put it next to the disc.",
            _ => Platforms.Find(system)?.Info?.Bios is { Count: > 0 } pb
                ? $"To use it, choose that {pb[0].FileName} in File > Settings… > {ConsoleSystems.Name(system)}, or put it next to the game."
                : "To use it, set that disksys.rom as the FDS BIOS or put it next to the game.",
        };
}
