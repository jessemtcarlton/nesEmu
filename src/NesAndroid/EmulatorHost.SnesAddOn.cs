using NesCore.Systems;
using SnesCore;

namespace NesAndroid;

// The Sufami Turbo and Satellaview (Super NES games behind a BIOS cartridge): the imported original BIOSes (kept in the app's
// files like gba_bios.bin), the Sufami Turbo's slot B game (a copy in the app's files) and its battery file.
public sealed unsafe partial class EmulatorHost
{
    string AddOnBiosPath(SnesAddOn addOn) => System.IO.Path.Combine(_saveDir, addOn == SnesAddOn.SufamiTurbo ? "STBIOS.bin" : "BS-X.bin");
    string SlotBPath => System.IO.Path.Combine(_saveDir, "sufami_slot_b.st");
    string SlotBNamePath => System.IO.Path.Combine(_saveDir, "sufami_slot_b.name");

    /// <summary>An original BIOS of the add-on was imported.</summary>
    public bool HasAddOnBios(SnesAddOn addOn) => File.Exists(AddOnBiosPath(addOn));

    /// <summary>Validates and stores a Sufami Turbo or BS-X BIOS cartridge picked by the user. Throws if it is not one.</summary>
    public void SetAddOnBios(SnesAddOn addOn, byte[] data)
    {
        var image = SnesAddOnBios.Check(addOn, data) ?? throw new InvalidDataException($"That file is not the {SnesAddOnBios.Name(addOn)} BIOS cartridge.");
        Directory.CreateDirectory(_saveDir);
        File.WriteAllBytes(AddOnBiosPath(addOn), image);
    }

    /// <summary>The name of the game in slot B, or null when it is empty.</summary>
    public string? SlotBName
    {
        get
        {
            try { return File.Exists(SlotBPath) && File.Exists(SlotBNamePath) ? File.ReadAllText(SlotBNamePath) : null; }
            catch (IOException) { return null; }
        }
    }

    /// <summary>Puts a Sufami Turbo game (a file's bytes, zip or .st) into slot B, or empties it (null). Throws if it is not one.</summary>
    public void SetSlotB(byte[]? data, string? name)
    {
        if (data == null)
        {
            File.Delete(SlotBPath);
            File.Delete(SlotBNamePath);
            return;
        }
        var image = RomImage.Read(data, name ?? "slot b.st", RomFiles.SuperNesExtensions, stripCopierHeader: true).Image;
        if (!SufamiTurboBoard.IsGame(image)) throw new InvalidDataException("That file is not a Sufami Turbo game.");
        Directory.CreateDirectory(_saveDir);
        File.WriteAllBytes(SlotBPath, image);
        File.WriteAllText(SlotBNamePath, System.IO.Path.GetFileNameWithoutExtension(name ?? "Slot B"));
    }

    string? _slotBSave;
    byte[]? _slotBSaved;

    /// <summary>The add-on options for a Super NES image about to be loaded: the BIOS (null = built-in; throws
    /// <see cref="SnesAddOnBiosMissingException"/> in "original only" mode without one) and the slot B game (not in netplay).</summary>
    (byte[]? Bios, byte[]? SlotB, string? SlotBSave) SnesAddOnFor(byte[] image, bool withSlotB)
    {
        var kind = SnesAddOnBios.Detect(image);
        if (kind == SnesAddOn.None) return (null, null, null);
        var bios = SnesAddOnBios.ForGame(kind, null);
        if (kind != SnesAddOn.SufamiTurbo || !withSlotB || SlotBName is not { } name) return (bios, null, null);
        try { return (bios, File.ReadAllBytes(SlotBPath), SaveFileFor(SaveBaseFor(name, null), ConsoleSystem.SuperNes)); }
        catch (IOException) { return (bios, null, null); }
    }

    /// <summary>Loads slot B's battery file (after the game's own, EmuLock).</summary>
    void LoadSlotBBattery()
    {
        _slotBSaved = null;
        if (!SnesActive || Snes.SecondBattery is not { } ram || _slotBSave == null) return;
        try
        {
            if (File.Exists(_slotBSave))
            {
                var data = File.ReadAllBytes(_slotBSave);
                data.AsSpan(0, Math.Min(data.Length, ram.Length)).CopyTo(ram);
            }
        }
        catch (IOException) { } // no usable save: the slot starts empty
        catch (UnauthorizedAccessException) { }
        _slotBSaved = (byte[])ram.Clone();
    }

    /// <summary>Writes slot B's battery file when it changed.</summary>
    void SaveSlotBBattery()
    {
        if (!SnesActive || Snes.SecondBattery is not { } ram || _slotBSave == null) return;
        if (_slotBSaved != null && ram.AsSpan().SequenceEqual(_slotBSaved)) return;
        var copy = (byte[])ram.Clone();
        _saves.Stage(_slotBSave, copy); // written outside EmuLock (EmulatorHost.Battery.cs)
        _slotBSaved = copy;
    }

    bool SlotBChanged() => SnesActive && Snes.SecondBattery is { } ram && _slotBSave != null && (_slotBSaved == null || !ram.AsSpan().SequenceEqual(_slotBSaved));
}
