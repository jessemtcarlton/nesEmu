using NesCore;

namespace NesEmu;

// RAM search address list ("watch list") persistence: <SaveDir>/<rom>.ramwatch.json
public sealed partial class EmulatorHost
{
    string? WatchPath => RomPath == null ? null : Path.Combine(Settings.SaveDir, RomName + ".ramwatch.json");

    /// <summary>Loads the per-ROM address list. Called from LoadRom under EmuLock.</summary>
    void LoadWatch()
    {
        var msg = NesCore.Sync.GameListFile.Load(WatchPath, Nes.Watch.LoadJson, () => { Nes.Watch.Items.Clear(); Nes.Watch.Changed(); }, "RAM watch list");
        if (msg != null) Notice?.Invoke(msg);
    }

    /// <summary>Call after the address list was edited: refreshes the freeze table and writes the file.</summary>
    public void WatchChanged()
    {
        lock (EmuLock)
        {
            Nes.Watch.Changed();
            var msg = NesCore.Sync.GameListFile.Save(WatchPath, Settings.SaveDir, Nes.Watch.Items.Count == 0, Nes.Watch.ToJson, "RAM watch list");
            if (msg != null) Notice?.Invoke(msg);
        }
    }
}
