using MdCore;
using NesCore;
using NesCore.Sync;
using NesCore.Systems;

namespace NesAndroid;

/// <summary>Battery save support: change detection for periodic flushing, import/export helpers. The files are written outside
/// EmuLock: the lock stages them (<see cref="SaveBattery"/>) and <see cref="StagedSaves.Flush"/> writes them after it is let go.</summary>
public sealed unsafe partial class EmulatorHost
{
    const long BatteryFlushMs = 5000;
    byte[]? _lastSaved;      // snapshot of SaveRam as last staged or loaded (EmuLock)
    long _batteryDue;        // Environment.TickCount64 before which the RAM is not checked again
    /// <summary>The save files staged under EmuLock and not yet written (see <see cref="StagedSaves"/>).</summary>
    readonly StagedSaves _saves; // set in the constructor: its notice is the host's Notice event
    /// <summary>The layout of the Sega CD save on disk (EmuLock): a write in another layout keeps the old file as its layout's backup.</summary>
    readonly NesCore.Sync.SaveLayoutGuard _cartLayout = MegaCd.NewLayoutGuard();

    public string SaveDir => _saveDir;
    public bool HasBattery => CartCore is { } k ? k.HasBattery : Nes.Cart is { HasBattery: true };
    /// <summary>Size in bytes of the current cartridge's battery RAM (0 if none).</summary>
    public int BatterySize => CartCore is { } k ? (k.HasBattery ? k.BatteryRam?.Length ?? 0 : 0) : Nes.Cart is { HasBattery: true } c ? c.Mapper.SaveRam.Length : 0;
    public string? BatteryFile => _saveFile;
    /// <summary>The battery save file extension of the running console (".sav", ".srm").</summary>
    public string BatteryExtension => RomFiles.BatteryExtension(RunningSystem);

    void SnapshotBattery()
    {
        if (CartCore is { } k) { _lastSaved = k.HasBattery ? (byte[]?)k.BatteryRam?.Clone() : null; return; }
        var cart = Nes.Cart;
        _lastSaved = cart is { HasBattery: true } ? (byte[])cart.Mapper.SaveRam.Clone() : null;
    }

    /// <summary>Called from the emulation thread every frame, outside EmuLock: writes what is staged, and stages the save when the RAM
    /// changed (checked every few seconds).</summary>
    void BatteryTick()
    {
        _saves.Flush(); // what the frame staged (FDS disk writes) and the retries that are due: no lock unless a write is due
        long now = Environment.TickCount64;
        if (now < _batteryDue) return; // the common frame: no lock, no allocation
        _batteryDue = now + BatteryFlushMs;
        try { lock (EmuLock) StageBatteryIfChanged(); }
        catch (PluginFaultException ex) { StopFaultedPlugin(ex.Message); } // a plugin's save RAM failed: its game stops (EmulatorHost.Plugins.cs)
        _saves.Flush();
    }

    /// <summary>Drops the staged save of <paramref name="path"/> before a file is imported over it: a save staged before the import is
    /// not its newer data (the bulk import in BatteryTransfer).</summary>
    public void DiscardStaged(string path)
    {
        lock (EmuLock) _saves.Discard(path);
    }

    /// <summary>Stages the save when the RAM changed since it was last staged or loaded (EmuLock).</summary>
    void StageBatteryIfChanged()
    {
        // the Game Boy's cartridge clock ticks on its own: only a RAM change makes a save due (the clock is written with it)
        if (!NesActive) { if (CartBatteryChanged()) SaveBattery(); return; }
        var cart = Nes.Cart;
        if (cart == null || !cart.HasBattery || _saveFile == null) return;
        if (_lastSaved != null && cart.Mapper.SaveRam.AsSpan().SequenceEqual(_lastSaved)) return;
        SaveBattery();
    }

    /// <summary>Flushes and returns a copy of the current battery RAM (null if the game has none).</summary>
    public byte[]? GetBatteryBytes()
    {
        byte[]? bytes;
        lock (EmuLock)
        {
            if (!HasBattery) return null;
            SaveBattery();
            // as in the save file (the Game Boy's with its cartridge clock)
            bytes = CartCore is { } k ? k.GetBatteryRam() : (byte[])Nes.Cart!.Mapper.SaveRam.Clone();
        }
        _saves.Flush(all: true);
        return bytes;
    }

    /// <summary>Replaces the battery RAM, persists it and resets the game. Throws if the size does not match.</summary>
    public void ImportBattery(byte[] data)
    {
        lock (EmuLock) ImportBatteryLocked(data);
        _saves.Flush(all: true);
    }

    void ImportBatteryLocked(byte[] data)
    {
        if (!HasBattery) throw new InvalidOperationException("The current game has no battery save.");
        if (CartCore is { } k)
        {
            CartridgeSaves.CheckImport(k, data.Length);
            k.LoadBatteryRam(data);
            SaveBattery();
            k.Reset();
            ResetRewind();
            return;
        }
        var ram = Nes.Cart!.Mapper.SaveRam;
        if (data.Length != ram.Length) throw new InvalidDataException($"Size mismatch: file is {data.Length} bytes, this game needs {ram.Length}.");
        Array.Copy(data, ram, ram.Length);
        SaveBattery();
        Nes.Reset();
        ResetRewind();
    }

    /// <summary>Re-reads the current game's save file from disk (after a bulk import) and resets. Returns false if nothing was loaded.</summary>
    public bool ReloadBatteryFromDisk()
    {
        lock (EmuLock)
        {
            if (CartCore is { } k)
            {
                if (!k.HasBattery || _saveFile == null) return false;
                _saves.Discard(_saveFile); // the file was imported: a save staged before the import is not its newer data
                if (_saves.Read(_saveFile) is not { } save) return false;
                k.LoadBatteryRam(save);
                SnapshotBattery();
                k.Reset();
                ResetRewind();
                return true;
            }
            var cart = Nes.Cart;
            if (cart == null || !cart.HasBattery || _saveFile == null) return false;
            _saves.Discard(_saveFile);
            if (_saves.Read(_saveFile) is not { } sav) return false;
            if (sav.Length != cart.Mapper.SaveRam.Length) return false;
            Array.Copy(sav, cart.Mapper.SaveRam, sav.Length);
            SnapshotBattery();
            Nes.Reset();
            ResetRewind();
            return true;
        }
    }
}
