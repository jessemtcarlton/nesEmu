using GbCore;
using NesCore;
using NesCore.Display;
using NesCore.Systems;

namespace NesEmu;

// The running console: the NES or the Game Boy (one instance of each, reused from game to game), and what the host does
// differently for a Game Boy game: loading, the picture's size, input frames, battery saves with the cartridge clock.
// NES-only features keep using Nes directly and check NesActive; the shared ones go through Core.
public sealed partial class EmulatorHost
{
    /// <summary>The Game Boy / Game Boy Color core.</summary>
    public readonly GameBoy Gb = new();
    /// <summary>The core of the loaded game (<see cref="Nes"/> until a Game Boy game is opened). Written under EmuLock.</summary>
    volatile IConsoleCore _core;
    /// <summary>Reused run-ahead snapshot for cores other than the NES (which keeps its own).</summary>
    readonly MemoryStream _aheadState = new();
    /// <summary>The Game Boy ROM image as loaded (unzipped, patched): what RetroAchievements hashes.</summary>
    byte[]? _gbImage;
    /// <summary>Game Boy cartridge RAM as last written to the .sav (EmuLock): the clock alone does not make a save due.</summary>
    byte[]? _gbSaved;

    /// <summary>Game Boy model for the next Game Boy game (Emulation settings).</summary>
    public volatile GbModel GbModelSetting = GbModel.Auto;
    /// <summary>Optional boot ROM files (Emulation settings; null = start the game directly, the default).</summary>
    public volatile string? GbBootRomDmg, GbBootRomCgb;

    /// <summary>The running core (NES or Game Boy).</summary>
    public IConsoleCore Core => _core;
    /// <summary>The NES core is the running one (NES-only menus and tools apply).</summary>
    public bool NesActive => ReferenceEquals(_core, Nes);
    /// <summary>A Game Boy / Color game is running.</summary>
    public bool GbActive => ReferenceEquals(_core, Gb);
    /// <summary>The running console.</summary>
    public ConsoleSystem RunningSystem => _core.System;
    /// <summary>The running game's ROM image as loaded (what RetroAchievements hashes), or null.</summary>
    public byte[]? GameImage => GbActive ? _gbImage : Nes.Cart?.Image;
    /// <summary>Width and height of the running console's picture (the top-left of <see cref="Front"/>).</summary>
    public (int Width, int Height) FrameSource => NesActive ? (Ppu.Width, Ppu.Height) : (_core.FrameWidth, _core.FrameHeight);

    /// <summary>Frames since the running console was switched on (autofire phase, OSD frame counter).</summary>
    long FrameCounter => NesActive ? Nes.Ppu.FrameCount : Gb.FrameCount;

    /// <summary>The NES debugger while the NES runs (a Game Boy game never stops in it).</summary>
    Debugger? NesDebugger => NesActive ? Nes.Debugger : null;

    /// <summary>The Game Boy's DMG colours (Display settings): classic green or greyscale.</summary>
    public void SetGbPalette(bool classicGreen) { lock (EmuLock) Gb.DmgPalette = classicGreen ? GbPpu.ClassicGreen : GbPpu.Greyscale; }

    /// <summary>Copies the running core's picture into <see cref="Front"/> (call under FrontLock).</summary>
    void CopyCoreFrame()
    {
        if (NesActive)
        {
            Buffer.BlockCopy(Nes.Ppu.FrameBuffer, 0, Front, 0, Front.Length * 4);
            CopyFrontExtras();
            return;
        }
        FrontIdxValid = false;
        FrontFrame.Copy(_core.FrameBuffer, _core.FrameWidth, _core.FrameHeight, Front);
    }

    /// <summary>Host input as the running core takes it: the NES gets every device; the Game Boy pad 1 (turbo pressed into its
    /// buttons here, so movies and netplay carry plain buttons) and the reset / power flags.</summary>
    PortInput ForCore(in PortInput p)
    {
        if (NesActive) return p;
        var q = p;
        q.BakeTurbo(Gb.FrameCount);
        var frame = new PortInput { Pad1 = q.Pad1, Flags = q.Flags }.ToFrame();
        AddTilt(ref frame); // MBC7: the accelerometer travels in bytes 1-4 (EmulatorHost.Sensors.cs)
        return PortInput.FromFrame(frame);
    }

    /// <summary>Applies a frame of input to the running core (EmuLock).</summary>
    void ApplyCoreInput(in PortInput p)
    {
        if (NesActive) Nes.ApplyInput(p);
        else _core.ApplyInput(ForCore(p).ToFrame());
    }

