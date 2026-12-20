using GbCore;
using NesCore;
using NesCore.Systems;

namespace NesAndroid;

// The running console: the NES or the Game Boy (one instance of each, reused from game to game), and what the host does
// differently for a Game Boy game: loading, the picture's size, input frames, battery saves with the cartridge clock.
// NES-only features keep using Nes directly and check NesActive; the shared ones go through Core.
public sealed unsafe partial class EmulatorHost
{
    /// <summary>The Game Boy / Game Boy Color core.</summary>
    public readonly GameBoy Gb = new();
    /// <summary>The core of the loaded game (<see cref="Nes"/> until a Game Boy game is opened). Written under EmuLock.</summary>
    volatile IConsoleCore _core = null!;
    /// <summary>Reused run-ahead snapshot for cores other than the NES (which keeps its own).</summary>
    readonly MemoryStream _aheadState = new();
    /// <summary>The Game Boy ROM image as loaded (unzipped, patched): what RetroAchievements hashes.</summary>
    byte[]? _gbImage;

    /// <summary>Game Boy model for the next Game Boy game (Emulation settings).</summary>
    public volatile GbModel GbModelSetting = GbModel.Auto;
    /// <summary>Boot ROM copies in the app's files (Emulation settings; null = start the game directly, the default).</summary>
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
    /// <summary>Width and height of the running console's picture (the top-left of the 256x240 picture buffer).</summary>
    public (int Width, int Height) FrameSource => NesActive ? (Ppu.Width, Ppu.Height) : (_core.FrameWidth, _core.FrameHeight);

    /// <summary>The NES debugger while the NES runs (a Game Boy game never stops in it).</summary>
    Debugger? NesDebugger => NesActive ? Nes.Debugger : null;

    /// <summary>The Game Boy's DMG colours (Display settings): classic green or greyscale.</summary>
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
        return data.Length == (cgb ? 0x900 : 0x100) ? data : null; // the settings screen checks the size when it is picked
    }

    /// <summary>Opens a Game Boy / Color game (LoadRom picks this for .gb / .gbc files and zips holding one). Throws on failure;
    /// the running game is untouched then.</summary>
    void LoadGameBoy(byte[] data, string displayName, byte[]? patch, string? patchName, string? ephemeralName, GbModel? gbModel, string? identityName)
    {
        var file = GbRomFile.Read(data, displayName, patch, patchName);
        var header = GbCartridgeHeader.Parse(file.Image);
        var model = gbModel ?? GbModelSetting;
        var boot = GbBootRomFor(model, header.SupportsCgb);
        EndVideo("The game changed");
        DisconnectNetplay();
        lock (EmuLock)
        {
            StopMovieLocked();
            Lua.Stop();
            SaveBattery();
            Gb.RequestedModel = model;
            Gb.SampleRate = Nes.Apu.SampleRate;
            Gb.Load(file.Image, boot); // throws for a ROM it cannot run, before anything else changes
            ReleaseSensors();
            AttachSensors(); // camera picture source (EmulatorHost.Sensors.cs)
            if (NesActive) LeaveNes();
            _core = Gb;
            ApplyDisplay(UserDisplay);
            _gbImage = file.Image;
            _lastRom = ephemeralName == null ? (data, displayName, patch, patchName) : null;
            ResetRewind();
            _input.ReleaseLocks();
            RomName = identityName ?? displayName;
            PatchName = patch != null ? patchName ?? "patch" : null;
            SaveBase = ephemeralName == null ? SaveBaseFor(RomName, PatchName) : null;
            EphemeralName = ephemeralName;
            GameTitle = null;
            FramesRun = 0;
            _saveFile = SaveBase == null ? null : SaveFileFor(SaveBase);
            PatchStatus = file.PatchedWith != null ? "Patched with " + file.PatchedWith : file.PatchWarning != null ? "Patch not applied: " + file.PatchWarning : null;
            LoadWatch();
            LoadGbBattery();
            UserPaused = false;
            Gb.ClearAudioBuffer();
            new Span<uint>(_pix, W * H).Clear();
            _redraw = true;
        }
        AchievementsRomLoaded(ephemeralName == null ? file.Image : null);
    }

    /// <summary>A Game Boy game replaces a NES game (EmuLock): the NES-only sessions end and the NES is left empty.</summary>
    void LeaveNes()
    {
        AttachHdPackLocked(null);
        NsfLeave();
        Nes.Eject();
    }

    /// <summary>A NES game replaces a Game Boy game (EmuLock, before the cartridge goes in).</summary>
    void LeaveGameBoy()
    {
        ReleaseSensors();
        _core = Nes;
        _gbImage = null; _lastSaved = null;
        ApplyDisplay(UserDisplay);
    }

    /// <summary>Copies the Game Boy picture into the top-left of the 256x240 picture buffer (Android byte order), repeating
    /// the last column and row once so filtering at the picture's edge does not blend in black.</summary>
    void ConvertGbFrame()
    {
        int w = _core.FrameWidth, h = _core.FrameHeight;
        var src = _core.FrameBuffer;
        uint* d = _pix;
        for (int y = 0; y <= h && y < H; y++)
        {
            int sy = Math.Min(y, h - 1);
            for (int x = 0; x <= w && x < W; x++)
            {
                uint v = src[sy * w + Math.Min(x, w - 1)];
                d[y * W + x] = 0xFF000000u | (v & 0x0000FF00u) | ((v & 0xFFu) << 16) | ((v >> 16) & 0xFFu);
            }
        }
    }

    // ------------------------------------------------------------------ Game Boy battery saves

    /// <summary>Loads the game's .sav (RAM, and for MBC3 cartridges the clock, which is moved on by the time the game was off).</summary>
    void LoadGbBattery()
    {
        try
        {
            if (Gb.HasBattery && _saveFile != null && File.Exists(_saveFile))
            {
                Gb.LoadBatteryRam(File.ReadAllBytes(_saveFile));
                long saved = Gb.BatterySavedUnixTime, now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                if (saved > 0 && now > saved) Gb.AdvanceRtc(now - saved);
            }
        }
        catch (IOException) { } // no usable save: the game starts with empty RAM, as without one
        catch (UnauthorizedAccessException) { }
        _lastSaved = Gb.HasBattery ? (byte[])Gb.Cart!.Ram.Clone() : null;
    }

    /// <summary>Writes the Game Boy .sav (EmuLock or emulation thread).</summary>
    void SaveGbBattery()
    {
        if (!Gb.HasBattery || _saveFile == null || Gb.GetBatteryRam() is not { } data) return;
        Directory.CreateDirectory(_saveDir);
        NesCore.Sync.SaveSync.WriteAtomic(_saveFile, data);
        _lastSaved = (byte[])Gb.Cart!.Ram.Clone();
    }
}
