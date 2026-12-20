using NesCore.Systems;
using SnesCore;

namespace NesEmu;

// The Sufami Turbo and Satellaview (Super NES games behind a BIOS cartridge): which BIOS they run on, the Sufami Turbo's
// slot B game and its battery file.
public sealed partial class EmulatorHost
{
    /// <summary>The Sufami Turbo game in slot B (Emulation &gt; Super NES), or null for an empty slot. Read when a Sufami Turbo
    /// game is loaded.</summary>
    public string? SufamiSlotBPath;

    /// <summary>The battery file name of the slot B game in use, and its SRAM as last saved (EmuLock).</summary>
    string? _slotBName;
    byte[]? _slotBSaved;

    /// <summary>Where a Sufami Turbo or BS-X BIOS picked in the menu is kept.</summary>
    public static string AddOnBiosPath(SnesAddOn addOn) => Path.Combine(DataDir, addOn == SnesAddOn.SufamiTurbo ? "STBIOS.bin" : "BS-X.bin");

    /// <summary>Validates a Sufami Turbo or BS-X BIOS cartridge image and keeps it in the settings dir. Throws if it is not one.</summary>
    public static void InstallAddOnBios(SnesAddOn addOn, string file)
    {
        var info = new FileInfo(file);
        var image = info.Length <= 0x200000 ? SnesAddOnBios.Check(addOn, File.ReadAllBytes(file)) : null;
        if (image == null) throw new InvalidDataException($"That file is not the {SnesAddOnBios.Name(addOn)} BIOS cartridge.");
        Directory.CreateDirectory(DataDir);
        File.WriteAllBytes(AddOnBiosPath(addOn), image);
    }

    /// <summary>The add-on options for a Super NES image about to be loaded: the BIOS (null = built-in; throws
    /// <see cref="SnesAddOnBiosMissingException"/> in "original only" mode without one) and the slot B game.</summary>
    (byte[]? Bios, byte[]? SlotB, string? SlotBName) SnesAddOnFor(byte[] image, string? path, bool withSlotB)
    {
        var kind = SnesAddOnBios.Detect(image);
        if (kind == SnesAddOn.None) return (null, null, null);
        var bios = SnesAddOnBios.ForGame(kind, path);
        if (kind != SnesAddOn.SufamiTurbo || !withSlotB || SufamiSlotBPath is not { } b || !File.Exists(b)) return (bios, null, null);
        try
        {
            var slot = RomImage.Read(File.ReadAllBytes(b), b, RomFiles.SuperNesExtensions, stripCopierHeader: true).Image;
            return SufamiTurboBoard.IsGame(slot) ? (bios, slot, RomNameFor(b, null)) : (bios, null, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Notice?.Invoke("Slot B: " + e.Message);
            return (bios, null, null);
        }
    }

    /// <summary>Loads slot B's battery file (after the game's own, EmuLock).</summary>
    void LoadSlotBBattery()
    {
        _slotBSaved = null;
        if (!SnesActive || Snes.SecondBattery is not { } ram || _slotBName == null) return;
        try
        {
            var p = SavePathFor(_slotBName, ConsoleSystem.SuperNes);
            if (File.Exists(p))
            {
                var data = File.ReadAllBytes(p);
                data.AsSpan(0, Math.Min(data.Length, ram.Length)).CopyTo(ram);
            }
        }
        catch (IOException) { } // no usable save: the slot starts empty
        catch (UnauthorizedAccessException) { }
        _slotBSaved = (byte[])ram.Clone();
    }

    /// <summary>Writes slot B's battery file when it changed (EmuLock or emulation thread).</summary>
    void SaveSlotBBattery()
    {
        if (!SnesActive || Snes.SecondBattery is not { } ram || _slotBName == null || EphemeralName != null) return;
        if (_slotBSaved != null && ram.AsSpan().SequenceEqual(_slotBSaved)) return;
        Directory.CreateDirectory(Settings.SaveDir);
        NesCore.Sync.SaveSync.WriteAtomic(SavePathFor(_slotBName, ConsoleSystem.SuperNes), ram);
        _slotBSaved = (byte[])ram.Clone();
    }

    /// <summary>Slot B's SRAM changed since it was saved.</summary>
    bool SlotBChanged() => SnesActive && Snes.SecondBattery is { } ram && _slotBName != null && (_slotBSaved == null || !ram.AsSpan().SequenceEqual(_slotBSaved));
}
