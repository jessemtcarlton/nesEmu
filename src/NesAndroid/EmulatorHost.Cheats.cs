using NesCore;

namespace NesAndroid;

// Cheats persistence (app files dir, keyed by ROM name like the battery save), patch status, sprite-limit option.
public sealed unsafe partial class EmulatorHost
{
    string? CheatFile => _saveFile == null ? null : System.IO.Path.ChangeExtension(_saveFile, ".cht");

    /// <summary>Loads the per-ROM cheat list. Called from LoadRom under EmuLock.</summary>
    void LoadCheats()
    {
        Nes.Cheats.System = _core.System; // the list holds this system's codes (decoded with CheatCodes)
        var msg = NesCore.Sync.GameListFile.Load(CheatFile, t => { Nes.Cheats.LoadText(t); return true; },
            () => { Nes.Cheats.Items.Clear(); Nes.Cheats.Changed(); }, "cheat list");
        if (msg != null) Notice?.Invoke(msg);
    }

    /// <summary>Applies the cheat list as edited by the UI (rebuilds lookup tables, saves the .cht file).</summary>
    public void CheatsChanged()
    {
        lock (EmuLock)
        {
            Nes.Cheats.Changed();
            var msg = NesCore.Sync.GameListFile.Save(CheatFile, _saveDir, Nes.Cheats.Items.Count == 0, Nes.Cheats.ToText, "cheat list");
            if (msg != null) Notice?.Invoke(msg);
        }
    }

    /// <summary>The system whose codes the cheat list holds (the running game's).</summary>
    public NesCore.Systems.ConsoleSystem CheatSystem { get { lock (EmuLock) return Nes.Cheats.System; } }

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
