using NesCore;
using Region = NesCore.Region;

namespace NesEmu;

// Console model: CPU / PPU chip revisions and the region override (Emulation > Console). See NesCore/ConsoleRevision.cs.
public sealed partial class EmulatorHost
{
    /// <summary>User's chip revisions (Auto = the emulator's long-standing default console).</summary>
    public CpuRevision CpuRevisionSetting;
    public PpuRevision PpuRevisionSetting;
    /// <summary>With both revisions on Auto, use the revisions the cartridge suggests (Vs. System RGB PPU, Dendy chips).</summary>
    public bool UseSuggestedRevisions;
    /// <summary>Region override for cartridges (null = from the header / database / file name). Applies to Auto revisions.</summary>
    public Region? RegionSetting { get => Cartridge.ForceRegion; set => Cartridge.ForceRegion = value; }

    /// <summary>Called with the cartridge about to be inserted (EmuLock held).</summary>
    void ApplyRevisionsForLoad(Cartridge cart)
    {
        var (cpu, ppu) = ConsoleRevisions.Resolve(CpuRevisionSetting, PpuRevisionSetting, UseSuggestedRevisions, cart);
        Nes.SetRevisions(cpu, ppu, false);
    }

    /// <summary>Re-inserts the running game on the console described by the current settings (a power cycle). False when not possible now.</summary>
    public bool ApplyConsoleSettings()
    {
        if (RomPath == null) return false;
        if (Netplay != null) { Notice?.Invoke("The console can't be changed during netplay"); return false; }
        _reinserting = true; // a power cycle on new settings, not leaving the game: no "on close" auto state (EmulatorHost.Close.cs)
        try { LoadRom(RomPath, PatchPath); return true; }
        catch (Exception e) { Notice?.Invoke("Reload failed: " + e.Message); return false; }
        finally { _reinserting = false; }
    }

    /// <summary>"RP2A03G + RP2C02G, NTSC" style summary of the running console.</summary>
    public string ConsoleSummary()
    {
        lock (EmuLock)
        {
            if (!Nes.IsLoaded) return "No game loaded";
            string s = $"{ConsoleRevisions.Name(Nes.CpuRevision)} CPU + {ConsoleRevisions.Name(Nes.PpuRevision)} PPU, {Nes.Region}";
            if (ConsoleRevisions.Suggest(Nes.Cart!) is { } g) s += $"  (game suggests {ConsoleRevisions.Name(g.Cpu)} + {ConsoleRevisions.Name(g.Ppu)})";
            return s;
        }
    }
}
