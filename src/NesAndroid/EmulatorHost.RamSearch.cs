using NesCore;

namespace NesAndroid;

// RAM search address list persistence (app files dir, keyed by ROM name like the battery save): <rom>.ramwatch.json
public sealed unsafe partial class EmulatorHost
{
    string? WatchFile => _saveFile == null ? null : System.IO.Path.ChangeExtension(_saveFile, ".ramwatch.json");

    /// <summary>Loads the per-ROM address list. Called from LoadRom under EmuLock.</summary>
    void LoadWatch()
    {
        try
        {
            var p = WatchFile;
            if (p != null && File.Exists(p)) Nes.Watch.LoadJson(File.ReadAllText(p));
            else { Nes.Watch.Items.Clear(); Nes.Watch.Changed(); }
        }
        catch { Nes.Watch.Items.Clear(); Nes.Watch.Changed(); }
    }

    /// <summary>Call after the address list was edited: refreshes the freeze table and writes the file.</summary>
    public void WatchChanged()
    {
        lock (EmuLock)
        {
            Nes.Watch.Changed();
            try
            {
                var p = WatchFile;
                if (p == null) return;
                if (Nes.Watch.Items.Count == 0) { if (File.Exists(p)) File.Delete(p); return; }
                Directory.CreateDirectory(_saveDir);
                File.WriteAllText(p, Nes.Watch.ToJson());
            }
            catch { }
        }
    }
}
