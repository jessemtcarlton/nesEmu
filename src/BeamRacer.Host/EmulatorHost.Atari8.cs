using AtariCore;
using NesCore.Media;
using NesCore.Systems;

namespace NesEmu;

/// <summary>The Atari 400/800/XL/XE computers (AtariCore Atari8): opening their disks, tapes, programs and cartridges, and their
/// settings.</summary>
public sealed partial class EmulatorHost
{
    /// <summary>The model for the next Atari computer game.</summary>
    public Atari8Model A8ModelSetting = Atari8Model.Xl;
    /// <summary>Video standard: null = by the file's name ("(Europe)" = PAL), else PAL / NTSC.</summary>
    public bool? A8PalSetting;
    /// <summary>Use the user's original OS (and BASIC) when set; else BeamRacer's own OS.</summary>
    public bool A8PreferOriginal;
    /// <summary>The user's original ROMs, or null.</summary>
    public Func<Atari8Roms?>? A8Roms;

    /// <summary>The running Atari computer, or null.</summary>
    public Atari8? A8 => _core as Atari8;
    public bool A8Active => _core is Atari8;

    void InstallA8(string path, string? patchPath) =>
        InstallA8(File.ReadAllBytes(path), path, path, patchPath, patchPath == null ? null : File.ReadAllBytes(patchPath), null);

    void InstallA8(byte[] file, string name, string? path, string? patchPath, byte[]? patch, string? ephemeralName)
    {
        lock (EmuLock) SaveBattery(); // the running game's disk changes are staged first: the overlay read below sees them
        // no siblings when the game has no file here (received over netplay): its name must not be looked up in the folder
        var content = Atari8Content.Open(file, path ?? name, patch, siblings: path != null);
        var m = NewA8(A8ModelSetting, A8PalSetting ?? Atari8Content.IsPalName(name));
        // one message for what this load reports: the status line shows one text, so the notices are joined, not overwritten
        var notices = new List<string>();
        if (content.Media != null && path != null) notices.AddRange(MediaOverlay.LoadAll(Path.Combine(Settings.SaveDir, RomNameFor(path, patchPath)), content.Media, read: _saves.Read));
        InstallCartCore(m, () => content.LoadInto(m), content.Image, path, patchPath, ephemeralName, null);
        notices.AddRange(content.Problems); // a zip cut by its limits: the user is told what was left out
        if (notices.Count > 0) Notice?.Invoke(string.Join(" ", notices));
    }

    Atari8 NewA8(Atari8Model model, bool pal)
    {
        var m = new Atari8(model, pal);
        var roms = A8Roms?.Invoke();
        try { m.SetOriginals(roms?.OsFor(model), roms?.Basic); }
        catch (InvalidDataException) { }
        m.PreferOriginal = A8PreferOriginal;
        return m;
    }

    /// <summary>A copy of the running computer with its game, for rendering a movie.</summary>
    IConsoleCore MakeA8RenderCore(string? rom)
    {
        Atari8 running;
        lock (EmuLock) running = A8 ?? throw new InvalidOperationException("No game loaded");
        if (rom == null) throw new InvalidOperationException("A game received over netplay cannot be rendered");
        var content = Atari8Content.Open(File.ReadAllBytes(rom), rom, PatchPath == null ? null : File.ReadAllBytes(PatchPath));
        var m = NewA8(running.Model, running.Pal);
        m.PreferOriginal = !running.UseBuiltInOs;
        m.SampleRate = 48000;
        content.LoadInto(m);
        return m;
    }
}
