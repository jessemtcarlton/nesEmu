using NesCore;
using NesCore.Mappers;

namespace NesAndroid;

// Famicom Disk System support: BIOS storage (user-supplied, copied into the app files dir), disk side control and
// persistence of modified disks (sidecar "<rom>.fds.sav" in the app files dir; the original file is never modified).
public sealed unsafe partial class EmulatorHost
{
    int _fdsFrames;

    string BiosFile => System.IO.Path.Combine(_saveDir, "disksys.rom");

    /// <summary>Loads a previously stored BIOS (if any) so FDS images can be opened.</summary>
    public void InitFds()
    {
        try { if (File.Exists(BiosFile)) FdsBios.Override = FdsBios.Extract(File.ReadAllBytes(BiosFile)); } catch { }
    }

    public bool HasBios => FdsBios.Override != null;

    /// <summary>Validates and stores a BIOS picked by the user (raw 8 KB or a .nes containing it). Throws if it is not a BIOS.</summary>
    public void SetBios(byte[] data)
    {
        var bios = FdsBios.Extract(data) ?? throw new InvalidDataException("That file is not an 8 KB FDS BIOS (disksys.rom).");
        Directory.CreateDirectory(_saveDir);
        File.WriteAllBytes(BiosFile, bios);
        FdsBios.Override = bios;
    }

    FdsMapper? Fds => Nes.Cart?.Mapper as FdsMapper;
    public bool IsFds => Fds != null;
    public int DiskSides => Fds?.SideCount ?? 0;
    public int DiskSide => Fds == null ? -2 : Fds.CurrentSide >= 0 ? Fds.CurrentSide : Fds.PendingSide;

    public void EjectDisk() { lock (EmuLock) Fds?.Eject(); }
    public void InsertDisk(int side) { lock (EmuLock) Fds?.SwitchSide(side); }

    string DiskFile(string name)
    {
        var chars = System.IO.Path.GetInvalidFileNameChars();
        var safe = new string(System.IO.Path.GetFileNameWithoutExtension(name).Select(c => Array.IndexOf(chars, c) >= 0 ? '_' : c).ToArray());
        return System.IO.Path.Combine(_saveDir, safe + ".fds.sav");
    }

    void FdsAfterLoad(Cartridge cart, string name)
    {
        _fdsFrames = 0;
        if (cart.Mapper is not FdsMapper f) return;
        try { var p = DiskFile(name); if (File.Exists(p)) f.ImportImage(File.ReadAllBytes(p)); } catch { }
    }

    void SaveDisk()
    {
        try
        {
            if (Nes.Cart?.Mapper is not FdsMapper f || !f.DiskModified || RomName == null) return;
            Directory.CreateDirectory(_saveDir);
            File.WriteAllBytes(DiskFile(RomName), f.ExportImage());
            f.ClearModified();
        }
        catch { }
    }

    void FdsTick() { if (++_fdsFrames >= 120) { _fdsFrames = 0; SaveDisk(); } }
}
