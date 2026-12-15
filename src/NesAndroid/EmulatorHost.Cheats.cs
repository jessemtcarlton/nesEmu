using NesCore;

namespace NesAndroid;

// Cheats persistence (app files dir, keyed by ROM name like the battery save), patch status, sprite-limit option.
public sealed unsafe partial class EmulatorHost
{
    string? CheatFile => _saveFile == null ? null : System.IO.Path.ChangeExtension(_saveFile, ".cht");

    /// <summary>Loads the per-ROM cheat list. Called from LoadRom under EmuLock.</summary>
    void LoadCheats()
    {
        try
        {
            var p = CheatFile;
            if (p != null && File.Exists(p)) Nes.Cheats.LoadText(File.ReadAllText(p));
            else { Nes.Cheats.Items.Clear(); Nes.Cheats.Changed(); }
        }
        catch { Nes.Cheats.Items.Clear(); Nes.Cheats.Changed(); }
    }

    /// <summary>Applies the cheat list as edited by the UI (rebuilds lookup tables, saves the .cht file).</summary>
    public void CheatsChanged()
    {
        lock (EmuLock)
        {
            Nes.Cheats.Changed();
            try
            {
                var p = CheatFile;
                if (p == null) return;
                if (Nes.Cheats.Items.Count == 0) { if (File.Exists(p)) File.Delete(p); return; }
                Directory.CreateDirectory(_saveDir);
                File.WriteAllText(p, Nes.Cheats.ToText());
            }
            catch { }
        }
    }

    /// <summary>Snapshot of the cheat list for the UI thread.</summary>
    public List<Cheat> CheatSnapshot() { lock (EmuLock) return Nes.Cheats.Items.ToList(); }

    /// <summary>Patch message for the ROM loaded last ("Patched with X" / "Patch not applied: ..."), or null.</summary>
    public string? PatchStatus { get; private set; }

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
