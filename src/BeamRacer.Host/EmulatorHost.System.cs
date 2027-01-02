using GbaCore;
using GbCore;
using GwCore;
using MdCore;
using NesCore;
using NesCore.Display;
using NesCore.MemoryCards;
using NesCore.Systems;
using PceCore;
using PmCore;
using Ps1Core;
using SmsCore;
using SnesCore;
using VbCore;

namespace NesEmu;

// The running console: the NES, the Game Boy, the Super NES, the Game Boy Advance, the Sega 8-bit, the Virtual Boy, the
// Pokémon Mini or the Game & Watch core (one instance of each,
// reused from game to game), and what the host does differently for the cartridge consoles other than the NES: loading, the picture's size, input
// frames, battery saves (with the Game Boy's cartridge clock). NES-only features keep using Nes directly and check NesActive; the
// shared ones go through Core.
public sealed partial class EmulatorHost
{
    /// <summary>The Game Boy / Game Boy Color core.</summary>
    public readonly GameBoy Gb = new();
    /// <summary>The Super NES core.</summary>
    public readonly Snes Snes = new();
    /// <summary>The Game Boy Advance core.</summary>
    public readonly Gba Gba = new();
    /// <summary>The SG-1000 / Master System / Game Gear core.</summary>
    public readonly Sms Sms = new();
    /// <summary>The Virtual Boy core.</summary>
    public readonly Vb Vb = new();
    /// <summary>The Pokémon Mini core.</summary>
    public readonly Pm Pm = new();
    /// <summary>The Game &amp; Watch core.</summary>
    public readonly Gw Gw = new();
    /// <summary>The Mega Drive / Genesis core.</summary>
    public readonly Md Md = new();
    /// <summary>The PC Engine / TurboGrafx-16 / SuperGrafx core.</summary>
    public readonly Pce Pce = new();
    /// <summary>The core of the loaded game (<see cref="Nes"/> until another console's game is opened). Written under EmuLock.</summary>
    volatile IConsoleCore _core;
    /// <summary>Reused run-ahead snapshot for cores other than the NES (which keeps its own).</summary>
    readonly MemoryStream _aheadState = new();
    /// <summary>The ROM image of a game on another console than the NES as loaded (unzipped, patched): what RetroAchievements
    /// hashes, netplay announces and a movie render reloads.</summary>
    byte[]? _gameImage;
    /// <summary>The GBA BIOS the running game was started with (null: the built-in one), for a movie render's copy of the console.</summary>
    byte[]? _gbaBios;
    /// <summary>The same for the Pokémon Mini.</summary>
    byte[]? _pmBios;
    /// <summary>Battery RAM as last written to the save file (EmuLock): the Game Boy's clock alone does not make a save due.</summary>
    byte[]? _cartSaved;
    /// <summary>The layout of the Sega CD save on disk (EmuLock): a write in another layout keeps the old file as .bak.</summary>
    readonly NesCore.Sync.SaveLayoutGuard _cartLayout = MegaCd.NewLayoutGuard();

    /// <summary>Game Boy model for the next Game Boy game (Emulation settings).</summary>
    public volatile GbModel GbModelSetting = GbModel.Auto;
    /// <summary>Optional boot ROM files (Emulation settings; null = start the game directly, the default).</summary>
    public volatile string? GbBootRomDmg, GbBootRomCgb;
    /// <summary>Without an original boot ROM for the model: run BeamRacer's own boot program (true) or start the game directly.</summary>
    public volatile bool GbBootIntro;
    /// <summary>Super NES video standard for the next Super NES game: null = the cartridge's (Emulation settings).</summary>
    public bool? SnesRegionSetting;
    /// <summary>Sega 8-bit consoles for the next game (Emulation settings): the video standard (null = by the game), the console's
    /// region (null = by the game, true = Japanese, false = export) and the FM sound unit on Japanese Master Systems.</summary>
    public bool? SmsPalSetting, SmsJapanSetting;
    public bool SmsFmSetting = true;
    /// <summary>The Light Phaser is plugged into a Master System's port A (aimed with the mouse, as the NES Zapper).</summary>
    public volatile bool SmsPhaserSetting;
    /// <summary>How the Virtual Boy's two eyes are shown (Emulation &gt; Virtual Boy; <see cref="SetVbDisplayMode"/>).</summary>
    public StereoView VbDisplayModeSetting { get; private set; } = StereoView.Anaglyph;
    /// <summary>Mega Drive settings for the next game (Emulation settings): the console's region (null = by the game), six-button
    /// pads (else three-button ones, for the few games that misread a six-button pad).</summary>
    public MdRegion? MdRegionSetting;
    public bool MdSixButtonSetting = true;
    /// <summary>Mega Drive sound (applies at once; changes only the sound, not the game): the Model 1 output low-pass and the
    /// YM2612's DAC "ladder effect".</summary>
    public volatile bool MdLowPassSetting = true, MdLadderSetting = true;
    /// <summary>PC Engine settings for the next game (Emulation settings): the console's region (null = by the game's name, true =
    /// TurboGrafx-16, false = PC Engine), the multitap (five pads) and six-button pads (Avenue Pad 6) for every player.</summary>
    public bool? PceTurboGrafxSetting;
    public bool PceMultitapSetting = true, PceSixButtonSetting;

