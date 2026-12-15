using NesCore;

namespace NesEmu;

// Cheats (Game Genie / RAM freeze) persistence, ROM patching helpers and the sprite-limit option.
public sealed partial class EmulatorHost
{
    string? CheatPath => RomPath == null ? null : Path.Combine(Settings.SaveDir, RomName + ".cht");

    /// <summary>Loads the per-ROM cheat file (next to the battery saves). Called from LoadRom under EmuLock.</summary>
    void LoadCheats()
    {
        try
        {
            var p = CheatPath;
            if (p != null && File.Exists(p)) Nes.Cheats.LoadText(File.ReadAllText(p));
            else { Nes.Cheats.Items.Clear(); Nes.Cheats.Changed(); }
        }
        catch { Nes.Cheats.Items.Clear(); Nes.Cheats.Changed(); }
    }

    /// <summary>Call after the cheat list was edited: rebuilds the lookup tables and writes the .cht file.</summary>
    public void CheatsChanged()
    {
        lock (EmuLock)
        {
            Nes.Cheats.Changed();
            try
            {
                var p = CheatPath;
                if (p == null) return;
                if (Nes.Cheats.Items.Count == 0) { if (File.Exists(p)) File.Delete(p); return; }
                Directory.CreateDirectory(Settings.SaveDir);
                File.WriteAllText(p, Nes.Cheats.ToText());
            }
            catch { }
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
