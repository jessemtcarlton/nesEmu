using Android.Graphics;
using Android.Runtime;
using CommodoreCore;
using FmTownsCore;
using GbaCore;
using GbCore;
using Java.Nio;
using MdCore;
using NesCore;
using NesCore.Display;
using NesCore.MemoryCards;
using NesCore.Music;
using NesCore.Systems;
using PceCore;
using SmsCore;
using SnesCore;
using VbCore;

namespace NesAndroid;

// The running console: the NES, the Game Boy, the Super NES, the Game Boy Advance, the Sega 8-bit, the Virtual Boy, the Pokémon
// Mini or the Game & Watch core (one instance of each,
// reused from game to game), and what the host does differently for the cartridge consoles other than the NES: loading, the picture's size, input
// frames, battery saves (with the Game Boy's cartridge clock). NES-only features keep using Nes directly and check NesActive;
// the shared ones go through Core.
public sealed unsafe partial class EmulatorHost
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
    /// <summary>The Game &amp; Watch core.</summary>
    public readonly GwCore.Gw Gw = new();
    /// <summary>The Mega Drive / Genesis core.</summary>
    public readonly Md Md = new();
    /// <summary>The PC Engine / TurboGrafx-16 / SuperGrafx core.</summary>
    public readonly Pce Pce = new();
    /// <summary>The core of the loaded game (<see cref="Nes"/> until another console's game is opened). Written under EmuLock.</summary>
    volatile IConsoleCore _core = null!;
    /// <summary>Reused run-ahead snapshot for cores other than the NES (which keeps its own).</summary>
    readonly MemoryStream _aheadState = new();
    /// <summary>The ROM image of a game on another console than the NES as loaded (unzipped, patched): what RetroAchievements hashes.</summary>
    byte[]? _gameImage;
    /// <summary>Picture of a Super NES frame at the low resolution (ARGB), before the byte-order swap into the picture buffer.</summary>
    readonly uint[] _snesLow = new uint[W * H];

    /// <summary>Game Boy model for the next Game Boy game (Emulation settings).</summary>
    public volatile GbModel GbModelSetting = GbModel.Auto;
    /// <summary>Boot ROM copies in the app's files (Emulation settings; null = start the game directly, the default).</summary>
    public volatile string? GbBootRomDmg, GbBootRomCgb;
    /// <summary>Without an original boot ROM for the model: run BeamRacer's own boot program (true) or start the game directly.</summary>
    public volatile bool GbBootIntro;
    /// <summary>Super NES video standard for the next Super NES game: null = the cartridge's (Emulation settings).</summary>
    public bool? SnesRegionSetting;
    /// <summary>Sega 8-bit consoles for the next game (settings): the video standard (null = by the game), the console's region
    /// (null = by the game, true = Japanese, false = export) and the FM sound unit on Japanese Master Systems.</summary>
    public bool? SmsPalSetting, SmsJapanSetting;
    public bool SmsFmSetting = true;
    /// <summary>How the Virtual Boy's two eyes are shown (settings; <see cref="SetVbDisplayMode"/>).</summary>
    public StereoView VbDisplayModeSetting { get; private set; } = StereoView.Anaglyph;
    /// <summary>Mega Drive settings for the next game: the console's region (null = by the game) and six-button pads (else
    /// three-button ones); the sound options apply at once (<see cref="ApplyMdSound"/>).</summary>
    public MdRegion? MdRegionSetting;
    public bool MdSixButtonSetting = true;
    public volatile bool MdLowPassSetting = true, MdLadderSetting = true;
    /// <summary>PC Engine settings for the next game: the console's region (null = by the game's name, true = TurboGrafx-16,
    /// false = PC Engine), the multitap (five pads) and six-button pads for every player.</summary>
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
    /// <summary>A Game &amp; Watch program is running.</summary>
    public bool GwActive => ReferenceEquals(_core, Gw);
    /// <summary>A Mega Drive game is running.</summary>
    public bool MdActive => ReferenceEquals(_core, Md);
    /// <summary>A PC Engine or SuperGrafx game is running.</summary>
    public bool PceActive => ReferenceEquals(_core, Pce);
    /// <summary>The running console.</summary>
    public ConsoleSystem RunningSystem => _core.System;
    /// <summary>The running game's ROM image as loaded (what RetroAchievements hashes), or null.</summary>
    public byte[]? GameImage => NesActive ? Nes.Cart?.Image : _gameImage;
    /// <summary>Width and height of the running console's picture (the top-left of the 256x240 picture buffer; the Super NES's
    /// low-resolution size, its hi-res frames go through the HD picture).</summary>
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

    /// <summary>The NES debugger while the NES runs (another console's game never stops in it).</summary>
    Debugger? NesDebugger => NesActive ? Nes.Debugger : null;

    /// <summary>Host input as the running core takes it. The NES gets every device. The other consoles get pad bytes holding the
    /// core's own frame (<see cref="FillSampler"/>): the Game Boy pad 1 (turbo pressed into its buttons here, so movies and netplay
    /// carry plain buttons), the Super NES pads 1-2 in bytes 0-3, the GBA's pad in bytes 0-1; plus the reset / power flags.</summary>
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
        if (SnesActive || MdActive || SaturnActive) return new PortInput { Pad1 = q.Pad1, Pad2 = q.Pad2, Pad3 = q.Pad3, Pad4 = q.Pad4, Flags = q.Flags, Tail = q.Tail }; // the tail: the Sega CD's and the Saturn's media commands
        if (PceActive) return new PortInput { Pad1 = q.Pad1, Pad2 = q.Pad2, Pad3 = q.Pad3, Pad4 = q.Pad4, Turbo = q.Turbo, TurboPeriod = q.TurboPeriod, ZapperX = q.ZapperX, ZapperY = q.ZapperY, Paddle = q.Paddle, PowerPad = (byte)q.PowerPad, Flags = (byte)(q.Flags & (PortInput.FlagReset | PortInput.FlagPower)) };
        if (_core is PluginConsoleCore pc) return PluginFrame(pc.Platform, q); // EmulatorHost.Plugins.cs
        if (_core is FmTowns) return TownsFrame(q); // pads, the touch mouse, keys (EmulatorHost.FmTowns.cs)
        if (_core is Ps1Core.Playstation) return Ps1Core.Ps1PadFrame.Frame(q); // the PlayStation's pads and sticks (FillSampler, InputSampler.Ps1Pads)
        if (N64Active) return N64Frame(q); // the four pads and sticks (EmulatorHost.Nintendo64.cs)
        if (SmsActive)
        {
            // the NES pad's B / A / Start are the Sega pad's 1 / 2 / Pause (Start on the Game Gear)
            q.BakeTurbo(Sms.FrameCount);
            return SegaInput.FromNesPads(q, false);
        }
        if (PmActive)
        {
            // the NES pad's A / B / Select / Start are the Pokémon Mini's A / B / C / power; the microphone flag its shake
            q.BakeTurbo(Pm.FrameCount);
            return PmCore.PmNesPad.FromNesPads(q, (q.Flags & PortInput.FlagMic) != 0);
        }
        // the NES pad's A / B / Start / Select are the Game & Watch's Action / Time / Game A / Game B, its Turbo B the Alarm key
        if (GwActive) return GwCore.GwNesPad.FromNesPads(q, Gw.FrameCount);
        return new PortInput { Pad1 = q.Pad1, Pad2 = q.Pad2, Flags = q.Flags, Tail = q.Tail }; // the tail: a computer's keys, a media command
    }

    /// <summary>Applies a frame of input to the running core (EmuLock).</summary>
    void ApplyCoreInput(in PortInput p)
    {
        if (NesActive) { Nes.ApplyInput(p); return; }
        // the callers pass frames ForCore has made; the Sega, Pokémon Mini, Game & Watch and plugin conversions (NES pad bits to
        // the console's) must not run twice
        var f = (SmsActive || PmActive || GwActive || PluginActive || _core is FmTowns || _core is Ps1Core.Playstation || N64Active ? p : ForCoreBase(p)).ToFrame(); // not ForCore: a movie's keys must not be replaced by live ones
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
        return data.Length == (cgb ? 0x900 : 0x100) ? data : null; // the settings screen checks the size when it is picked
    }

    /// <summary>Opens a game of a cartridge console other than the NES (LoadRom picks this by <see cref="RomFiles.Detect(byte[], string)"/>).
    /// Throws on failure (a Super NES game that needs an enhancement chip: <see cref="SnesUnsupportedChipException"/>; a GBA game in
    /// "Original BIOS only" mode without one: <see cref="GbaBiosMissingException"/>); the running game is untouched then.</summary>
    void LoadCartridgeGame(ConsoleSystem system, byte[] data, string displayName, byte[]? patch, string? patchName, string? ephemeralName,
        GbModel? gbModel, string? identityName, MusicPlayer? list = null)
    {
        // the VIC-20 and the C64 open programs, cartridges, disks and tapes their own way (CbmContent: a zip's several files)
        // no siblings: on Android a game is a document, and its display name is not a file in this folder (a netplay game never is)
        var cbm = RomFiles.IsCommodore(system) ? CbmContent.Open(data, displayName, patch, siblings: false) : null;
        // a Sega CD or PC Engine CD disc is read in place (EmulatorHost.SegaCd.cs, EmulatorHost.PceCd.cs): its "image" is the disc's identity
        FmTowns? townsDisc = null;
        Ps1Core.Playstation? ps1 = null;
        SaturnCore.Saturn? saturn = null;
        var disc = system == ConsoleSystem.SegaCd ? PrepareDiscs(displayName)
            : system == ConsoleSystem.PlayStation ? PreparePs1Disc(out ps1) // EmulatorHost.PlayStation.cs
            : system == ConsoleSystem.Saturn ? PrepareSaturnDisc(out saturn) // EmulatorHost.Saturn.cs
            : system == ConsoleSystem.PcEngineCd ? PreparePceDisc(displayName) // EmulatorHost.PceCd.cs
            : system == ConsoleSystem.FmTowns && RomFiles.IsCdName(displayName) ? PrepareTownsDisc(out townsDisc) // EmulatorHost.FmTowns.cs
            : default((byte[] Identity, Action Load)?);
        bool music = system == ConsoleSystem.Music; // a music rip: the music player (EmulatorHost.Music.cs)
        var msx = RomFiles.IsMsx(system) ? MsxCore.MsxContent.Open(data, displayName, patch, siblings: false) : null; // cartridges, tapes, disk sets
        var a8 = system == ConsoleSystem.Atari8Bit ? AtariCore.Atari8Content.Open(data, displayName, patch, siblings: false) : null; // the Atari computers likewise
        var file = cbm != null || msx != null || a8 != null || disc != null || music ? null : RomImage.Read(data, displayName, RomFiles.Extensions(system), patch, patchName, system == ConsoleSystem.SuperNes);
        var image = disc?.Identity ?? cbm?.Image ?? msx?.Image ?? a8?.Image ?? file?.Image ?? data;
        // a zip cut by its limits (a disk count or the byte budget): the user is told what was left out
        if (cbm != null) foreach (var problem in cbm.Problems) Notice?.Invoke(problem);
        if (msx != null) foreach (var problem in msx.Problems) Notice?.Invoke(problem);
        if (a8 != null) foreach (var problem in a8.Problems) Notice?.Invoke(problem);
        ICartridgeCore core;
        Action load;
        switch (system)
        {
            case ConsoleSystem.Music:
                core = Music;
                load = list != null ? () => Music.Use(list) : () => Music.LoadData(data, displayName); // a playlist of the library: its list built by MusicLists
                break;
            case ConsoleSystem.SuperNes:
            {
                var pal = SnesRegionSetting;
                var (bios, slotB, slotBSave) = SnesAddOnFor(image, ephemeralName == null); // Sufami Turbo / Satellaview (EmulatorHost.SnesAddOn.cs)
                core = Snes;
                var msu = MsuMedia; // the activity's files for this game (null for a netplay game: EmulatorHost.SnesMsu.cs)
                load = () =>
                {
                    Snes.RegionOverride = pal; Snes.AddOnBios = bios; Snes.SufamiSlotB = slotB;
                    Snes.MsuMedia = msu;
                    Snes.Load(image);
                    if (msu?.Refusal is { } refusal) Notice?.Invoke(refusal); // an MSU-1 file too big to read (SnesCore/SnesMsuMedia.cs)
                    _slotBSave = slotB == null ? null : slotBSave;
                };
                break;
            }
            case ConsoleSystem.Sg1000:
            case ConsoleSystem.MasterSystem:
            case ConsoleSystem.GameGear:
            {
                var model = SegaInput.ModelOf(system);
                bool? pal = SmsPalSetting, japan = SmsJapanSetting;
                bool fm = SmsFmSetting;
                string regionName = displayName; // the region tags of the file name (a netplay joiner reads the host's)
                core = Sms;
                load = () => { Sms.PalOverride = pal; Sms.JapaneseOverride = japan; Sms.FmUnit = fm; Sms.Load(image, model, regionName); };
                break;
            }
            case ConsoleSystem.VirtualBoy:
            {
                var mode = VbDisplayModeSetting;
                core = Vb;
                load = () => { Vb.DisplayMode = mode; Vb.Load(image); };
                break;
            }
            case ConsoleSystem.MegaDrive:
            case ConsoleSystem.Sega32X:
            {
                var region = MdRegionSetting;
                bool six = MdSixButtonSetting;
                string regionName = displayName;
                image = MdCartridge.Normalize(image); // an .smd dump de-interleaved: what the core runs and RetroAchievements hashes
                var md = image;
                core = Md;
                load = () =>
                {
                    Md.RegionOverride = region; Md.LowPass = MdLowPassSetting; Md.Ym.Ladder = MdLadderSetting;
                    Md.MarsBiosOverride = null; // the 32X's boot ROMs by the BIOS setting (MarsBiosFile.Mode)
                    Md.Load(md, regionName);
                    Md.SixButton[0] = Md.SixButton[1] = six;
                };
                break;
            }
            case ConsoleSystem.SegaCd:
                core = Md;
                load = disc!.Value.Load;
                break;
            case ConsoleSystem.PcEngineCd:
                core = Pce;
                load = disc!.Value.Load;
                break;
            case ConsoleSystem.Vic20:
            case ConsoleSystem.Commodore64:
            {
                var m = MakeCbm(system, displayName);
                string? saveBase = ephemeralName == null ? SaveBaseFor(identityName ?? displayName, patch != null ? patchName ?? "patch" : null) : null;
                core = m;
                load = () =>
                {
                    if (cbm!.Media != null && saveBase != null) foreach (var problem in NesCore.Media.MediaOverlay.LoadAll(System.IO.Path.Combine(_saveDir, saveBase), cbm.Media, read: _saves.Read)) Notice?.Invoke(problem);
                    cbm.LoadInto(m);
                };
                break;
            }
            case ConsoleSystem.PlayStation: // discs read in place like the Sega CD's
                core = ps1!;
                load = disc!.Value.Load;
                break;
            case ConsoleSystem.Saturn: // likewise
                core = saturn!;
                load = disc!.Value.Load;
                break;
            case ConsoleSystem.FmTowns when townsDisc != null: // a disc, read in place like the Sega CD's
                core = townsDisc;
                load = disc!.Value.Load;
                break;
            case ConsoleSystem.FmTowns:
            {
                // a floppy image (the disk alone: the app reads one file)
                var t = MakeTowns(displayName);
                var set = new NesCore.Media.MediaSet([new NesCore.Media.MediaImage(NesCore.Media.MediaSet.DisplayName(displayName), displayName, image)]);
                string? saveBase = ephemeralName == null ? SaveBaseFor(identityName ?? displayName, patch != null ? patchName ?? "patch" : null) : null;
                core = t;
                load = () =>
                {
                    if (saveBase != null) foreach (var problem in NesCore.Media.MediaOverlay.LoadAll(System.IO.Path.Combine(_saveDir, saveBase), set, read: _saves.Read)) Notice?.Invoke(problem);
                    t.Load(displayName, set);
                };
                break;
            }
            case ConsoleSystem.Atari8Bit:
            {
                var m = MakeA8(displayName);
                string? saveBase = ephemeralName == null ? SaveBaseFor(identityName ?? displayName, patch != null ? patchName ?? "patch" : null) : null;
                core = m;
                load = () =>
                {
                    if (a8!.Media != null && saveBase != null) foreach (var problem in NesCore.Media.MediaOverlay.LoadAll(System.IO.Path.Combine(_saveDir, saveBase), a8.Media, read: _saves.Read)) Notice?.Invoke(problem);
                    a8.LoadInto(m);
                };
                break;
            }
            case ConsoleSystem.Msx:
            case ConsoleSystem.Msx2:
            {
                var m = MakeMsx(system, displayName, ephemeralName != null);
                string? saveBase = ephemeralName == null ? SaveBaseFor(identityName ?? displayName, patch != null ? patchName ?? "patch" : null) : null;
                core = m;
                load = () =>
                {
                    if (msx!.Media == null && MsxCore.Msx.DiskExtensions.Contains(System.IO.Path.GetExtension(msx.FileName).ToLowerInvariant()))
                        msx.Media = new NesCore.Media.MediaSet([new NesCore.Media.MediaImage(System.IO.Path.GetFileNameWithoutExtension(msx.FileName), msx.FileName, msx.Data)]);
                    if (msx.Media != null && saveBase != null) foreach (var problem in NesCore.Media.MediaOverlay.LoadAll(System.IO.Path.Combine(_saveDir, saveBase), msx.Media, read: _saves.Read)) Notice?.Invoke(problem);
                    msx.LoadInto(m);
                };
                break;
            }
            case ConsoleSystem.PcEngine:
            case ConsoleSystem.SuperGrafx:
            {
                bool? tg = PceTurboGrafxSetting;
                bool tap = PceMultitapSetting, six = PceSixButtonSetting, sgx = system == ConsoleSystem.SuperGrafx;
                string regionName = displayName;
                image = PceCartridge.Normalize(image); // without a copier header, in plain bit order: what RetroAchievements hashes
                var card = image;
                core = Pce;
                load = () =>
                {
                    Pce.TurboGrafxOverride = tg;
                    Pce.Load(card, sgx, regionName);
                    Pce.Multitap = tap;
                    Array.Fill(Pce.SixButton, six);
                };
                break;
            }
            case ConsoleSystem.GameBoyAdvance:
            {
                var bios = GbaBiosFile.ForGame(null); // the app's gba_bios.bin (EmulatorHost.Fds.cs) or the built-in one
                core = Gba;
                load = () => Gba.Load(image, bios);
                break;
            }
            case ConsoleSystem.Nintendo64:
            {
                var n64 = NewN64(); // EmulatorHost.Nintendo64.cs
                core = n64;
                load = () => n64.LoadRom(image);
                break;
            }
            case ConsoleSystem.PokemonMini:
            {
                var bios = PmCore.PmBios.ForGame(null); // the app's bios.min (EmulatorHost.Fds.cs) or the built-in one
                core = Pm;
                load = () => { Pm.OriginalBios = bios; Pm.Load(image); };
                break;
            }
            case ConsoleSystem.GameAndWatch:
            {
                var art = FindGwArtwork(image); // the unit's artwork from the user's .mgw (EmulatorHost.GameAndWatch.cs)
                core = Gw; // no BIOS, no battery
                load = () => Gw.Load(image, art);
                break;
            }
            case var _ when Platforms.Find(system) is { IsBuiltIn: false } plugin: // a plugin platform built into the APK (EmulatorHost.Plugins.cs)
                (core, load) = PluginLoad(plugin, image, displayName, identityName);
                break;
            default:
            {
                var model = gbModel ?? GbModelSetting;
                var boot = GbBootRomFor(model, GbCartridgeHeader.Parse(image).SupportsCgb);
                core = Gb;
                load = () => { Gb.RequestedModel = model; Gb.Load(image, boot); };
                break;
            }
        }
        LeavingGame(); // EmulatorHost.Close.cs
        EndVideo("The game changed");
        DisconnectNetplay();
        lock (EmuLock)
        {
            StopMovieLocked();
            Lua.GameLoading(core.System); // a running script carries on with another game of its system
            SaveBattery();
            core.SampleRate = Nes.Apu.SampleRate;
            load(); // throws for a ROM it cannot run, before anything else changes
            ReleaseCpuDebugLocked(); // EmulatorHost.CpuDebug.cs: its hooks are on the game going away
            ReleaseSensors();
            if (ReferenceEquals(core, Gb)) AttachSensors(); // camera picture source and tilt (EmulatorHost.Sensors.cs)
            if (NesActive) LeaveNes();
            DetachTileHdLocked(); // EmulatorHost.HdTiles.cs: the last game's pack or recording
            _core = core;
            AttachKeyboard(); // EmulatorHost.Keyboard.cs
            AttachDevices(); // EmulatorHost.Devices.cs
            ApplyDisplay(UserDisplay);
            _gameImage = image;
            _lastRom = ephemeralName == null ? (data, displayName, patch, patchName) : null;
            ResetRewind();
            _input.ReleaseLocks();
            RomName = identityName ?? displayName;
            PatchName = patch != null ? patchName ?? "patch" : null;
            SaveBase = ephemeralName == null ? SaveBaseFor(RomName, PatchName) : null;
            EphemeralName = ephemeralName;
            GameTitle = null;
            FramesRun = 0;
            _saveFile = SaveBase == null ? null : SaveFileFor(SaveBase, system);
            PatchStatus = file?.PatchStatus;
            LoadWatch();
            LoadCheats(); // the game's cheat list, read with its system's codes (EmulatorHost.Cheats.cs)
            LoadCartBattery();
            UserPaused = false;
            _core.ReadSamples(_sampleBuf); // drop stale audio
            new Span<uint>(_pix, W * H).Clear();
            _hdValid = false;
            _redraw = true;
        }
        _saves.Flush(all: true); // the battery save staged under EmuLock above, written outside it
        ReloadTileHd(); // the game's HD pack (EmulatorHost.HdTiles.cs)
        RaiseFaultNotice();
        // a zip cut by its limits (a disk count or the byte budget): the user is told what was left out, once the core has loaded
        if (cbm != null) foreach (var problem in cbm.Problems) Notice?.Invoke(problem);
        if (msx != null) foreach (var problem in msx.Problems) Notice?.Invoke(problem);
        if (a8 != null) foreach (var problem in a8.Problems) Notice?.Invoke(problem);
        if (GwActive && GwArtworkMapped) Notice?.Invoke(GwArtworkStatus); // artwork shown, or why not (a game without a map: no word)
        if (Gba.Cart?.Notice is { } n && GbaActive) Error?.Invoke(n); // hardware the core does not emulate (tilt, solar sensor, rumble...)
        AchievementsRomLoaded(ephemeralName == null ? image : null);
    }

    /// <summary>Another console's game replaces a NES game (EmuLock): the NES-only sessions end and the NES is left empty.</summary>
    void LeaveNes()
    {
        AttachHdPackLocked(null);
        NsfLeave();
        Nes.Eject();
    }

    /// <summary>A NES game replaces another console's game (EmuLock, before the cartridge goes in).</summary>
    void LeaveCartCore()
    {
        ReleaseSensors();
        ReleaseCpuDebugLocked(); // EmulatorHost.CpuDebug.cs
        _core = Nes;
        AttachKeyboard();
        AttachDevices();
        _gameImage = null; _lastSaved = null;
        Md.CloseDiscs(); // a Sega CD game's files
        Snes.CloseMsu(); // a Super NES game's MSU-1 files (SnesCore/SnesMsuMedia.cs)
        DetachTileHdLocked(); // EmulatorHost.HdTiles.cs
        _hdValid = false;
        ApplyDisplay(UserDisplay);
    }

    /// <summary>Copies the running core's picture into the top-left of the 256x240 picture buffer (Android byte order), repeating
    /// the last column and row once so filtering at the picture's edge does not blend in black. A Super NES frame is copied at its
    /// low resolution; a hi-res or interlaced one also fills the HD picture at 2x (EmulatorHost.HdPack.cs draws it).</summary>
    void ConvertCoreFrame()
    {
        _hdNarrow = (0, 0); // set again below while a narrow artwork's HD picture is shown
        if (ConvertGlassesFrame()) return; // a 3-D glasses game in a 3-D view (EmulatorHost.Stereo.cs)
        int w = _core.FrameWidth, h = _core.FrameHeight;
        var src = _core.FrameBuffer;
        uint* d = _pix;
        bool bigPlugin = PluginActive && (w > Ppu.Width || h > Ppu.Height) // a plugin's 320 / 512-wide or double-height picture, as the Mega Drive's / Super NES's
            || _core is CbmMachine // the VIC-20's and the C64's pictures with their borders (up to 403 wide)
            || _core is FmTowns // the FM Towns' 640 x 400 / 480
            || _core is Ps1Core.Playstation // the PlayStation's 256-640 x 240 / 480
            || _core is N64Core.Nintendo64 // the Nintendo 64's 320 / 640 x 240 / 480
            || _core is SaturnCore.Saturn // the Saturn's 320-704 x 224-512
            || _core is MsxCore.Msx // the MSX2's 512-wide and interlaced pictures
            || _core is AtariCore.Atari8; // the Atari computers' 320-wide picture
        if (SnesActive || MdActive || PceActive || bigPlugin)
        {
            int lh = FrontFrame.CopyHalf(src, w, h, _snesLow);
            for (int y = 0; y <= lh && y < H; y++)
            {
                int sy = Math.Min(y, lh - 1);
                for (int x = 0; x < W; x++) d[y * W + x] = Swap(_snesLow[sy * W + x]);
            }
            if (ConvertTileHd(src, w, h)) { } // an HD pack's picture (EmulatorHost.HdTiles.cs)
            else if (ConvertHiResWide(w, h)) { } // the PlayStation's internal resolution (EmulatorHost.HiRes.cs)
            else if (w > Ppu.Width || h > Ppu.Height) ConvertConsoleHd(src, w, h);
            else if (!ConvertHiRes(w, h)) _hdValid = false; // high-resolution Mode 7 (EmulatorHost.HiRes.cs)
            // 224 or 240 lines (PAL's V30); a PlayStation game's widescreen switched
            if ((MdActive || PceActive || bigPlugin) && (Display.SourceHeight != lh || Display.SourceStretch != PictureWiden)) ApplyDisplay(UserDisplay);
            return;
        }
        if (w > Ppu.Width)
        {
            ConvertWideFrame(src, w, h);
            return;
        }
        _hdValid = false;
        // a Master System game can switch between 192, 224 and 240 lines: the display follows the picture's size
        if ((SmsActive || PluginActive) && (Display.SourceWidth != w || Display.SourceHeight != h)) ApplyDisplay(UserDisplay);
        for (int y = 0; y <= h && y < H; y++)
        {
            int sy = Math.Min(y, h - 1);
            for (int x = 0; x <= w && x < W; x++) d[y * W + x] = Swap(src[sy * w + Math.Min(x, w - 1)]);
        }
        if (ConvertTileHd(src, w, h)) return; // an HD pack's picture (EmulatorHost.HdTiles.cs)
        if (ConvertHiRes(w, h)) return; // high-resolution rotation (EmulatorHost.HiRes.cs)
        // a narrow Game & Watch unit's artwork (Multi Screen, 194 wide) brings an HD picture at 3x its own size: placed where the
        // picture's columns are, drawn sharp at the picture's aspect
        if (GwActive && Gw.ArtworkHd is { } narrowHd)
        {
            const int Hw = FrontFrame.MaxWideWidth, Hh = Ppu.Height * FrontFrame.WideScale;
            if (_hdTmp.Length != Hw * Hh) _hdTmp = new uint[Hw * Hh];
            var placed = FrontFrame.PlaceNarrowHd(narrowHd, Gw.ArtworkHdWidth, _hdTmp);
            if (placed.H > 0) { PublishWideHd(); _hdNarrow = placed; }
        }
    }

    /// <summary>The Virtual Boy's 384 / 768-pixel lines and the Game &amp; Watch's 288 (FrontFrame.SqueezeWide): squeezed into the picture buffer (what the scanline
    /// and CRT filters draw) and exact at 3x in the HD picture buffer, drawn over the same area.</summary>
    void ConvertWideFrame(uint[] src, int w, int h)
    {
        const int Hw = FrontFrame.MaxWideWidth, Hh = Ppu.Height * FrontFrame.WideScale, N = Hw * Hh;
        if (_hdTmp.Length != N) _hdTmp = new uint[N];
        // a Game & Watch unit's artwork brings its own HD picture, resampled from the full-size pictures (GwArtwork)
        var artHd = GwActive ? Gw.ArtworkHd : null;
        int lh = FrontFrame.SqueezeWide(src, w, h, _snesLow, artHd != null ? default : _hdTmp);
        if (lh == 0) return;
        if (artHd != null) artHd.AsSpan(0, Math.Min(artHd.Length, N)).CopyTo(_hdTmp);
        // the mode changed (one eye or two side by side): the display's stretch follows the picture's width
        if (Math.Abs(Display.SourceStretch - w / (double)Ppu.Width) > 1e-9 || Display.SourceHeight != h) ApplyDisplay(UserDisplay);
        uint* d = _pix;
        for (int y = 0; y <= lh && y < H; y++)
        {
            int sy = Math.Min(y, lh - 1);
            for (int x = 0; x < W; x++) d[y * W + x] = Swap(_snesLow[sy * W + x]);
        }
        PublishWideHd();
    }

    /// <summary>The 768 x 720 picture in <c>_hdTmp</c> (FrontFrame.SqueezeWide's layout) into the HD picture buffer, shown over
    /// the picture.</summary>
    void PublishWideHd()
    {
        const int Hw = FrontFrame.MaxWideWidth, Hh = Ppu.Height * FrontFrame.WideScale, N = Hw * Hh;
        if (_hdBuf == null || _hdW != Hw || _hdH != Hh)
        {
            _hdBuf = ByteBuffer.AllocateDirect(N * 4)!;
            _hdBuf.Order(ByteOrder.NativeOrder()!);
            _hdPix = (uint*)JNIEnv.GetDirectBufferAddress(_hdBuf.Handle);
            var old = _hdBmp;
            _hdBmp = Bitmap.CreateBitmap(Hw, Hh, Bitmap.Config.Argb8888!)!;
            old?.Recycle();
            _hdW = Hw; _hdH = Hh;
        }
        _hdScale = FrontFrame.WideScale;
        uint* hd = _hdPix;
        for (int i = 0; i < N; i++) hd[i] = Swap(_hdTmp[i]);
        _hdIsConsole = true;
        _hdValid = true;
    }

    /// <summary>How the Virtual Boy's eyes are shown: the running picture is composed again at once; a recording ends when the
    /// picture's size changes (it cannot change size halfway).</summary>
    public void SetVbDisplayMode(StereoView mode)
    {
        bool resized;
        lock (EmuLock)
        {
            VbDisplayModeSetting = mode;
            int before = Vb.FrameWidth;
            Vb.DisplayMode = mode;
            resized = Vb.FrameWidth != before;
            if (Vb.IsLoaded) Vb.Vip.Compose(Vb.FrameBuffer, mode);
            if (VbActive) { ConvertCoreFrame(); _redraw = true; } // a paused game shows the new mode too
        }
        if (resized && VbActive) EndVideo("The Virtual Boy's picture changed size");
    }

    /// <summary>0xAARRGGBB to Android's ARGB_8888 memory order (R, G, B, A = 0xAABBGGRR as a little-endian uint), opaque.</summary>
    static uint Swap(uint v) => 0xFF000000u | (v & 0x0000FF00u) | ((v & 0xFFu) << 16) | ((v >> 16) & 0xFFu);

    /// <summary>A Super NES hi-res / interlaced frame into the HD picture buffer at 512x480 (the console's picture, not a pack's);
    /// a Mega Drive 320-wide or double-resolution frame at its own size (320 or 256 x 240 / 480).</summary>
    void ConvertConsoleHd(uint[] src, int w, int h)
    {
        bool md = MdActive || PceActive || _core is CbmMachine || _core is MsxCore.Msx || _core is FmTowns || _core is Ps1Core.Playstation || _core is N64Core.Nintendo64 || _core is SaturnCore.Saturn || _core is AtariCore.Atari8 || (PluginActive && w != 2 * Ppu.Width); // a plugin's 512-wide picture as the Super NES's, others as the Mega Drive's
        int Hw = md ? w : Ppu.Width * 2, Hh = md ? FrontFrame.HdRows(h) : Ppu.Height * 2, N = Hw * Hh;
        if (_hdTmp.Length != N) _hdTmp = new uint[N];
        if (md) FrontFrame.CopyWide(src, w, h, _hdTmp);
        else FrontFrame.CopyDouble(src, w, h, _hdTmp);
        if (_hdBuf == null || _hdW != Hw || _hdH != Hh)
        {
            _hdBuf = ByteBuffer.AllocateDirect(N * 4)!;
            _hdBuf.Order(ByteOrder.NativeOrder()!);
            _hdPix = (uint*)JNIEnv.GetDirectBufferAddress(_hdBuf.Handle);
            var old = _hdBmp;
            _hdBmp = Bitmap.CreateBitmap(Hw, Hh, Bitmap.Config.Argb8888!)!;
            old?.Recycle();
            _hdW = Hw; _hdH = Hh;
        }
        _hdScale = Hh / Ppu.Height;
        uint* d = _hdPix;
        for (int i = 0; i < N; i++) d[i] = Swap(_hdTmp[i]);
        _hdIsConsole = true;
        _hdValid = true;
    }

    /// <summary>Applies the Mega Drive sound settings to the running core.</summary>
    public void ApplyMdSound()
    {
        lock (EmuLock) { Md.LowPass = MdLowPassSetting; Md.Ym.Ladder = MdLadderSetting; }
    }

    // ------------------------------------------------------------------ battery saves of the other consoles

    /// <summary>The running game's battery save file: its own, or for a PlayStation game the shared memory cards when it uses them
    /// (Settings &gt; PlayStation and its own choice in the memory card manager; NesCore/MemoryCards/Ps1CardChoice.cs).</summary>
    string? CartSavePath(ConsoleSystem system) =>
        _saveFile == null ? null : system == ConsoleSystem.PlayStation && RomName != null ? Ps1CardChoice.FileFor(_saveFile, Ps1SharedCardsSetting, Ps1CardChoiceOf?.Invoke(SaveBase ?? RomName)) : _saveFile;

    /// <summary>The file the running game's battery save is written to (the shared PlayStation cards when it uses them).</summary>
    public string? BatteryPath => CartCore is { } k ? CartSavePath(k.System) : _saveFile;

    /// <summary>Loads the game's save file (RAM; for Game Boy MBC3 cartridges also the clock, which is moved on by the time the
    /// game was off).</summary>
    void LoadCartBattery()
    {
        var c = CartCore!;
        try
        {
            if (c.HasBattery && CartSavePath(c.System) is { } path && _saves.Read(path) is { } save) // as staged, if a write is pending (the same lock)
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
        _lastSaved = c.HasBattery ? (byte[]?)c.BatteryRam?.Clone() : null;
        LoadSlotBBattery();
    }

    /// <summary>Writes the running cartridge's save file (EmuLock or emulation thread).</summary>
    void SaveCartBattery()
    {
        var c = CartCore!;
        SaveCbmMedia();
        SaveSlotBBattery();
        if (!c.HasBattery || CartSavePath(c.System) is not { } path || c.GetBatteryRam() is not { } data) return;
        var copy = (byte[])data.Clone(); // staged: the write happens outside EmuLock, from this copy
        if (c.System == ConsoleSystem.SegaCd) _saves.Stage(path, copy, _cartLayout, (int)MegaCd.LayoutOf(copy));
        else _saves.Stage(path, copy);
        _lastSaved = (byte[]?)c.BatteryRam?.Clone();
    }

    /// <summary>The cartridge RAM changed since the last save (the Game Boy's clock alone does not make a save due).</summary>
    bool CartBatteryChanged() => SlotBChanged()
        || (CartCore is { HasBattery: true } c && c.BatteryRam is { } ram && (_lastSaved == null || !ram.AsSpan().SequenceEqual(_lastSaved)));
}