    /// <summary>The running core.</summary>
    public IConsoleCore Core => _core;
    /// <summary>The running core when it is a cartridge console other than the NES, else null.</summary>
    ICartridgeCore? CartCore => _core as ICartridgeCore;
    /// <summary>The NES core is the running one (NES-only menus and tools apply).</summary>
    public bool NesActive => ReferenceEquals(_core, Nes);
    /// <summary>A Game Boy / Color game is running.</summary>
    public bool GbActive => ReferenceEquals(_core, Gb);
    /// <summary>A Super NES game is running.</summary>
    public bool SnesActive => ReferenceEquals(_core, Snes);
    /// <summary>A Game Boy Advance game is running.</summary>
    public bool GbaActive => ReferenceEquals(_core, Gba);
    /// <summary>An SG-1000, Master System or Game Gear game is running.</summary>
    public bool SmsActive => ReferenceEquals(_core, Sms);
    /// <summary>A Virtual Boy game is running.</summary>
    public bool VbActive => ReferenceEquals(_core, Vb);
    /// <summary>A Pokémon Mini game is running.</summary>
    public bool PmActive => ReferenceEquals(_core, Pm);
    /// <summary>A Game &amp; Watch program is running.</summary>
    public bool GwActive => ReferenceEquals(_core, Gw);
    /// <summary>A Mega Drive or 32X game is running (the 32X is the Mega Drive core with its add-on).</summary>
    public bool MdActive => ReferenceEquals(_core, Md);
    /// <summary>A PC Engine or SuperGrafx game is running.</summary>
    public bool PceActive => ReferenceEquals(_core, Pce);
    /// <summary>The running console.</summary>
    public ConsoleSystem RunningSystem => _core.System;
    /// <summary>The running game's ROM image as loaded (what RetroAchievements hashes), or null.</summary>
    public byte[]? GameImage => NesActive ? Nes.Cart?.Image : _gameImage;
    /// <summary>Width and height of the running console's picture as the window shows it (the top-left of <see cref="Front"/>;
    /// the Super NES's low-resolution size, its hi-res frames go through the HD picture).</summary>
    public (int Width, int Height) FrameSource => _glassesShown.W > 0 && (NesActive || SmsActive) ? _glassesShown : CoreSource;

    /// <summary>The console's own picture size, before a 3-D view of a glasses game (recordings record the console's frames).</summary>
    public (int Width, int Height) CoreSource
    {
        get
        {
            if (NesActive) return (Ppu.Width, Ppu.Height);
            var c = _core;
            if (c.System != ConsoleSystem.SuperNes && !RomFiles.HasWidePicture(c.System) && !(c is PluginConsoleCore && (c.FrameWidth > Ppu.Width || c.FrameHeight > Ppu.Height)))
                return (c.FrameWidth, c.FrameHeight);
            int h = c.FrameHeight;
            return (Ppu.Width, h > Ppu.Height ? h / 2 : h);
        }
    }

    /// <summary>The display options for the running console's picture (<see cref="DisplayOptions.ForSystem"/>).</summary>
    public DisplayOptions OptionsForRunning(DisplayOptions o)
    {
        ArgumentNullException.ThrowIfNull(o);
        var (w, h) = FrameSource;
        return o.ForSystem(RunningSystem, w, h).Widened(PictureWiden);
    }

    /// <summary>Frames since the running console was switched on (autofire phase, OSD frame counter).</summary>
    internal long FrameCounter => CartCore is { } c ? c.FrameCount : Nes.Ppu.FrameCount;

    /// <summary>The NES debugger while the NES runs (another console's game never stops in it).</summary>
    Debugger? NesDebugger => NesActive ? Nes.Debugger : null;

    /// <summary>The Game Boy's DMG colours (Display settings): classic green or greyscale.</summary>
    public void SetGbPalette(bool classicGreen) { lock (EmuLock) Gb.DmgPalette = classicGreen ? GbPpu.ClassicGreen : GbPpu.Greyscale; }

    /// <summary>Copies the running core's picture into <see cref="Front"/> (call under FrontLock). A Super NES hi-res or interlaced
    /// frame also fills the HD picture at twice the size (the renderers show it instead of <see cref="Front"/>).</summary>
    void CopyCoreFrame()
    {
        CopyShownFrame();
        PublishVr(); // EmulatorHost.Stereo.cs
    }