    /// <summary>The boot ROM to run for a Game Boy cartridge (by the model it will run on), or null.</summary>
    byte[]? GbBootRomFor(GbModel model, bool cartSupportsCgb)
    {
        bool cgb = model == GbModel.Cgb || (model == GbModel.Auto && cartSupportsCgb);
        var path = cgb ? GbBootRomCgb : GbBootRomDmg;
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        var data = File.ReadAllBytes(path);
        if (data.Length != (cgb ? 0x900 : 0x100))
            throw new InvalidDataException($"The {(cgb ? "Game Boy Color" : "Game Boy")} boot ROM must be {(cgb ? 2304 : 256)} bytes: {Path.GetFileName(path)}");
        return data;
    }

    /// <summary>Opens a Game Boy / Color game (LoadRom picks this for .gb / .gbc files and zips holding one). Throws on failure;
    /// the running game is untouched then.</summary>
    void LoadGameBoy(string path, string? patchPath)
    {
        var file = GbRomFile.Read(File.ReadAllBytes(path), path, patchPath == null ? null : File.ReadAllBytes(patchPath),
            patchPath == null ? null : Path.GetFileName(patchPath));
        var header = GbCartridgeHeader.Parse(file.Image);
        var model = GbModelSetting;
        InstallGameBoy(file, model, GbBootRomFor(model, header.SupportsCgb), path, patchPath, null);
    }

    /// <summary>Starts a Game Boy game (the second half of <see cref="LoadGameBoy"/>); <paramref name="path"/> null with
    /// <paramref name="ephemeralName"/>: a game from a netplay host for the session only (EmulatorHost.NetplayGame.cs).</summary>
    void InstallGameBoy(GbRomFile file, GbModel model, byte[]? boot, string? path, string? patchPath, string? ephemeralName)
    {
        EndVideo("The game changed");
        DisconnectNetplay();
        lock (EmuLock)
        {
            StopMovieLocked();
            Tas?.Stop(Nes); Tas = null;
            Lua.Stop();
            SaveBattery();
            Gb.RequestedModel = model;
            Gb.SampleRate = Nes.Apu.SampleRate;
            Gb.Load(file.Image, boot); // throws for a ROM it cannot run, before anything else changes
            ReleaseCamera();
            AttachSensors(); // camera picture source (EmulatorHost.Sensors.cs)
            if (NesActive) LeaveNes();
            _core = Gb;
            _gbImage = file.Image;
            ResetRewind();
            RomPath = path;
            PatchPath = patchPath;
            EphemeralName = ephemeralName;
            PatchStatus = file.PatchedWith != null ? "Patched with " + file.PatchedWith : file.PatchWarning != null ? "Patch not applied: " + file.PatchWarning : null;
            LoadWatch(); // RAM search address list of this game
            LoadGbBattery();
            lock (FrontLock) { Array.Clear(Front); HdValid = false; FrontIdxValid = false; }
            Paused = false;
            Interlocked.Exchange(ref FramesRun, 0);
        }
        ClearAudio();
        if (ephemeralName == null) AchievementsRomLoaded();
        else Achievements?.UnloadGame();
    }

    /// <summary>A Game Boy game replaces a NES game (EmuLock): the NES-only sessions end and the NES is left empty.</summary>
    void LeaveNes()
    {
        AttachHdPackLocked(null);
        Nsf?.StopScan(); Nsf = null;
        Nes.Eject();
    }

    /// <summary>A NES game replaces a Game Boy game (EmuLock, before the cartridge goes in).</summary>
    void LeaveGameBoy()
    {
        ReleaseCamera();
        _core = Nes;
        _gbImage = null; _gbSaved = null;
    }

    // ------------------------------------------------------------------ Game Boy battery saves

    /// <summary>Loads the game's .sav (RAM, and for MBC3 cartridges the clock, which is moved on by the time the game was off).</summary>
    void LoadGbBattery()
    {
        try
        {
            var p = SavePathFor(RomName);
            if (Gb.HasBattery && RomPath != null && File.Exists(p))
            {
                Gb.LoadBatteryRam(File.ReadAllBytes(p));
                long saved = Gb.BatterySavedUnixTime, now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                if (saved > 0 && now > saved) Gb.AdvanceRtc(now - saved);
            }
        }
        catch (IOException) { } // no usable save: the game starts with empty RAM, as without one
        catch (UnauthorizedAccessException) { }
        _gbSaved = Gb.HasBattery ? (byte[])Gb.Cart!.Ram.Clone() : null;
    }

    /// <summary>Writes the Game Boy .sav (EmuLock or emulation thread).</summary>
    void SaveGbBattery()
    {
        if (!Gb.HasBattery || RomPath == null || Gb.GetBatteryRam() is not { } data) return;
        Directory.CreateDirectory(Settings.SaveDir);
        NesCore.Sync.SaveSync.WriteAtomic(SavePathFor(RomName), data);
        _gbSaved = (byte[])Gb.Cart!.Ram.Clone();
    }

    /// <summary>The cartridge RAM changed since the last save.</summary>
    bool GbBatteryChanged() => Gb.HasBattery && (_gbSaved == null || !Gb.Cart!.Ram.AsSpan().SequenceEqual(_gbSaved));
}
