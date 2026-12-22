using PmCore;

namespace NesEmu;

// The Pokémon Mini: its optional original BIOS (bios.min in the settings dir) and its rumble motor on player 1's controller.
public sealed partial class EmulatorHost
{
    /// <summary>Emulation &gt; Pokémon Mini: the game's rumble motor runs player 1's controller's motors (XInput and PlayStation
    /// pads). Any thread.</summary>
    public volatile bool PmRumbleSetting = true;
    /// <summary>The controller's motors are on for the Pokémon Mini (emulation thread).</summary>
    bool _pmRumbling;
    bool _pmRumbleHooked;

    /// <summary>Where a Pokémon Mini BIOS picked in the menu is kept.</summary>
    public static string PmBiosPath => Path.Combine(DataDir, "bios.min");

    /// <summary>Validates a Pokémon Mini BIOS (4 KB) and keeps it as bios.min in the settings dir. Throws if it is not one.</summary>
    public static void InstallPmBios(string file)
    {
        if (new FileInfo(file).Length != PmBios.Size) throw new InvalidDataException("That file is not a 4 KB Pokémon Mini BIOS (bios.min).");
        Directory.CreateDirectory(DataDir);
        File.Copy(file, PmBiosPath, true);
    }

    /// <summary>Follows the core's motor as soon as it changes (<see cref="Pm.RumbleChanged"/>, raised on the emulation thread for
    /// real frames only).</summary>
    void HookPmRumble()
    {
        if (_pmRumbleHooked) return;
        _pmRumbleHooked = true;
        Pm.RumbleChanged += _ => UpdatePmRumble();
    }

    /// <summary>Emulation thread: the controller's motors follow the Pokémon Mini's (on only while its game runs, unpaused, with
    /// the setting on). Called when the motor changes and once per loop pass, which also catches a pause, a state load and
    /// another game.</summary>
    void UpdatePmRumble()
    {
        bool want = PmRumbleSetting && PmActive && !Paused && Pm.Rumble;
        if (want == _pmRumbling) return;
        _pmRumbling = want;
        _input.RumblePlayer1(want);
    }

    /// <summary>Stops the motors at exit.</summary>
    void StopPmRumble()
    {
        if (!_pmRumbling) return;
        _pmRumbling = false;
        _input.RumblePlayer1(false);
    }
}