    void CopyShownFrame()
    {
        HdShownNarrow = (0, 0); // set again below while a narrow artwork's HD picture is shown
        FrontFrameNumber = Interlocked.Read(ref FramesRun); // the signal stage's frame (EmulatorHost.Display.cs)
        if (CopyGlassesFrame()) return; // a 3-D glasses game in a 3-D view (EmulatorHost.Stereo.cs)
        if (NesActive)
        {
            Buffer.BlockCopy(Nes.Ppu.FrameBuffer, 0, Front, 0, Front.Length * 4);
            CopyFrontExtras();
            return;
        }
        FrontIdxValid = false;
        var c = _core;
        int w = c.FrameWidth, h = c.FrameHeight;
        if (c.System == ConsoleSystem.SuperNes || (c is PluginConsoleCore && w == 512)) // a plugin's 512-wide picture as the Super NES's
        {
            var front = System.Runtime.InteropServices.MemoryMarshal.Cast<int, uint>(Front.AsSpan());
            FrontFrame.CopyHalf(c.FrameBuffer, w, h, front);
            if (w > Ppu.Width || h > Ppu.Height)
            {
                const int Hw = Ppu.Width * 2, Hh = Ppu.Height * 2;
                if (HdFront.Length != Hw * Hh) HdFront = new uint[Hw * Hh];
                FrontFrame.CopyDouble(c.FrameBuffer, w, h, HdFront);
                HdW = Hw; HdH = Hh; HdScale = 2; HdValid = true; HdIsConsolePicture = true;
            }
            else if (!PublishTileHd() && !PublishHiRes(c, w, h)) HdValid = false; // an HD pack's picture (EmulatorHost.HdTiles.cs), high-resolution Mode 7 (EmulatorHost.HiRes.cs)
            return;
        }
        if (RomFiles.HasWidePicture(c.System) || (c is PluginConsoleCore && (w > Ppu.Width || h > Ppu.Height))) // and a 320-wide one as the Mega Drive's
        {
            // the front holds the picture at 256 wide (filters, thumbnails, recordings); a 320-wide or double-resolution one is
            // shown sharp through the HD path at its own resolution (320 texels across 256 front pixels)
            var front = System.Runtime.InteropServices.MemoryMarshal.Cast<int, uint>(Front.AsSpan());
            FrontFrame.CopyNarrow(c.FrameBuffer, w, h, front);
            if (PublishTileHd()) return; // an HD pack's picture (EmulatorHost.HdTiles.cs): Mega Drive, PC Engine
            if (PublishHiResWide(c, w, h)) return; // the PlayStation's internal resolution (EmulatorHost.HiRes.cs)
            if (w > Ppu.Width || h > Ppu.Height)
            {
                int hh = FrontFrame.HdRows(h);
                if (HdFront.Length != w * hh) HdFront = new uint[w * hh];
                FrontFrame.CopyWide(c.FrameBuffer, w, h, HdFront);
                HdW = w; HdH = hh; HdScale = hh / Ppu.Height; HdValid = true; HdIsConsolePicture = true;
            }
            else HdValid = false;
            return;
        }
        if (w > Ppu.Width)
        {
            // the Virtual Boy's 384 / 768-pixel lines: squeezed into Front (the scanline and CRT filters draw that, one scanline
            // per console line) and exact at 3x in the HD picture, which the renderers draw over the same area; a Game & Watch
            // unit's artwork brings its own HD picture, resampled from the full-size pictures (GwArtwork)
            const int Hw = FrontFrame.MaxWideWidth, Hh = Ppu.Height * FrontFrame.WideScale;
            if (HdFront.Length != Hw * Hh) HdFront = new uint[Hw * Hh];
            var front = System.Runtime.InteropServices.MemoryMarshal.Cast<int, uint>(Front.AsSpan());
            var artHd = ReferenceEquals(c, Gw) ? Gw.ArtworkHd : null;
            FrontFrame.SqueezeWide(c.FrameBuffer, w, h, front, artHd != null ? default : HdFront);
            if (artHd != null) artHd.AsSpan(0, Math.Min(artHd.Length, HdFront.Length)).CopyTo(HdFront);
            HdW = Hw; HdH = Hh; HdScale = FrontFrame.WideScale; HdValid = true; HdIsConsolePicture = true;
            return;
        }
        FrontFrame.Copy(c.FrameBuffer, w, h, Front);
        // a narrow Game & Watch unit's artwork (Multi Screen, 194 wide) brings an HD picture at 3x its own size: placed where the
        // front's columns are, the renderers show it sharp at the picture's aspect
        if (ReferenceEquals(c, Gw) && Gw.ArtworkHd is { } narrowHd)
        {
            const int Hw = FrontFrame.MaxWideWidth, Hh = Ppu.Height * FrontFrame.WideScale;
            if (HdFront.Length != Hw * Hh) HdFront = new uint[Hw * Hh];
            var placed = FrontFrame.PlaceNarrowHd(narrowHd, Gw.ArtworkHdWidth, HdFront);
            if (placed.H > 0)
            {
                HdW = Hw; HdH = Hh; HdScale = FrontFrame.WideScale; HdValid = true; HdIsConsolePicture = true;
                HdShownNarrow = placed;
                return;
            }
        }
        if (!PublishTileHd() && !PublishHiRes(c, w, h)) HdValid = false; // an HD pack's picture (EmulatorHost.HdTiles.cs), high-resolution rotation (EmulatorHost.HiRes.cs)
    }

