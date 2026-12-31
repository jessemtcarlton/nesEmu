using NesCore;
using NesCore.Sync;
using NesCore.Systems;

namespace NesEmu;

/// <summary>Battery save support: change detection for periodic flushing, import/export helpers. The files are written outside
/// EmuLock: the lock stages them (<see cref="SaveBattery"/>) and <see cref="StagedSaves.Flush"/> writes them after it is let go.</summary>
public sealed partial class EmulatorHost
{
    const long BatteryFlushMs = 5000;
    byte[]? _lastSaved;      // snapshot of SaveRam as last staged or loaded (EmuLock)
    long _batteryDue;        // Environment.TickCount64 before which the RAM is not checked again
    /// <summary>The save files staged under EmuLock and not yet written (see <see cref="StagedSaves"/>).</summary>
    readonly StagedSaves _saves; // set in the constructor: its notice is the host's Notice event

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
    /// <summary>The running game's battery save file (.srm for the Super NES, .sav for the rest), or null.</summary>
    public string? BatteryFile => RomPath == null ? null : CartCore != null ? CartSavePath(RunningSystem) : SavePathFor(RomName, RunningSystem);
    /// <summary>The battery save file extension of the running console (".sav", ".srm").</summary>
    public string BatteryExtension => RomFiles.BatteryExtension(RunningSystem);

    void SnapshotBattery()
    {
        var cart = Nes.Cart;
        _lastSaved = cart is { HasBattery: true } ? (byte[])cart.Mapper.SaveRam.Clone() : null;
    }

    /// <summary>Called from the emulation thread every frame, outside EmuLock: writes what is staged, and stages the battery RAM
    /// when it changed (checked every few seconds).</summary>
    internal void BatteryTick()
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

    /// <summary>Stages the battery RAM when it changed since it was last staged or loaded (EmuLock).</summary>
    void StageBatteryIfChanged()
    {
        if (!NesActive) { if (CartBatteryChanged()) SaveBattery(); return; }
        var cart = Nes.Cart;
        if (cart == null || !cart.HasBattery || RomPath == null) return;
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
                    try { bytes = CartCore is { } k ? k.GetBatteryRam() : (byte[])Nes.Cart!.Mapper.SaveRam.Clone(); }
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
            ClearAudio();
            RaiseFaultNotice(); // also after a throw: the fault's notice must reach the user whatever the import reports
        }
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
}
