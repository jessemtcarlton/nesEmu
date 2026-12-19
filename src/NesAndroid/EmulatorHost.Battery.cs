using NesCore;

namespace NesAndroid;

/// <summary>Battery save support: change detection for periodic flushing, import/export helpers.</summary>
public sealed unsafe partial class EmulatorHost
{
    const long BatteryFlushMs = 5000;
    byte[]? _lastSaved;      // snapshot of SaveRam as last written/loaded (EmuLock)
    long _batteryCheck;

    public string SaveDir => _saveDir;
    public bool HasBattery => GbActive ? Gb.HasBattery : Nes.Cart is { HasBattery: true };
    /// <summary>Size in bytes of the current cartridge's battery RAM (0 if none).</summary>
    public int BatterySize => GbActive ? (Gb.HasBattery ? Gb.Cart!.Ram.Length : 0) : Nes.Cart is { HasBattery: true } c ? c.Mapper.SaveRam.Length : 0;
    public string? BatteryFile => _saveFile;

    void SnapshotBattery()
    {
        if (GbActive) { _lastSaved = Gb.HasBattery ? (byte[])Gb.Cart!.Ram.Clone() : null; return; }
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
            if (GbActive)
            {
                // the cartridge clock ticks on its own: only a RAM change makes a save due (the clock is written with it)
                if (Gb.HasBattery && (_lastSaved == null || !Gb.Cart!.Ram.AsSpan().SequenceEqual(_lastSaved))) SaveBattery();
                return;
            }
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
            if (GbActive) return Gb.GetBatteryRam(); // RAM plus the cartridge clock, as in the .sav
            return (byte[])Nes.Cart!.Mapper.SaveRam.Clone();
        }
    }

    /// <summary>Replaces the battery RAM, persists it and resets the game. Throws if the size does not match.</summary>
    public void ImportBattery(byte[] data)
    {
        lock (EmuLock)
        {
            if (!HasBattery) throw new InvalidOperationException("The current game has no battery save.");
            if (GbActive)
            {
                int size = Gb.Cart!.Ram.Length;
                if (data.Length != size && data.Length != size + 44 && data.Length != size + 48)
                    throw new InvalidDataException($"Size mismatch: file is {data.Length} bytes, this game needs {size} (plus 48 with its clock).");
                Gb.LoadBatteryRam(data);
                SaveBattery();
                Gb.Reset();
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

    /// <summary>Re-reads the current game's .sav from disk (after a bulk import) and resets. Returns false if nothing was loaded.</summary>
    public bool ReloadBatteryFromDisk()
    {
        lock (EmuLock)
        {
            if (GbActive)
            {
                if (!Gb.HasBattery || _saveFile == null || !File.Exists(_saveFile)) return false;
                Gb.LoadBatteryRam(File.ReadAllBytes(_saveFile));
                SnapshotBattery();
                Gb.Reset();
                ResetRewind();
                return true;
            }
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