    /// <summary>Emulation &gt; Virtual Boy: how the two eyes are shown. The running picture is composed again at once (so a paused
    /// game shows it); a recording ends when the picture's size changes (it cannot change size halfway).</summary>
    public void SetVbDisplayMode(StereoView mode)
    {
        bool resized;
        lock (EmuLock)
        {
            VbDisplayModeSetting = mode;
            int before = Vb.FrameWidth;
            Vb.DisplayMode = mode;
            resized = Vb.FrameWidth != before;
            if (Vb.IsLoaded)
            {
                Vb.Vip.Compose(Vb.FrameBuffer, mode);
                if (VbActive) lock (FrontLock) CopyCoreFrame();
            }
        }
        if (resized && VbActive && RecordingVideo) EndVideo("The Virtual Boy's picture changed size");
    }

    /// <summary>Host input as the running core takes it. The NES gets every device. The other consoles' samplers fill the pad
    /// bytes with the core's own frame (<see cref="Input.Apply"/>): the Game Boy pad 1 (turbo pressed into its buttons here, so
    /// movies and netplay carry plain buttons), the Super NES pads 1-2 in bytes 0-3, the GBA's pad in bytes 0-1; plus the reset /
    /// power flags. The Sega consoles read the NES pad bindings (B = 1, A = 2, Start = Pause / Start) and the Zapper as the Light
    /// Phaser (<see cref="SegaInput"/>); the Pokémon Mini the NES pad 1 bindings (A, B, Select = C, Start = power) and the shake
    /// hotkey as its shock sensor, which <see cref="Input.Apply"/> sends as the microphone flag (<see cref="PmNesPad"/>); the Game &amp;
    /// Watch the NES pad 1 bindings too (A = Action, B = Time, Start = Game A, Select = Game B, Turbo B = Alarm: <see cref="GwNesPad"/>).</summary>
    PortInput ForCore(in PortInput p) => NesActive ? p : WithDevices(WithTail(ForCoreBase(p))); // keys and media commands: EmulatorHost.Keyboard.cs; devices: EmulatorHost.Devices.cs

    PortInput ForCoreBase(in PortInput p)
    {
        if (NesActive) return p;
        var q = p;
        if (GbActive)
        {
            q.BakeTurbo(Gb.FrameCount);
            var frame = new PortInput { Pad1 = q.Pad1, Flags = q.Flags }.ToFrame();
            AddTilt(ref frame); // MBC7: the accelerometer travels in bytes 1-4 (EmulatorHost.Sensors.cs)
            return PortInput.FromFrame(frame);
        }
        if (PceActive) return new PortInput { Pad1 = q.Pad1, Pad2 = q.Pad2, Pad3 = q.Pad3, Pad4 = q.Pad4, Turbo = q.Turbo, TurboPeriod = q.TurboPeriod, ZapperX = q.ZapperX, ZapperY = q.ZapperY, Paddle = q.Paddle, PowerPad = (byte)q.PowerPad, Flags = (byte)(q.Flags & (PortInput.FlagReset | PortInput.FlagPower)), Tail = q.Tail }; // the tail: the CD's media commands, the mouse
        if (SnesActive || MdActive || SaturnActive) return new PortInput { Pad1 = q.Pad1, Pad2 = q.Pad2, Pad3 = q.Pad3, Pad4 = q.Pad4, Flags = q.Flags, Tail = q.Tail }; // the tail: the Sega CD's and the Saturn's media commands
        if (_core is PluginConsoleCore pc) return PluginFrame(pc.Platform, q);
        if (TownsActive) return TownsFrame(q); // pads, the mouse, keys: EmulatorHost.FmTowns.cs
        if (Ps1Active) return Ps1PadFrame.Frame(q); // the PlayStation's pads and sticks (Input.Apply, InputSampler.Ps1Pads)
        if (N64Active) return N64Frame(q); // the four pads and sticks (EmulatorHost.Nintendo64.cs)
        if (SmsActive)
        {
            q.BakeTurbo(Sms.FrameCount);
            return SegaInput.FromNesPads(q, SmsPhaserSetting && Sms.Model != SmsModel.GameGear);
        }
        if (PmActive)
        {
            q.BakeTurbo(Pm.FrameCount);
            return PmNesPad.FromNesPads(q, (q.Flags & PortInput.FlagMic) != 0);
        }
        if (GwActive) return GwNesPad.FromNesPads(q, Gw.FrameCount);
        return new PortInput { Pad1 = q.Pad1, Pad2 = q.Pad2, Flags = q.Flags, Tail = q.Tail }; // the tail: a computer's keys, a media command
    }

