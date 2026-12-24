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
    public bool HasBattery
    {
        get
        {
            try { return CartCore is { } k ? k.HasBattery : Nes.Cart is { HasBattery: true }; }
            catch (PluginFaultException ex)
            {
                // a plugin's save RAM failed while it was asked: its game stops (the caller may hold EmuLock: the notice waits for it)
                lock (EmuLock) StopFaultedPluginLocked(ex.Message);
                RaiseFaultNotice();
                return false;
            }
        }
    }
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
        RaiseFaultNotice(); // a fault StageBatteryIfChanged recorded under the lock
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
        byte[]? bytes = null;
        try
        {
            lock (EmuLock)
            {
                if (HasBattery)
                {
                    // read first: a plugin whose save RAM fails here is stopped, and the stop has no game left to save
                    try
                    {
                        // as in the save file (the Game Boy's with its cartridge clock)
                        bytes = CartCore is { } k ? k.GetBatteryRam() : (byte[])Nes.Cart!.Mapper.SaveRam.Clone();
                    }
                    catch (PluginFaultException ex) { StopFaultedPluginLocked(ex.Message); } // the plugin's game stops; no bytes
                    if (bytes != null) SaveBattery();
                }
            }
        }
        finally
        {
            _saves.Flush(all: true);
            RaiseFaultNotice();
        }
        return bytes;
    }

    /// <summary>Replaces the battery RAM, persists it and resets the game. Throws if the size does not match, or with the plugin's
    /// fault message when the running game's save RAM failed (the game is stopped then).</summary>
    public void ImportBattery(byte[] data)
    {
        try
        {
            lock (EmuLock)
            {
                try { ImportBatteryLocked(data); }
                catch (PluginFaultException ex) { StopFaultedPluginLocked(ex.Message); throw new InvalidOperationException(ex.Message, ex); }
            }
        }
        finally
        {
            _saves.Flush(all: true);
            RaiseFaultNotice(); // also after a throw: the fault's notice must reach the user whatever the import reports
        }
    }

    /// <summary>Replaces the running game's save with an imported file's bytes (the bulk import, for the file of the game that is running).
    /// The bytes are staged and loaded into RAM under one EmuLock, so neither a write in flight nor the periodic check can put the old RAM
    /// back over the import. Throws, and changes nothing, when the size does not match, or with the plugin's fault message when its save
    /// RAM failed. False when the game has no battery save here.</summary>
    public bool ImportRunningSave(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        bool loaded = false;
        try
        {
            lock (EmuLock)
            {
                if (_saveFile == null || !HasBattery) return false;
                try { ImportBatteryLocked(data); loaded = true; }
                catch (PluginFaultException ex) { StopFaultedPluginLocked(ex.Message); throw new InvalidOperationException(ex.Message, ex); }
            }
        }
        finally
        {
            _saves.Flush(all: true);
            RaiseFaultNotice();
        }
        return loaded;
    }

    void ImportBatteryLocked(byte[] data)
    {
        // HasBattery stops a plugin whose save RAM fails and leaves the notice pending: that, not "no battery save", is the reason
        if (!HasBattery) throw new InvalidOperationException(_faultNotice ?? "The current game has no battery save.");
        if (CartCore is { } k)
        {
            CartridgeSaves.CheckImport(k, data.Length);
            k.LoadBatteryRam(data);
            SaveBattery();
            if (_faultNotice != null) throw new InvalidOperationException(_faultNotice); // SaveBattery stopped the game: nothing to reset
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
