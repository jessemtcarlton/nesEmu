using NesCore;
using NesCore.Systems;

namespace NesEmu;

/// <summary>Battery save support: change detection for periodic flushing, import/export helpers.</summary>
public sealed partial class EmulatorHost
{
    const long BatteryFlushMs = 5000;
    byte[]? _lastSaved;      // snapshot of SaveRam as last written/loaded (EmuLock)
    long _batteryCheck;

    public bool HasBattery => CartCore is { } k ? k.HasBattery : Nes.Cart is { HasBattery: true };
    /// <summary>Size in bytes of the current cartridge's battery RAM (0 if none).</summary>
    public int BatterySize => CartCore is { } k ? (k.HasBattery ? k.BatteryRam?.Length ?? 0 : 0) : Nes.Cart is { HasBattery: true } c ? c.Mapper.SaveRam.Length : 0;
    /// <summary>The running game's battery save file (.srm for the Super NES, .sav for the rest), or null.</summary>
    public string? BatteryFile => RomPath == null ? null : SavePathFor(RomName, RunningSystem);
    /// <summary>The battery save file extension of the running console (".sav", ".srm").</summary>
    public string BatteryExtension => RomFiles.BatteryExtension(RunningSystem);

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
            if (!NesActive) { if (CartBatteryChanged()) SaveBattery(); return; }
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
            return CartCore is { } k ? k.GetBatteryRam() : (byte[])Nes.Cart!.Mapper.SaveRam.Clone();
        }
    }

    /// <summary>Replaces the battery RAM, persists it and resets the game. Throws if the size does not match.</summary>
    public void ImportBattery(byte[] data)
    {
        lock (EmuLock)
        {
            if (!HasBattery) throw new InvalidOperationException("The current game has no battery save.");
            if (CartCore is { } k)
            {
                CartridgeSaves.CheckImport(k, data.Length);
                k.LoadBatteryRam(data);
                SaveBattery();
                k.Reset();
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