    /// <summary>Applies a frame of input to the running core (EmuLock).</summary>
    void ApplyCoreInput(in PortInput p)
    {
        if (NesActive) { Nes.ApplyInput(p); return; }
        // the callers pass frames ForCore has made; the Sega, Pokémon Mini, Game & Watch and plugin conversions (NES pad bits to
        // the console's) must not run twice
        var f = (SmsActive || PmActive || GwActive || PluginActive || TownsActive || Ps1Active || N64Active ? p : ForCoreBase(p)).ToFrame(); // not ForCore: a movie's keys must not be replaced by live ones
        InputDisplay.NoteApplied(f); // the NES keeps its own (Nes.LastInput)
        _core.ApplyInput(f);
    }

    /// <summary>The boot ROM to run for a Game Boy cartridge (by the model it will run on): the user's original if one is set,
    /// else, with <see cref="GbBootIntro"/>, a verified original found in the library folders (the model's own first) or
    /// BeamRacer's own, else null (start the game directly).</summary>
    byte[]? GbBootRomFor(GbModel model, bool cartSupportsCgb)
    {
        bool cgb = model == GbModel.Cgb || (model == GbModel.Auto && cartSupportsCgb);
        var path = cgb ? GbBootRomCgb : GbBootRomDmg;
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return GbBootIntro ? NesCore.Firmware.FirmwareIndex.Current.ReadVerified("gb", cgb ? "cgb" : "dmg", cgb ? ["CGB", "AGB", "CGB0"] : ["DMG", "DMG0", "SGB", "SGB2"])
                ?? GbBootRoms.For(model, cartSupportsCgb) : null;
        var data = File.ReadAllBytes(path);
        if (data.Length != (cgb ? 0x900 : 0x100))
            throw new InvalidDataException($"The {(cgb ? "Game Boy Color" : "Game Boy")} boot ROM must be {(cgb ? 2304 : 256)} bytes: {Path.GetFileName(path)}");
        return data;
    }

    /// <summary>Opens a game of a cartridge console other than the NES (LoadRom picks this by <see cref="RomFiles.Detect(string)"/>).
    /// Throws on failure (a Super NES game that needs an enhancement chip: <see cref="SnesUnsupportedChipException"/>; a GBA game
    /// in "Original BIOS only" mode without one: <see cref="GbaBiosMissingException"/>, a Pokémon Mini game likewise:
    /// <see cref="PmBiosMissingException"/>); the running game is untouched then.</summary>
    void LoadCartridgeGame(ConsoleSystem system, string path, string? patchPath)
    {
        if (RomFiles.IsCommodore(system)) { InstallCbm(system, path, patchPath); return; } // programs, disks, tapes: EmulatorHost.Commodore.cs
        if (system == ConsoleSystem.Atari8Bit) { InstallA8(path, patchPath); return; } // EmulatorHost.Atari8.cs
        if (RomFiles.IsMsx(system)) { InstallMsx(system, path, patchPath); return; } // cartridges, tapes, disks: EmulatorHost.Msx.cs
        if (system == ConsoleSystem.SegaCd) { InstallMcd(path); return; } // a disc (no patches): EmulatorHost.SegaCd.cs
        if (system == ConsoleSystem.PcEngineCd) { InstallPceCd(path); return; } // a disc on BeamRacer's System Card: EmulatorHost.PceCd.cs
        if (system == ConsoleSystem.FmTowns) { InstallTowns(path, null); return; } // CD and floppy images: EmulatorHost.FmTowns.cs
        if (system == ConsoleSystem.PlayStation) { InstallPs1(path); return; } // a disc on the user's BIOS: EmulatorHost.PlayStation.cs
        if (system == ConsoleSystem.Saturn) { InstallSaturn(path); return; } // a disc on the user's BIOS: EmulatorHost.Saturn.cs
        if (system == ConsoleSystem.Music) { InstallMusic(path); return; } // music rips and playlists: EmulatorHost.Music.cs
        var file = RomImage.Read(File.ReadAllBytes(path), path, RomFiles.Extensions(system), patchPath == null ? null : File.ReadAllBytes(patchPath),
            patchPath == null ? null : Path.GetFileName(patchPath), system == ConsoleSystem.SuperNes);
        switch (system)
        {
            case ConsoleSystem.SuperNes:
                InstallSnes(file.Image, SnesRegionSetting, path, patchPath, null, file.PatchStatus);
                break;
            case ConsoleSystem.GameBoyAdvance:
                InstallGba(file.Image, GbaBiosFile.ForGame(path), path, patchPath, null, file.PatchStatus);
                break;
            case ConsoleSystem.Sg1000:
            case ConsoleSystem.MasterSystem:
            case ConsoleSystem.GameGear:
                InstallSms(file.Image, system, Path.GetFileName(path), path, patchPath, null, file.PatchStatus);
                break;
            case ConsoleSystem.VirtualBoy:
                InstallVb(file.Image, path, patchPath, null, file.PatchStatus);
                break;
            case ConsoleSystem.PokemonMini:
                InstallPm(file.Image, PmBios.ForGame(path), path, patchPath, null, file.PatchStatus);
                break;
            case ConsoleSystem.GameAndWatch:
                InstallGw(file.Image, path, patchPath, null, file.PatchStatus);
                break;
            case ConsoleSystem.Nintendo64:
                InstallN64(file.Image, path, patchPath, null, file.PatchStatus); // EmulatorHost.Nintendo64.cs
                break;
            case ConsoleSystem.MegaDrive:
            case ConsoleSystem.Sega32X:
                InstallMd(file.Image, Path.GetFileName(path), path, patchPath, null, file.PatchStatus);
                break;
            case ConsoleSystem.PcEngine:
            case ConsoleSystem.SuperGrafx:
                InstallPce(file.Image, system == ConsoleSystem.SuperGrafx, Path.GetFileName(path), path, patchPath, null, file.PatchStatus);
                break;
            case ConsoleSystem.Vic20:
            case ConsoleSystem.Commodore64:
            case ConsoleSystem.Atari8Bit:
            case ConsoleSystem.Msx:
            case ConsoleSystem.Msx2:
            case ConsoleSystem.SegaCd:
            case ConsoleSystem.PcEngineCd:
                break; // read above (EmulatorHost.Commodore.cs, EmulatorHost.Msx.cs, EmulatorHost.SegaCd.cs, EmulatorHost.Atari8.cs)
            default:
                var model = GbModelSetting;
                InstallGameBoy(file.Image, model, GbBootRomFor(model, GbCartridgeHeader.Parse(file.Image).SupportsCgb), path, patchPath, null, file.PatchStatus);
                break;
        }
    }

