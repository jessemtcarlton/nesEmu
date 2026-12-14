using NesCore;

namespace NesAndroid;

/// <summary>Battery save support: change detection for periodic flushing, import/export helpers.</summary>
public sealed unsafe partial class EmulatorHost
{
    const long BatteryFlushMs = 5000;
    byte[]? _lastSaved;      // snapshot of SaveRam as last written/loaded (EmuLock)
    long _batteryCheck;

    public string SaveDir => _saveDir;
    public bool HasBattery => Nes.Cart is { HasBattery: true };
    /// <summary>Size in bytes of the current cartridge's battery RAM (0 if none).</summary>
    public int BatterySize => Nes.Cart is { HasBattery: true } c ? c.Mapper.SaveRam.Length : 0;
    public string? BatteryFile => _saveFile;

    void SnapshotBattery()
    {
        var cart = Nes.Cart;
        _lastSaved = cart is { HasBattery: true } ? (byte[])cart.Mapper.SaveRam.Clone() : null;
    }

    /// <summary>Called from the emulation thread every frame; writes the .sav only if the RAM changed (checked every few seconds).</summary>
    void BatteryTick()
    {
        long now = Environment.TickCount64;
        if (now - _batteryCheck < BatteryFlushMs) return;
        _batteryCheck = now;
        lock (EmuLock)
        {
            var cart = Nes.Cart;
            if (cart == null || !cart.HasBattery || _saveFile == null) return;
            if (_lastSaved != null && cart.Mapper.SaveRam.AsSpan().SequenceEqual(_lastSaved)) return;
            SaveBattery();
        }
    }

    /// <summary>Flushes and returns a copy of the current battery RAM (null if the game has none).</summary>
    public byte[]? GetBatteryBytes()
    {
        lock (EmuLock)
        {
            if (!HasBattery) return null;
            SaveBattery();
            return (byte[])Nes.Cart!.Mapper.SaveRam.Clone();
        }
    }

    /// <summary>Replaces the battery RAM, persists it and resets the game. Throws if the size does not match.</summary>
    public void ImportBattery(byte[] data)
    {
        lock (EmuLock)
        {
            if (!HasBattery) throw new InvalidOperationException("The current game has no battery save.");
            var ram = Nes.Cart!.Mapper.SaveRam;
            if (data.Length != ram.Length) throw new InvalidDataException($"Size mismatch: file is {data.Length} bytes, this game needs {ram.Length}.");
            Array.Copy(data, ram, ram.Length);
            SaveBattery();
            Nes.Reset();
            ResetRewind();
        }
    }

    /// <summary>Re-reads the current game's .sav from disk (after a bulk import) and resets. Returns false if nothing was loaded.</summary>
    public bool ReloadBatteryFromDisk()
    {
        lock (EmuLock)
        {
            var cart = Nes.Cart;
            if (cart == null || !cart.HasBattery || _saveFile == null || !File.Exists(_saveFile)) return false;
            var sav = File.ReadAllBytes(_saveFile);
            if (sav.Length != cart.Mapper.SaveRam.Length) return false;
            Array.Copy(sav, cart.Mapper.SaveRam, sav.Length);
            SnapshotBattery();
            Nes.Reset();
            ResetRewind();
            return true;
        }
    }
}
