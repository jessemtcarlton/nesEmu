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
        if (!GbaCore.GbaBiosFile.SearchDirs.Contains(_saveDir)) GbaCore.GbaBiosFile.SearchDirs.Add(_saveDir); // gba_bios.bin, kept like the FDS BIOS
        if (!SnesCore.SnesAddOnBios.SearchDirs.Contains(_saveDir)) SnesCore.SnesAddOnBios.SearchDirs.Add(_saveDir); // STBIOS.bin, BS-X.bin
        if (!PmCore.PmBios.SearchDirs.Contains(_saveDir)) PmCore.PmBios.SearchDirs.Add(_saveDir); // bios.min (EmulatorHost.PokemonMini.cs)
        if (!MdCore.MarsBiosFile.SearchDirs.Contains(_saveDir)) MdCore.MarsBiosFile.SearchDirs.Add(_saveDir); // the 32X's three files
        if (!MdCore.McdBiosFile.SearchDirs.Contains(_saveDir)) MdCore.McdBiosFile.SearchDirs.Add(_saveDir); // the Sega CD's, by region
        if (!Ps1Core.Ps1BiosFile.SearchDirs.Contains(_saveDir)) Ps1Core.Ps1BiosFile.SearchDirs.Add(_saveDir); // an imported PlayStation BIOS (MainActivity.PlayStation.cs)
        if (!SaturnCore.SaturnBiosFile.SearchDirs.Contains(_saveDir)) SaturnCore.SaturnBiosFile.SearchDirs.Add(_saveDir); // an imported Saturn BIOS (MainActivity.Saturn.cs)
        NesCore.Firmware.FirmwareIndex.Current = NesCore.Firmware.FirmwareIndex.Load(FirmwarePath); // the library's BIOS files (LibraryActivity.Firmware.cs)
    }

    /// <summary>The firmware the library scan found (NesCore.Firmware.FirmwareIndex), kept for the next start.</summary>
    public string FirmwarePath => System.IO.Path.Combine(_saveDir, "firmware.json");

    /// <summary>The regions (MdCore.McdBios.FileNames order: Japan, USA, Europe) whose Sega CD BIOS was imported.</summary>
    public string McdBiosRegions => string.Join(", ", new[] { "Japan", "USA", "Europe" }.Where((_, r) => File.Exists(System.IO.Path.Combine(_saveDir, MdCore.McdBios.FileNames[r][0]))));

    /// <summary>Stores a Sega CD BIOS picked by the user (128 KB) for <paramref name="region"/> (0 Japan, 1 USA, 2 Europe).
    /// Throws for a file of another size.</summary>
    public void SetMcdBios(byte[] data, int region)
    {
        _ = MdCore.McdBios.FromFile(data); // checks the size
        Directory.CreateDirectory(_saveDir);
        File.WriteAllBytes(System.IO.Path.Combine(_saveDir, MdCore.McdBios.FileNames[Math.Clamp(region, 0, 2)][0]), data);
    }

    /// <summary>All three 32X BIOS files were imported.</summary>
    public bool HasMarsBios => MdCore.MarsBios.FileNames.All(n => File.Exists(System.IO.Path.Combine(_saveDir, n)));

    /// <summary>Stores one of the 32X BIOS files picked by the user, named by its size (256 bytes: the 68000's, 2 KB: the master
    /// SH-2's, 1 KB: the slave's). Throws for any other size.</summary>
    public void SetMarsBiosPart(byte[] data)
    {
        int i = data.Length switch { MdCore.MarsBios.VectorSize => 0, MdCore.MarsBios.MasterSize => 1, MdCore.MarsBios.SlaveSize => 2, _ => -1 };
        if (i < 0) throw new InvalidDataException("That file is not a 32X BIOS file (256 bytes, 2 KB or 1 KB).");
        Directory.CreateDirectory(_saveDir);
        File.WriteAllBytes(System.IO.Path.Combine(_saveDir, MdCore.MarsBios.FileNames[i]), data);
    }

    string GbaBiosPath => System.IO.Path.Combine(_saveDir, "gba_bios.bin");
    /// <summary>A Game Boy Advance BIOS was imported (Emulation settings).</summary>
    public bool HasGbaBios => File.Exists(GbaBiosPath);

    /// <summary>Validates and stores a Game Boy Advance BIOS picked by the user (16 KB). Throws if it is not one.</summary>
    public void SetGbaBios(byte[] data)
    {
        if (GbaCore.GbaBiosFile.Check(data) == null) throw new InvalidDataException("That file is not a 16 KB Game Boy Advance BIOS (gba_bios.bin).");
        Directory.CreateDirectory(_saveDir);
        File.WriteAllBytes(GbaBiosPath, data);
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

    string DiskFile(string saveBase) => System.IO.Path.Combine(_saveDir, saveBase + ".fds.sav");

    /// <summary>Under EmuLock right after a load (<see cref="SaveBase"/> is already set): restores the saved disk image, if any.</summary>
    void FdsAfterLoad(Cartridge cart)
    {
        _fdsFrames = 0;
        if (cart.Mapper is not FdsMapper f || SaveBase == null) return;
        try { if (_saves.Read(DiskFile(SaveBase)) is { } image) f.ImportImage(image); } catch { } // as staged, if a write is pending
    }

    void SaveDisk()
    {
        try
        {
            if (Nes.Cart?.Mapper is not FdsMapper f || !f.DiskModified || SaveBase == null) return;
            _saves.Stage(DiskFile(SaveBase), f.ExportImage()); // written outside EmuLock (EmulatorHost.Battery.cs)
            f.ClearModified();
        }
        catch { }
    }

    void FdsTick() { if (++_fdsFrames >= 120) { _fdsFrames = 0; SaveDisk(); } }
}