    /// <summary>Starts a Game Boy game; <paramref name="path"/> null with <paramref name="ephemeralName"/>: a game from a netplay
    /// host for the session only (EmulatorHost.NetplayGame.cs).</summary>
    void InstallGameBoy(byte[] image, GbModel model, byte[]? boot, string? path, string? patchPath, string? ephemeralName, string? patchStatus) =>
        InstallCartCore(Gb, () => { Gb.RequestedModel = model; Gb.Load(image, boot); }, image, path, patchPath, ephemeralName, patchStatus);

    /// <summary>Starts a Super NES game (<paramref name="pal"/>: the video standard, null = the cartridge's).</summary>
    /// <summary><paramref name="netplay"/>: a joiner's game runs without its MSU-1 files (EmulatorHost.NetplayGame.cs: the host's
    /// game has none, and netplay can't check that both players have the same files).</summary>
    void InstallSnes(byte[] image, bool? pal, string? path, string? patchPath, string? ephemeralName, string? patchStatus, bool netplay = false)
    {
        // a Sufami Turbo or Satellaview game: its BIOS and slot B game (EmulatorHost.SnesAddOn.cs); slot B stays empty in netplay
        var (bios, slotB, slotBName) = SnesAddOnFor(image, path, ephemeralName == null);
        InstallCartCore(Snes, () =>
        {
            Snes.RegionOverride = pal; Snes.AddOnBios = bios; Snes.SufamiSlotB = slotB;
            Snes.MsuMedia = netplay || path == null ? null : SnesMsuMedia.ForPath(path); // the MSU-1 files beside the game (SnesCore/SnesMsuMedia.cs)
            Snes.Load(image);
            if (Snes.MsuMedia?.Refusal is { } refusal) Notice?.Invoke(refusal); // an MSU-1 file too big to read (SnesCore/SnesMsuMedia.cs)
            _slotBName = slotB == null ? null : slotBName;
        }, image, path, patchPath, ephemeralName, patchStatus);
    }

    /// <summary>Starts an SG-1000, Master System or Game Gear game. <paramref name="regionName"/>: the file name the region rules
    /// read (No-Intro tags such as "(Japan)" or "(Europe)").</summary>
    void InstallSms(byte[] image, ConsoleSystem system, string? regionName, string? path, string? patchPath, string? ephemeralName, string? patchStatus)
    {
        var model = SegaInput.ModelOf(system);
        bool? pal = SmsPalSetting, japan = SmsJapanSetting;
        bool fm = SmsFmSetting;
        InstallCartCore(Sms, () => { Sms.PalOverride = pal; Sms.JapaneseOverride = japan; Sms.FmUnit = fm; Sms.Load(image, model, regionName); },
            image, path, patchPath, ephemeralName, patchStatus);
    }

    /// <summary>Starts a Virtual Boy game in the display mode of <see cref="VbDisplayModeSetting"/>.</summary>
    void InstallVb(byte[] image, string? path, string? patchPath, string? ephemeralName, string? patchStatus)
    {
        var mode = VbDisplayModeSetting;
        InstallCartCore(Vb, () => { Vb.DisplayMode = mode; Vb.Load(image); }, image, path, patchPath, ephemeralName, patchStatus);
    }

