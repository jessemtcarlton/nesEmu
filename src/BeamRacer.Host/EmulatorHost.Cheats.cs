using NesCore;

namespace NesEmu;

// Cheats (Game Genie / RAM freeze) persistence, ROM patching helpers and the sprite-limit option.
public sealed partial class EmulatorHost
{
    string? CheatPath => RomPath == null ? null : Path.Combine(Settings.SaveDir, RomName + ".cht");

    /// <summary>Loads the per-ROM cheat file (next to the battery saves). Called from LoadRom under EmuLock.</summary>
    void LoadCheats()
    {
        Nes.Cheats.System = _core.System; // the list holds this system's codes (decoded with CheatCodes)
        var msg = NesCore.Sync.GameListFile.Load(CheatPath, t => { Nes.Cheats.LoadText(t); return true; },
            () => { Nes.Cheats.Items.Clear(); Nes.Cheats.Changed(); }, "cheat list");
        if (msg != null) Notice?.Invoke(msg);
    }

    /// <summary>Call after the cheat list was edited: rebuilds the lookup tables and writes the .cht file.</summary>
    public void CheatsChanged()
    {
        lock (EmuLock)
        {
            Nes.Cheats.Changed();
            var msg = NesCore.Sync.GameListFile.Save(CheatPath, Settings.SaveDir, Nes.Cheats.Items.Count == 0, Nes.Cheats.ToText, "cheat list");
            if (msg != null) Notice?.Invoke(msg);
        }
    }

    /// <summary>Patch applied to / rejected for the ROM that was loaded last (null when none).</summary>
    public string? PatchStatus { get; private set; }

    /// <summary>Removes the 8-sprites-per-scanline limit when drawing (flags and timing stay hardware-exact).</summary>
    public bool RemoveSpriteLimit
    {
        get => Nes.Ppu.RemoveSpriteLimit;
        set { lock (EmuLock) Nes.Ppu.RemoveSpriteLimit = value; }
    }

    /// <summary>Emulate the OAM row corruption real consoles show when a game turns rendering off mid-frame (one-frame sprite glitches).</summary>
    public bool EmulateOamCorruption
    {
        get => Nes.Ppu.EmulateOamCorruption;
        set { lock (EmuLock) Nes.Ppu.EmulateOamCorruption = value; }
    }
}
