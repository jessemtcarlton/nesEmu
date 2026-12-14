using NesCore;

namespace NesEmu;

// RAM search address list ("watch list") persistence: <SaveDir>/<rom>.ramwatch.json
public sealed partial class EmulatorHost
{
    string? WatchPath => RomPath == null ? null : Path.Combine(Settings.SaveDir, RomName + ".ramwatch.json");

    /// <summary>Loads the per-ROM address list. Called from LoadRom under EmuLock.</summary>
    void LoadWatch()
    {
        try
        {
            var p = WatchPath;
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
                var p = WatchPath;
                if (p == null) return;
                if (Nes.Watch.Items.Count == 0) { if (File.Exists(p)) File.Delete(p); return; }
                Directory.CreateDirectory(Settings.SaveDir);
                File.WriteAllText(p, Nes.Watch.ToJson());
            }
            catch { }
        }
    }
}