    /// <summary>Starts a Pokémon Mini game with a BIOS image (null: the built-in one).</summary>
    void InstallPm(byte[] image, byte[]? bios, string? path, string? patchPath, string? ephemeralName, string? patchStatus)
    {
        HookPmRumble(); // EmulatorHost.PokemonMini.cs
        InstallCartCore(Pm, () => { Pm.OriginalBios = bios; Pm.Load(image); }, image, path, patchPath, ephemeralName, patchStatus);
        lock (EmuLock) _pmBios = bios;
    }

    /// <summary>Starts a Game &amp; Watch program (no BIOS, no battery: the unit forgets everything when its batteries come out), with
    /// the unit's artwork when its .mgw package is found (EmulatorHost.GameAndWatch.cs).</summary>
    void InstallGw(byte[] image, string? path, string? patchPath, string? ephemeralName, string? patchStatus)
    {
        var art = FindGwArtwork(image, path);
        InstallCartCore(Gw, () => Gw.Load(image, art), image, path, patchPath, ephemeralName, patchStatus);
        if (GwArtworkMapped) Notice?.Invoke(GwArtworkStatus); // a game without a map shows the grid without a word
    }

    /// <summary>Starts a Mega Drive game. <paramref name="regionName"/>: the file name the region rules read when the header allows
    /// several regions. The image is kept as the 68000 sees it (an .smd dump de-interleaved): what RetroAchievements hashes.</summary>
    void InstallMd(byte[] image, string? regionName, string? path, string? patchPath, string? ephemeralName, string? patchStatus)
    {
        var region = MdRegionSetting;
        bool six = MdSixButtonSetting;
        image = MdCartridge.Normalize(image);
        InstallCartCore(Md, () =>
        {
            Md.RegionOverride = region;
            Md.LowPass = MdLowPassSetting;
            Md.Ym.Ladder = MdLadderSetting;
            Md.MarsBiosOverride = null; // the 32X's boot ROMs by the BIOS setting (MarsBiosFile.Mode)
            Md.Load(image, regionName);
            Md.SixButton[0] = Md.SixButton[1] = six;
        }, image, path, patchPath, ephemeralName, patchStatus);
    }

    /// <summary>Starts a PC Engine or SuperGrafx HuCard. <paramref name="regionName"/>: the file name whose tags pick the console
    /// (a "(Japan)" game on a PC Engine, others on a TurboGrafx-16). The image is kept without its copier header and in plain bit
    /// order (<see cref="PceCartridge.Normalize"/>): what RetroAchievements hashes.</summary>
    void InstallPce(byte[] image, bool superGrafx, string? regionName, string? path, string? patchPath, string? ephemeralName, string? patchStatus)
    {
        bool? tg = PceTurboGrafxSetting;
        bool tap = PceMultitapSetting, six = PceSixButtonSetting;
        image = PceCartridge.Normalize(image);
        InstallCartCore(Pce, () =>
        {
            Pce.TurboGrafxOverride = tg;
            Pce.Load(image, superGrafx, regionName);
            Pce.Multitap = tap;
            Array.Fill(Pce.SixButton, six);
        }, image, path, patchPath, ephemeralName, patchStatus);
    }

    /// <summary>Applies the Mega Drive sound settings to the running core (EmuLock taken here).</summary>
    public void ApplyMdSound()
    {
        lock (EmuLock) { Md.LowPass = MdLowPassSetting; Md.Ym.Ladder = MdLadderSetting; }
    }

    /// <summary>Starts a Game Boy Advance game with a BIOS image (null: the built-in one).</summary>
    void InstallGba(byte[] image, byte[]? bios, string? path, string? patchPath, string? ephemeralName, string? patchStatus)
    {
        InstallCartCore(Gba, () => Gba.Load(image, bios), image, path, patchPath, ephemeralName, patchStatus);
        lock (EmuLock) _gbaBios = bios;
        if (Gba.Cart?.Notice is { } n) Notice?.Invoke(n); // hardware the core does not emulate (tilt, solar sensor, rumble...)
    }

