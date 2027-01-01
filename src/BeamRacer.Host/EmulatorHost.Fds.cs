using NesCore;
using NesCore.Mappers;

namespace NesEmu;

// Famicom Disk System support: BIOS lookup, disk side control and persistence of modified disks.
public sealed partial class EmulatorHost
{
    int _fdsFrames;

    /// <summary>Directory (the settings data dir) where a user-supplied BIOS is kept.</summary>
    public static string DataDir => Path.GetDirectoryName(Settings.SaveDir)!;
    public static string BiosPath => Path.Combine(DataDir, "disksys.rom");
    /// <summary>The firmware the library scan found (NesCore.Firmware.FirmwareIndex), kept for the next start.</summary>
    public static string FirmwarePath => Path.Combine(DataDir, "firmware.json");

    /// <summary>Registers the settings dir as a BIOS search location. Call once at start-up.</summary>
    public static void InitFds()
    {
        if (!FdsBios.SearchDirs.Contains(DataDir)) FdsBios.SearchDirs.Add(DataDir);
        if (!GbaCore.GbaBiosFile.SearchDirs.Contains(DataDir)) GbaCore.GbaBiosFile.SearchDirs.Add(DataDir); // gba_bios.bin, the same way
        if (!SnesCore.SnesAddOnBios.SearchDirs.Contains(DataDir)) SnesCore.SnesAddOnBios.SearchDirs.Add(DataDir); // STBIOS.bin, BS-X.bin
        if (!PmCore.PmBios.SearchDirs.Contains(DataDir)) PmCore.PmBios.SearchDirs.Add(DataDir); // the Pokémon Mini's bios.min
        if (!MdCore.MarsBiosFile.SearchDirs.Contains(DataDir)) MdCore.MarsBiosFile.SearchDirs.Add(DataDir); // the 32X's three files
        if (!MdCore.McdBiosFile.SearchDirs.Contains(DataDir)) MdCore.McdBiosFile.SearchDirs.Add(DataDir); // the Sega CD's, by region
        if (!Ps1Core.Ps1BiosFile.SearchDirs.Contains(DataDir)) Ps1Core.Ps1BiosFile.SearchDirs.Add(DataDir); // a PlayStation BIOS put there, by region
        if (!SaturnCore.SaturnBiosFile.SearchDirs.Contains(DataDir)) SaturnCore.SaturnBiosFile.SearchDirs.Add(DataDir); // a Saturn BIOS put there
        NesCore.Firmware.FirmwareIndex.Current = NesCore.Firmware.FirmwareIndex.Load(FirmwarePath); // the library's BIOS files (LibraryForm.Firmware.cs)
    }

    /// <summary>Keeps the chosen 32X BIOS files in the settings dir under their usual names, each told apart by its size (256
    /// bytes: the 68000's vector ROM, 2 KB: the master SH-2's, 1 KB: the slave's). Throws for a file of another size. True when
    /// all three are there afterwards.</summary>
    public static bool InstallMarsBios(IEnumerable<string> files)
    {
        Directory.CreateDirectory(DataDir);
        foreach (var f in files)
        {
            int i = new FileInfo(f).Length switch { MdCore.MarsBios.VectorSize => 0, MdCore.MarsBios.MasterSize => 1, MdCore.MarsBios.SlaveSize => 2, _ => -1 };
            if (i < 0) throw new InvalidDataException($"{Path.GetFileName(f)} is not a 32X BIOS file (256 bytes, 2 KB or 1 KB).");
            File.Copy(f, Path.Combine(DataDir, MdCore.MarsBios.FileNames[i]), true);
        }
        return MdCore.MarsBios.FileNames.All(n => File.Exists(Path.Combine(DataDir, n)));
    }

    /// <summary>Where a Game Boy Advance BIOS picked in the menu is kept.</summary>
    public static string GbaBiosPath => Path.Combine(DataDir, "gba_bios.bin");

    /// <summary>Validates a Game Boy Advance BIOS (16 KB) and keeps it as gba_bios.bin in the settings dir. Throws if it is not one.</summary>
    public static void InstallGbaBios(string file)
    {
        if (new FileInfo(file).Length != GbaCore.GbaBios.Size) throw new InvalidDataException("That file is not a 16 KB Game Boy Advance BIOS (gba_bios.bin).");
        Directory.CreateDirectory(DataDir);
        File.Copy(file, GbaBiosPath, true);
    }

    /// <summary>Validates the chosen BIOS (raw 8 KB or a .nes containing it), stores it as disksys.rom in the settings dir. Throws if it is not a BIOS.</summary>
    public static void InstallBios(string file)
    {
        var bios = FdsBios.Extract(File.ReadAllBytes(file)) ?? throw new InvalidDataException("That file is not an 8 KB FDS BIOS (disksys.rom).");
        Directory.CreateDirectory(DataDir);
        File.WriteAllBytes(BiosPath, bios);
    }

    FdsMapper? Fds => Nes.Cart?.Mapper as FdsMapper;
    public bool IsFds => Fds != null;
    public int DiskSides => Fds?.SideCount ?? 0;
    /// <summary>Inserted side (0-based), -1 = ejected / pending insert, or -2 when not an FDS game.</summary>
    public int DiskSide => Fds?.CurrentSide ?? -2;

    string? DiskSavePath => RomPath == null ? null : Path.Combine(Settings.SaveDir, RomName + ".fds.sav");

    public void EjectDisk() { lock (EmuLock) Fds?.Eject(); }
    public void InsertDisk(int side) { lock (EmuLock) Fds?.SwitchSide(side); }
    /// <summary>Ejects and inserts the next side (wraps around).</summary>
    public void NextDiskSide()
    {
        lock (EmuLock)
        {
            var f = Fds; if (f == null) return;
            int cur = f.PendingSide >= 0 ? f.PendingSide : f.CurrentSide;
            f.SwitchSide((cur + 1) % f.SideCount);
        }
    }

    /// <summary>Called under EmuLock right after a cartridge was loaded: restores the modified disk image if one was saved.</summary>
    void FdsAfterLoad(Cartridge cart)
    {
        _fdsFrames = 0;
        if (cart.Mapper is not FdsMapper f) return;
        try
        {
            var p = DiskSavePath;
            if (p != null && _saves.Read(p) is { } image) f.ImportImage(image); // as staged, if a write is pending
        }
        catch { }
    }

    /// <summary>Writes the modified disk to the sidecar (original file is never touched). Call under EmuLock or from the emulation thread.</summary>
    void SaveDisk()
    {
        try
        {
            if (Nes.Cart?.Mapper is not FdsMapper f || !f.DiskModified || DiskSavePath == null) return;
            _saves.Stage(DiskSavePath, f.ExportImage());
            f.ClearModified();
        }
        catch { }
    }

    /// <summary>Per-frame hook (emulation thread): flushes disk writes a couple of seconds after they happen.</summary>
    void FdsTick()
    {
        if (++_fdsFrames >= 120) { _fdsFrames = 0; SaveDisk(); }
    }
}
