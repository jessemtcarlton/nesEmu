using NesCore;

namespace NesAndroid;

// RAM search address list persistence (app files dir, keyed by ROM name like the battery save): <rom>.ramwatch.json
public sealed unsafe partial class EmulatorHost
{
    string? WatchFile => _saveFile == null ? null : System.IO.Path.ChangeExtension(_saveFile, ".ramwatch.json");

    /// <summary>Loads the per-ROM address list. Called from LoadRom under EmuLock.</summary>
    void LoadWatch()
    {
        var msg = NesCore.Sync.GameListFile.Load(WatchFile, Nes.Watch.LoadJson, () => { Nes.Watch.Items.Clear(); Nes.Watch.Changed(); }, "RAM watch list");
        if (msg != null) Notice?.Invoke(msg);
    }

    /// <summary>Call after the address list was edited: refreshes the freeze table and writes the file.</summary>
    public void WatchChanged()
    {
        lock (EmuLock)
        {
            Nes.Watch.Changed();
            var msg = NesCore.Sync.GameListFile.Save(WatchFile, _saveDir, Nes.Watch.Items.Count == 0, Nes.Watch.ToJson, "RAM watch list");
            if (msg != null) Notice?.Invoke(msg);
        }
    }
}