    /// <summary>Puts a game into a cartridge console and makes it the running one: <paramref name="load"/> loads it (and throws for a
    /// ROM the core cannot run, before anything else changes).</summary>
    void InstallCartCore(ICartridgeCore core, Action load, byte[] image, string? path, string? patchPath, string? ephemeralName, string? patchStatus)
    {
        LeavingGame(); // EmulatorHost.Close.cs
        EndVideo("The game changed");
        DisconnectNetplay();
        lock (EmuLock)
        {
            StopMovieLocked();
            Tas?.Stop(_core); Tas = null;
            Lua.GameLoading(core.System); // a running script carries on with another game of its system
            SaveBattery();
            core.SampleRate = Nes.Apu.SampleRate;
            load();
            ReleaseCamera();
            if (ReferenceEquals(core, Gb)) AttachSensors(); // camera picture source and tilt (EmulatorHost.Sensors.cs)
            if (NesActive) LeaveNes();
            ReleaseCpuDebugLocked(); // EmulatorHost.CpuDebug.cs: its hooks are on the game going away
            DetachTileHdLocked(); // EmulatorHost.HdTiles.cs: the last game's pack or recording
            _core = core;
            AttachKeyboard();
            AttachDevices(); // EmulatorHost.Devices.cs
            _gameImage = image;
            ResetRewind();
            RomPath = path;
            PatchPath = patchPath;
            EphemeralName = ephemeralName;
            PatchStatus = patchStatus;
            LoadWatch(); // RAM search address list of this game
            LoadCheats(); // and its cheat list, read with its system's codes (EmulatorHost.Cheats.cs)
            LoadCartBattery();
            lock (FrontLock) { Array.Clear(Front); HdValid = false; FrontIdxValid = false; }
            Paused = false;
            Interlocked.Exchange(ref FramesRun, 0);
        }
        _saves.Flush(all: true); // the battery save staged above, written outside EmuLock
        ReloadTileHd(); // the game's HD pack (EmulatorHost.HdTiles.cs)
        RaiseFaultNotice();
        ClearAudio();
        if (ephemeralName == null) AchievementsRomLoaded();
        else Achievements?.UnloadGame();
    }

    /// <summary>Another console's game replaces a NES game (EmuLock): the NES-only sessions end and the NES is left empty.</summary>
    void LeaveNes()
    {
        AttachHdPackLocked(null);
        Nsf?.StopScan(); Nsf = null;
        Nes.Eject();
    }

    /// <summary>A NES game replaces another console's game (EmuLock, before the cartridge goes in).</summary>
    void LeaveCartCore()
    {
        ReleaseCamera();
        ReleaseCpuDebugLocked(); // EmulatorHost.CpuDebug.cs
        _core = Nes;
        AttachKeyboard();
        AttachDevices();
        _gameImage = null; _cartSaved = null; _gbaBios = null; _pmBios = null;
        Md.CloseDiscs(); // a Sega CD game's files
        Snes.CloseMsu(); // a Super NES game's MSU-1 files (SnesCore/SnesMsuMedia.cs)
        DetachTileHdLocked(); // EmulatorHost.HdTiles.cs
        lock (FrontLock) HdValid = false;
    }

    // ------------------------------------------------------------------ battery saves of the other consoles

    /// <summary>Battery save file of a game identity on a system (.srm for the Super NES, .sav for the rest).</summary>
    public static string SavePathFor(string romName, ConsoleSystem system) => Path.Combine(Settings.SaveDir, romName + RomFiles.BatteryExtension(system));

    /// <summary>The running game's battery save file: its own, or for a PlayStation game the shared memory cards when it uses them
    /// (Settings &gt; PlayStation and its own choice in the memory card manager; NesCore/MemoryCards/Ps1CardChoice.cs).</summary>
    string CartSavePath(ConsoleSystem system)
    {
        string own = SavePathFor(RomName, system);
        return system == ConsoleSystem.PlayStation ? Ps1CardChoice.FileFor(own, Ps1SharedCardsSetting, Ps1CardChoiceOf?.Invoke(RomName)) : own;
    }

    /// <summary>Loads the game's save file (RAM; for Game Boy MBC3 cartridges also the clock, which is moved on by the time the
    /// game was off).</summary>
    void LoadCartBattery()
    {
        var c = CartCore!;
        try
        {
            var p = CartSavePath(c.System);
            if (c.HasBattery && RomPath != null && _saves.Read(p) is { } save) // as staged, if a write is pending (the same lock)
            {
                c.LoadBatteryRam(save);
                if (c is GameBoy gb)
                {
                    long saved = gb.BatterySavedUnixTime, now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    if (saved > 0 && now > saved) gb.AdvanceRtc(now - saved);
                }
            }
        }
        catch (IOException) { } // no usable save: the game starts with empty RAM, as without one
        catch (UnauthorizedAccessException) { }
        _cartSaved = c.HasBattery ? (byte[]?)c.BatteryRam?.Clone() : null;
        LoadSlotBBattery();
    }

    /// <summary>Writes the running cartridge's save file (EmuLock or emulation thread).</summary>
    void SaveCartBattery()
    {
        var c = CartCore!;
        SaveCbmMedia();
        SaveSlotBBattery();
        if (!c.HasBattery || RomPath == null || c.GetBatteryRam() is not { } data) return;
        string path = CartSavePath(c.System);
        var copy = (byte[])data.Clone(); // staged: the write happens outside EmuLock, from this copy
        if (c.System == ConsoleSystem.SegaCd) _saves.Stage(path, copy, _cartLayout, (int)MegaCd.LayoutOf(copy));
        else _saves.Stage(path, copy);
        _cartSaved = (byte[]?)c.BatteryRam?.Clone();
    }

    /// <summary>The cartridge RAM changed since the last save.</summary>
    bool CartBatteryChanged() => SlotBChanged()
        || (CartCore is { HasBattery: true } c && c.BatteryRam is { } ram && (_cartSaved == null || !ram.AsSpan().SequenceEqual(_cartSaved)));
}
