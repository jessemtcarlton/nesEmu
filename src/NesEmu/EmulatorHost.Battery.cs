using NesCore;

namespace NesEmu;

/// <summary>Battery save support: change detection for periodic flushing, import/export helpers.</summary>
public sealed partial class EmulatorHost
{
    const long BatteryFlushMs = 5000;
    byte[]? _lastSaved;      // snapshot of SaveRam as last written/loaded (EmuLock)
    long _batteryCheck;

    public bool HasBattery => GbActive ? Gb.HasBattery : Nes.Cart is { HasBattery: true };
    /// <summary>Size in bytes of the current cartridge's battery RAM (0 if none).</summary>
    public int BatterySize => GbActive ? (Gb.HasBattery ? Gb.Cart!.Ram.Length : 0) : Nes.Cart is { HasBattery: true } c ? c.Mapper.SaveRam.Length : 0;
    public string? BatteryFile => RomPath == null ? null : SavePathFor(RomName);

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
            if (GbActive) { if (GbBatteryChanged()) SaveBattery(); return; }
            var cart = Nes.Cart;
            if (cart == null || !cart.HasBattery || RomPath == null) return;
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
            return GbActive ? Gb.GetBatteryRam() : (byte[])Nes.Cart!.Mapper.SaveRam.Clone();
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
                // RAM, optionally followed by the 44/48-byte clock block of MBC3 cartridges
                int need = Gb.Cart!.Ram.Length;
                if (data.Length != need && data.Length != need + 44 && data.Length != need + 48)
                    throw new InvalidDataException($"Size mismatch: file is {data.Length} bytes, this game needs {need} (plus 48 with a clock).");
                Gb.LoadBatteryRam(data);
                SaveBattery();
                Gb.Reset();
                ResetRewind();
                ClearAudio();
                return;
            }
            var ram = Nes.Cart!.Mapper.SaveRam;
            if (data.Length != ram.Length) throw new InvalidDataException($"Size mismatch: file is {data.Length} bytes, this game needs {ram.Length}.");
            Array.Copy(data, ram, ram.Length);
            SaveBattery();
            Nes.Reset();
            ResetRewind();
        }
        ClearAudio();
    }
}
