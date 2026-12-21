using PmCore;

namespace NesAndroid;

// The Pokémon Mini's extras: its BIOS file (bios.min, imported into the app's files like the GBA's), its shock sensor from the
// phone's accelerometer (put into each frame's input as the shake, so movies and netplay carry it) and its rumble motor on the
// phone's vibrator (AndroidMotion, made by the activity).
public sealed partial class EmulatorHost
{
    /// <summary>The Pokémon Mini core.</summary>
    public readonly Pm Pm = new();
    /// <summary>The accelerometer and vibrator (the activity sets it).</summary>
    public volatile AndroidMotion? Motion;
    /// <summary>Shaking the phone shakes the Pokémon Mini (settings).</summary>
    public volatile bool PmShakeSetting = true;
    /// <summary>The rumble motor runs the phone's vibrator (settings).</summary>
    public volatile bool PmRumbleSetting = true;
    bool _pmRumbling, _pmRumbleHooked, _pmLoopRunning;

    /// <summary>A Pokémon Mini game is running.</summary>
    public bool PmActive => ReferenceEquals(_core, Pm);

    string PmBiosPath => System.IO.Path.Combine(_saveDir, "bios.min");
    /// <summary>A Pokémon Mini BIOS was imported (settings).</summary>
    public bool HasPmBios => File.Exists(PmBiosPath);

    /// <summary>Validates and stores a Pokémon Mini BIOS picked by the user (4 KB). Throws if it is not one.</summary>
    public void SetPmBios(byte[] data)
    {
        if (PmBios.Check(data) == null) throw new InvalidDataException("That file is not a 4 KB Pokémon Mini BIOS (bios.min).");
        Directory.CreateDirectory(_saveDir);
        File.WriteAllBytes(PmBiosPath, data);
    }

    /// <summary>The shake for this frame: the phone shaken (when on) while a Pokémon Mini game runs (emulation thread).</summary>
    bool PhoneShaken => PmActive && PmShakeSetting && Motion is { } m && m.Shaking;

    /// <summary>Follows the core's motor (it reports changes on the emulation thread); the loop calls this each turn with whether
    /// the game runs, so a pause, the menu, the app in the background, another game or the setting turned off stops the vibrator.</summary>
    void UpdatePmRumble(bool running)
    {
        if (!_pmRumbleHooked) { Pm.RumbleChanged += _ => UpdatePmRumble(_pmLoopRunning); _pmRumbleHooked = true; }
        _pmLoopRunning = running;
        bool want = running && PmRumbleSetting && PmActive && Pm.Rumble;
        if (want == _pmRumbling) return;
        _pmRumbling = want;
        Motion?.Vibrate(want);
    }
}
