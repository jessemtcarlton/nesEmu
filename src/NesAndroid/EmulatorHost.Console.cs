using NesCore;

namespace NesAndroid;

// Console model: CPU / PPU chip revisions and the region override (settings panel > Console). See NesCore/ConsoleRevision.cs.
public sealed unsafe partial class EmulatorHost
{
    /// <summary>User's chip revisions (Auto = the emulator's long-standing default console).</summary>
    public CpuRevision CpuRevisionSetting;
    public PpuRevision PpuRevisionSetting;
    /// <summary>With both revisions on Auto, use the revisions the cartridge suggests (Vs. System RGB PPU, Dendy chips).</summary>
    public bool UseSuggestedRevisions;
    /// <summary>Region override for cartridges (null = from the header / database / file name).</summary>
    public Region? RegionSetting { get => Cartridge.ForceRegion; set => Cartridge.ForceRegion = value; }

    /// <summary>The last loaded ROM image, so a console change can re-insert it.</summary>
    (byte[] Data, string Name, byte[]? Patch, string? PatchName)? _lastRom;

    /// <summary>Called with the cartridge about to be inserted (EmuLock held).</summary>
    void ApplyRevisionsForLoad(Cartridge cart)
    {
        var (cpu, ppu) = ConsoleRevisions.Resolve(CpuRevisionSetting, PpuRevisionSetting, UseSuggestedRevisions, cart);
        Nes.SetRevisions(cpu, ppu, false);
    }

    /// <summary>Re-inserts the running game on the console described by the current settings (a power cycle).</summary>
    public bool ApplyConsoleSettings()
    {
        if (_lastRom is not { } r) return false;
        if (Netplay != null) { Error?.Invoke("The console can't be changed during netplay"); return false; }
        _reinserting = true; // a power cycle on new settings, not leaving the game: no "on close" auto state (EmulatorHost.Close.cs)
        try { LoadRom(r.Data, r.Name, r.Patch, r.PatchName); return true; }
        catch (Exception e) { Error?.Invoke("Reload failed: " + e.Message); return false; }
        finally { _reinserting = false; }
    }

    /// <summary>"RP2A03G CPU + RP2C02G PPU, Ntsc" style summary of the running console (plus the game's suggestion).</summary>
    public string ConsoleSummary()
    {
        lock (EmuLock)
        {
            if (!Nes.IsLoaded) return "No game loaded.";
            string s = $"Running: {ConsoleRevisions.Name(Nes.CpuRevision)} CPU + {ConsoleRevisions.Name(Nes.PpuRevision)} PPU, {Nes.Region}";
            if (ConsoleRevisions.Suggest(Nes.Cart!) is { } g) s += $"\nGame suggests {ConsoleRevisions.Name(g.Cpu)} + {ConsoleRevisions.Name(g.Ppu)}";
            return s;
        }
    }
}
