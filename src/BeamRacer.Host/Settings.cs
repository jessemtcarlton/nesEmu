using System.Text.Json;
using NesCore.Display;
using NesCore.Library;

namespace NesEmu;

public sealed class Settings
{
    /// <summary>Recent ROMs, newest first: a path, or "rom|patch" for a patched game (<see cref="PatchedGame.EncodeRecent"/>).</summary>
    public List<string> RecentFiles { get; set; } = new();
    /// <summary>Barcode numbers swiped through the Datach reader, newest first (NesCore.DatachSwipe.AddRecent).</summary>
    public List<string> RecentBarcodes { get; set; } = new();
    /// <summary>Remembered ROM + patch combinations (library entries of their own, separate saves), see <see cref="PatchedGame"/>.</summary>
    public List<PatchedGame> PatchedGames { get; set; } = new();
    public int Scale { get; set; } = 3;
    public DisplayOptions Display { get; set; } = new();
    /// <summary>Legacy key, kept so old settings files load; forwards to Display.</summary>
    public bool IntegerScaling { get => Display.IntegerScaling; set => Display.IntegerScaling = value; }
    public bool ShowFps { get; set; }
    /// <summary>NSF player repeat mode (NesCore.Nsf.NsfRepeat: 0 = play the list once, 1 = repeat list, 2 = repeat track).</summary>
    public int NsfRepeat { get; set; }
    // TAS on-screen display (View > On-screen display)
    public bool OsdFrameCounter { get; set; }
    public bool OsdLagCounter { get; set; }
    public bool OsdInputDisplay { get; set; }
    public bool OsdRerecords { get; set; }
    public bool OsdMovieMode { get; set; } = true;
    /// <summary>The input display's look (mode, corner, size, opacity, players); <see cref="OsdInputDisplay"/> turns it on. Missing
    /// from settings written before it existed: the defaults.</summary>
    public NesCore.InputDisplayOptions InputDisplay { get; set; } = NesCore.InputDisplayOptions.Default;
    /// <summary>TAS editor: greenzone memory budget in MB; autosave interval in minutes (0 = off).</summary>
    public int TasGreenzoneMb { get; set; } = 512;
    public int TasAutosaveMinutes { get; set; } = 2;
    /// <summary>Game view renderer: "D3D11" (GPU shaders, vsync-locked pacing; falls back to GDI if unavailable) or "GDI".</summary>
    public string Renderer { get; set; } = "D3D11";
    /// <summary>Cross-platform app (View &gt; Renderer): draw the picture with the shared filter shaders through Skia (only where Skia
    /// draws on a GPU; otherwise, and when off, the CPU filters). Off by default while it is a preview.</summary>
    public bool SkiaShaders { get; set; }
    /// <summary>Cross-platform app on Windows (Settings &gt; Video output): draw the game with the Windows app's Direct3D 11 view (its
    /// shaders, HDR output, vsync-locked presents; Skia if it cannot start). Off: Skia draws it, as on Linux and macOS.</summary>
    public bool Direct3DView { get; set; } = true;
    /// <summary>HDR monitors (Direct3D): 0 = automatic (FP16 scRGB output that looks exactly like SDR, so Windows Auto HDR is
    /// not applied), 1 = always 8-bit SDR output (the old path).</summary>
    public int HdrOutput { get; set; }
    /// <summary>White level of the game in HDR mode, nits (80-480); 0 = match Windows' SDR content brightness.</summary>
    public int HdrWhiteNits { get; set; }
    /// <summary>EmulatorHost.SyncMode: 0 = auto (exact console speed; VRR on variable-refresh displays), 1 = timer, 2 = VRR (G-Sync / FreeSync), 3 = lock to the display refresh (vsync + audio rate control).</summary>
    public int SyncMode { get; set; }
    /// <summary>Which FDS BIOS runs disk games (NesCore.FdsBiosChoice): 0 = the user's disksys.rom if found, else the built-in one;
    /// 1 = always the built-in one; 2 = only the user's disksys.rom.</summary>
    public int FdsBios { get; set; }
    /// <summary>Flash a red mark at the picture's top left when the emulation was slowed or time was dropped (EmulatorHost.Exact.cs).</summary>
    public bool ShowSlowdownIndicator { get; set; } = true;
    /// <summary>Speed percent; 0 = unlimited.</summary>
    public int Speed { get; set; } = 100;
    /// <summary>Fast-forward speed percent (0 = unlimited).</summary>
    public int FastForwardSpeed { get; set; }
    /// <summary>Keep the original pitch (time-stretched audio) at fast-forward / slow motion; off = muted.</summary>
    public bool PitchCorrectAudio { get; set; } = true;
    /// <summary>Sound: stereo consoles (Game Boy, Super NES, GBA) play left and right as they are; false = "Mono", both mixed to
    /// the middle, for one speaker. The NES is mono either way.</summary>
    public bool StereoAudio { get; set; } = true;
    /// <summary>Master volume 0-100% (NesCore.Audio.MasterVolume), at the sound device only: not in states, movies or recordings.</summary>
    public int Volume { get; set; } = NesCore.Audio.MasterVolume.Max;
    /// <summary>Mute: the sound device gets silence; <see cref="Volume"/> is kept for unmuting.</summary>
    public bool Muted { get; set; }
    /// <summary>"Run 50 Hz games at 60 Hz": PAL / Dendy consoles paced at the NTSC rate (NesCore.Pacing.HostRate). Off by default.</summary>
    public bool Pal60 { get; set; }
    /// <summary>Enhancements per system family (NesCore.Systems.EnhancementSet.Key -> Enhancements.ToText: "sprites oc=50 colour").
    /// Missing families are off (the real console).</summary>
    public Dictionary<string, string> Enhancements { get; set; } = new();
    /// <summary>Frameskip 0-9, -1 = auto.</summary>
    public int FrameSkip { get; set; }
    /// <summary>Run-ahead frames 0-4 (input-lag reduction). Default 1: nearly every NES game polls input at least one frame
    /// before it shows the result, so 1 removes a frame of lag with no visible artefacts, at ~2x emulation CPU (tiny on a desktop).</summary>
    public int RunAhead { get; set; } = 1;
    /// <summary>"Reduce slowdown" (NesCore.SlowdownReduction: 0 = off, 1 = adaptive, 2/3/4 = fixed +25/50/100% CPU time).
    /// Off by default: the real console.</summary>
    public int ReduceSlowdown { get; set; }
    /// <summary>Legacy (old settings files): Zapper port 0 = off, 1 or 2. Migrated to Port1/Port2 on load.</summary>
    public int ZapperPort { get; set; }
    /// <summary>NesCore.PortDevice per port (0 = controller, 1 = Zapper, 2 = Arkanoid, 3/4 = Power Pad side A/B).</summary>
    public int Port1 { get; set; }
    public int Port2 { get; set; }
    /// <summary>NesCore.ExpansionDevice (0 = none, 1 = Famicom 4-player, 2 = Arkanoid Famicom, 3 = Family BASIC keyboard).</summary>
    public int Expansion { get; set; }
    public bool FourScore { get; set; }
    /// <summary>Pick the devices from the ROM header / known-title list when a ROM is loaded.</summary>
    public bool AutoDevices { get; set; } = true;
    /// <summary>How fast keys and pad buttons turn a paddle, dial or wheel (NesCore DeviceSampler.AxisSpeed; 1-32).</summary>
    public int DeviceSpeed { get; set; } = 4;
    /// <summary>Arcade games: the joystick takes 4 ways, as a restrictor plate (NesCore JammaInputLayout.Restrict4Way).</summary>
    public bool Arcade4Way { get; set; }
    /// <summary>Turbo presses per second: 30, 20, 15 or 10.</summary>
    public int TurboRate { get; set; } = 15;
    /// <summary>Controller / keyboard / hotkey bindings and player assignment (see InputMap). Null in settings files written before
    /// remapping existed: those load with the original fixed keys.</summary>
    public InputMapSettings? InputMap { get; set; }
    /// <summary>Rewind (hold the rewind hotkey, Backspace by default) enabled.</summary>
    public bool RewindEnabled { get; set; } = true;
    /// <summary>Rewind speed: snapshots stepped back per shown frame (1, 2, 4 or 8; NesCore.RewindBuffer.Speeds).</summary>
    public int RewindSpeed { get; set; } = 1;
    /// <summary>Rewind history length in seconds (30 to 600; NesCore.RewindBuffer.Lengths).</summary>
    public int RewindSeconds { get; set; } = 30;
    /// <summary>Save states also store the rewind history (NesCore.StateHistoryChunk), so a loaded state can rewind past its save point.</summary>
    public bool RewindInStates { get; set; }
    /// <summary>Write an auto state ("Auto (on close)") when a game is closed, replaced or BeamRacer quits (NesCore.AutoStates).</summary>
    public bool AutoStateOnClose { get; set; } = true;
    /// <summary>Opening a game with an "on close" auto state: "ask", "always" (load it) or "never".</summary>
    public string AutoResume { get; set; } = "ask";
    /// <summary>Minutes between periodic autosaves (rotating, three per game); 0 = off.</summary>
    public int AutoSaveMinutes { get; set; } = NesCore.AutoStates.DefaultIntervalMinutes;
    /// <summary>Draw more than 8 sprites per scanline (reduces flicker; flags/timing unchanged).</summary>
    public bool RemoveSpriteLimit { get; set; }
    /// <summary>The IDE debug server (Debug Adapter Protocol, 127.0.0.1 only) starts with the app. Off by default.</summary>
    public bool DebugServer { get; set; }
    /// <summary>Its port.</summary>
    public int DebugServerPort { get; set; } = 4711;
    /// <summary>The GDB remote serial protocol server (127.0.0.1 only) starts with the app. Off by default.</summary>
    public bool GdbServer { get; set; }
    /// <summary>Its port.</summary>
    public int GdbServerPort { get; set; } = 2345;
    /// <summary>Strict-hardware mode: warnings for what real hardware punishes and emulators forgive. Off by default.</summary>
    public bool StrictHardware { get; set; }
    /// <summary>Use Mesen-format HD packs (HdPacks/&lt;rom name&gt;/hires.txt or .zip next to the exe, in the settings folder or next to the ROM).</summary>
    public bool UseHdPacks { get; set; } = true;
    /// <summary>HD packs chosen by hand (View > Load HD pack...), by game identity (rom name, or "rom + patch").</summary>
    public Dictionary<string, string> HdPackPaths { get; set; } = new();
    /// <summary>View > HD pack > Recording scale: the scale Record HD pack writes its pages at (1-4).</summary>
    public int HdRecordScale { get; set; } = 2;
    /// <summary>Emulated keyboards' key bindings by system id ("c64"): <see cref="NesCore.KeyboardBindings"/> text (changes only).</summary>
    public Dictionary<string, string> KeyboardMaps { get; set; } = new();
    /// <summary>Keyboard capture types characters (symbolic) instead of keys by position.</summary>
    public bool KeyboardSymbolic { get; set; }
    /// <summary>Emulate OAM corruption from mid-frame rendering toggles (hardware-accurate, but shows as one-frame sprite glitches). Off by default, as in Mesen.</summary>
    public bool EmulateOamCorruption { get; set; }
    /// <summary>Console model (Emulation &gt; Console): CPU / PPU revision keys (ConsoleRevisions.Key, "auto" = default console),
    /// use the game's suggested revisions, region override ("auto", "ntsc", "pal", "dendy").</summary>
    public string CpuRevision { get; set; } = "auto";
    public string PpuRevision { get; set; } = "auto";
    public bool UseSuggestedRevisions { get; set; }
    public string ConsoleRegion { get; set; } = "auto";
    /// <summary>Game Boy model (Emulation &gt; Game Boy): "auto" (the Color for games that support it), "dmg" or "cgb".</summary>
    public string GameBoyModel { get; set; } = "auto";
    /// <summary>Optional original boot ROM images for the Game Boy and the Game Boy Color; empty = <see cref="GameBoyBootIntro"/>
    /// decides.</summary>
    public string GameBoyBootRom { get; set; } = "";
    public string GameBoyColorBootRom { get; set; } = "";
    /// <summary>Without an original boot ROM: true = run BeamRacer's own boot program (a short intro, GbCore.GbBootRoms), false =
    /// start the game directly in the state the boot program leaves.</summary>
    public bool GameBoyBootIntro { get; set; }
    /// <summary>Super NES video standard (Emulation &gt; Super NES): "auto" (the cartridge's country), "ntsc" or "pal".</summary>
    public string SnesRegion { get; set; } = "auto";
    /// <summary>Super FX timing (Emulation &gt; Super NES, SnesCore.SuperFxTiming): 0 = match emulators (Mesen 2, Mesen-S and bsnes
    /// measured), 1 = match documentation (the SNES Development Manual). Taken by the next Super FX game started.</summary>
    public int SnesSuperFxTiming { get; set; }
    /// <summary>How the S-DSP's voices read between samples for what is heard (Emulation &gt; Super NES &gt; Sound interpolation,
    /// NesCore.Audio.SampleInterpolation): 0 = Gaussian (the console), 1 = cubic, 2 = sinc, 3 = linear. Output only; the SPC
    /// player's too.</summary>
    public int SnesInterpolation { get; set; }
    /// <summary>Which BIOS Game Boy Advance games run on (GbaCore.GbaBiosMode): 0 = the user's gba_bios.bin if found, else the
    /// built-in one; 1 = always the built-in one; 2 = the user's only.</summary>
    public int GbaBios { get; set; }
    /// <summary>Which BIOS Sufami Turbo and Satellaview games run on (SnesCore.SnesAddOnBiosMode): 0 = the user's original if
    /// found, else the built-in one; 1 = always the built-in one; 2 = the user's only.</summary>
    public int SnesAddOnBios { get; set; }
    /// <summary>The Sufami Turbo game in slot B (a file path; empty = the slot is empty).</summary>
    public string SufamiSlotB { get; set; } = "";
    /// <summary>Which boot ROMs 32X games run on (MdCore.MarsBiosMode): 0 = the user's three files if found, else the built-in
    /// ones; 1 = always the built-in ones; 2 = the user's only.</summary>
    public int MarsBios { get; set; }
    /// <summary>Which BIOS Sega CD discs run on (MdCore.McdBiosMode): 0 = the user's file for the disc's region if found, else the
    /// built-in one; 1 = always the built-in one; 2 = the user's only.</summary>
    public int McdBios { get; set; }
    /// <summary>The Sega CD's RAM cartridge in KB (0 = none, else 8 to 512, a power of two).</summary>
    public int McdCartRam { get; set; }
    /// <summary>Video standard of SG-1000 / Master System games: "auto" (PAL for European releases by the file name), "ntsc" or
    /// "pal". The Game Gear is always 60 Hz.</summary>
    public string SmsVideo { get; set; } = "auto";
    /// <summary>The Sega 8-bit console's region: "auto" (by the header and file name), "japan" or "export".</summary>
    public string SmsRegion { get; set; } = "auto";
    /// <summary>Fit the FM sound unit to Japanese Master Systems (games that support it play FM music).</summary>
    public bool SmsFm { get; set; } = true;
    /// <summary>The Light Phaser on a Master System's port 1, aimed with the mouse.</summary>
    public bool SmsPhaser { get; set; }
    /// <summary>How the Virtual Boy's two eyes are shown: "anaglyph" (red / cyan, the default), "left" (the left eye, red on black),
    /// "sidebyside" (both pictures, parallel viewing) or "crosseye" (both, crossed viewing).</summary>
    public string VbDisplay { get; set; } = "anaglyph";
    /// <summary>How a Famicom 3D System or Master System 3-D glasses game shows while it drives the glasses: "off" (as the console
    /// sends it, eyes on alternate frames), or a Virtual Boy display key ("anaglyph", "left", "sidebyside", "crosseye").</summary>
    public string GlassesView { get; set; } = "off";
    /// <summary>The VR headset's virtual screen: width in metres.</summary>
    public double VrScreenWidth { get; set; } = 3.0;
    /// <summary>The VR headset's virtual screen: distance from the viewer in metres.</summary>
    public double VrDistance { get; set; } = 2.5;
    /// <summary>The VR headset's virtual screen: height of its centre above (below if negative) the eyes, in metres.</summary>
    public double VrHeight { get; set; }
    /// <summary>The VR screen follows the head instead of staying in place.</summary>
    public bool VrHeadLocked { get; set; }
    /// <summary>A dim room behind the VR screen instead of black.</summary>
    public bool VrDimRoom { get; set; }
    /// <summary>Light scanlines on the VR screen.</summary>
    public bool VrCrtLite { get; set; }
    /// <summary>The TV or handheld frame around the VR screen.</summary>
    public bool VrShowFrame { get; set; } = true;
    /// <summary>Which BIOS Pokémon Mini games run on (PmCore.PmBiosMode): 0 = the user's bios.min if found, else the built-in one;
    /// 1 = always the built-in one; 2 = only the user's.</summary>
    public int PmBios { get; set; }
    /// <summary>The Pokémon Mini's rumble motor runs player 1's controller's motors.</summary>
    public bool PmRumble { get; set; } = true;
    /// <summary>Emulation &gt; Game &amp; Watch &gt; Artwork folder: searched first for a game's .mgw package (empty: only the game's
    /// folder and the library).</summary>
    public string GwArtworkFolder { get; set; } = "";
    /// <summary>The Mega Drive's region: "auto" (by the header and file name), "japan", "usa" or "europe" (PAL).</summary>
    public string MdRegion { get; set; } = "auto";
    /// <summary>Commodore (Emulation &gt; Commodore): video standard (auto / ntsc / pal), firmware (auto / builtin / original), the
    /// user's ROM sets (a zip or folder per machine, and the 1541's), the C64's SID (6581 / 8580), the VIC-20's memory (auto, none,
    /// 3k, 8k, 16k, 24k, 32k), the border (0 normal, 1 full, 2 none) and the C64's joystick port.</summary>
    public string CbmVideo { get; set; } = "auto";
    /// <summary>MSX (Emulation &gt; MSX): the machine (auto / msx1 / msx2), region (auto / japan / europe / usa), video (auto / 60 /
    /// 50), BIOS (auto / builtin / original), the user's ROM files (main, SUB-ROM, disk), the FM unit and a mouse in port 1.</summary>
    public string MsxMachine { get; set; } = "auto";
    public string MsxRegion { get; set; } = "auto";
    public string MsxVideo { get; set; } = "auto";
    public string MsxFirmware { get; set; } = "auto";
    public string MsxMainRom { get; set; } = "";
    public string MsxSubRom { get; set; } = "";
    public string MsxDiskRom { get; set; } = "";
    public bool MsxFm { get; set; } = true;
    public bool MsxMouse { get; set; }
    public string CbmFirmware { get; set; } = "auto";
    public string CbmVic20Roms { get; set; } = "";
    public string CbmC64Roms { get; set; } = "";
    public string Cbm1541Rom { get; set; } = "";
    public string C64Sid { get; set; } = "6581";
    public string Vic20Memory { get; set; } = "auto";
    public int CbmBorder { get; set; }
    public bool C64SwapJoysticks { get; set; }
    /// <summary>Atari 400/800/XL/XE (Emulation &gt; Atari computers): the model (800 / xl / xe), video standard (auto / ntsc /
    /// pal), the OS (auto: the originals when set; builtin) and the user's ROMs (a zip, folder or file: the OS and BASIC).</summary>
    public string A8Model { get; set; } = "xl";
    public string A8Video { get; set; } = "auto";
    public string A8Firmware { get; set; } = "auto";
    public string A8Roms { get; set; } = "";

    /// <summary>FM Towns (Emulation &gt; FM Towns): firmware (auto / builtin / original), the user's ROM set (a folder or zip with
    /// fmt_sys.rom, fmt_dos.rom, fmt_fnt.rom and optionally fmt_dic.rom) and the mouse in the second pad port.</summary>
    public string TownsFirmware { get; set; } = "auto";
    public string TownsRoms { get; set; } = "";
    public bool TownsMouse { get; set; }
    /// <summary>PlayStation (Settings &gt; PlayStation): the BIOS file the user chose for every region ("" = the library's for the
    /// disc's region; the file is read where it is) and fast boot (the disc's program starts where the BIOS shows its intro).</summary>
    public string Ps1Bios { get; set; } = "";
    /// <summary>PlayStation: BeamRacer's built-in BIOS in place of the user's file.</summary>
    public bool Ps1BuiltInBios { get; set; }
    public bool Ps1FastBoot { get; set; }
    /// <summary>PlayStation picture enhancements (Settings &gt; PlayStation; Ps1Core Psx.Enhance.cs): precise geometry, perspective-
    /// correct textures and subpixel rasterising (the last two need the first). Picture only: off is the console's picture.</summary>
    public bool Ps1PreciseGeometry { get; set; }
    public bool Ps1PerspectiveCorrect { get; set; }
    public bool Ps1SubpixelRaster { get; set; }
    /// <summary>How the SPU's voices read between samples for what is heard (Emulation &gt; PlayStation &gt; Sound interpolation),
    /// as <see cref="SnesInterpolation"/>.</summary>
    public int Ps1Interpolation { get; set; }
    /// <summary>PlayStation: every game uses the shared memory cards (NesCore.MemoryCards.Ps1CardChoice.SharedFile) unless it chose
    /// its own; the games' choices by name ("own" or "shared"; a game not listed follows this setting).</summary>
    public bool Ps1SharedCards { get; set; }
    public Dictionary<string, string> Ps1CardChoices { get; set; } = new();
    /// <summary>What the controller ports hold (Emulation &gt; the system &gt; Controller ports): "snes:Port 2" = "Super Scope";
    /// a port that is not here holds a pad (EmulatorHost.PlugKey).</summary>
    public Dictionary<string, string> PortDevices { get; set; } = new();
    /// <summary>More PlayStation picture enhancements: the internal resolution (1-8 times the console's; Android at most 4), true
    /// colour (no dithering), widescreen (16:9, needs precise geometry), texture filtering and, with it, 2D kept sharp.</summary>
    public int Ps1Scale { get; set; } = 1;
    public bool Ps1TrueColour { get; set; }
    public bool Ps1Widescreen { get; set; }
    public bool Ps1TextureFilter { get; set; }
    public bool Ps1Sharp2D { get; set; } = true;
    /// <summary>PlayStation: a memory card in slot 2 too (its contents follow slot 1's in the game's battery save), and the pads
    /// start in analog mode (DualShock) instead of digital.</summary>
    public bool Ps1Card2 { get; set; }
    public bool Ps1Analog { get; set; }
    /// <summary>Nintendo 64 (Settings &gt; Nintendo 64): the save type ("auto", "eeprom4k", "eeprom16k", "sram", "flash"), the
    /// Expansion Pak, the controllers plugged in (1-4) and the pak in each ("controller", "rumble", "none").</summary>
    public string N64SaveType { get; set; } = "auto";
    public bool N64ExpansionPak { get; set; } = true;
    public int N64Controllers { get; set; } = 4;
    public string[] N64Paks { get; set; } = ["controller", "none", "none", "none"];
    /// <summary>Saturn (Settings &gt; Saturn): the BIOS file the user chose for every region ("" = the library's for the disc's
    /// region), the region ("auto" the disc's, "jp", "us", "eu": SaturnCore.SaturnRegion) and the clock set to the computer's
    /// time at power on.</summary>
    public string SaturnBios { get; set; } = "";
    public string SaturnRegion { get; set; } = "auto";
    public bool SaturnSetClock { get; set; } = true;
    /// <summary>Six-button pads on the Mega Drive (else three-button pads, for the few games that misread a six-button pad).</summary>
    public bool MdSixButton { get; set; } = true;
    /// <summary>The Mega Drive Model 1's output low-pass filter (a softer, console-like sound).</summary>
    public bool MdLowPass { get; set; } = true;
    /// <summary>The PC Engine's console: "auto" (a "(Japan)" game on a PC Engine, others on a TurboGrafx-16), "pce" or "tg16".</summary>
    public string PceRegion { get; set; } = "auto";
    /// <summary>The PC Engine's multitap (five pads; games for one or two players work with it too).</summary>
    public bool PceMultitap { get; set; } = true;
    /// <summary>Six-button pads (Avenue Pad 6) on the PC Engine (else two-button pads: a few games misread a six-button pad).</summary>
    public bool PceSixButton { get; set; }
    /// <summary>The YM2612's "ladder effect" (the Model 1 DAC's distortion near zero, which quiet FM notes are known by).</summary>
    public bool MdLadder { get; set; } = true;
    /// <summary>Camera and tilt cartridges (Game Boy Camera, MBC7).</summary>
    public GbSensorSettings GameBoySensors { get; set; } = new();

    /// <summary>Lua scripting: recent script files, auto-reload on change, burn the overlay into screenshots.</summary>
    public List<string> LuaRecent { get; set; } = new();
    public bool LuaAutoReload { get; set; } = true;
    public bool LuaScreenshotOverlay { get; set; } = true;

    /// <summary>Palette id (see NesCore.Palettes), custom .pal path and NTSC generator parameters.</summary>
    public int PaletteId { get; set; }
    public string PaletteFile { get; set; } = "";
    public double NtscHue { get; set; }
    public double NtscSaturation { get; set; } = 1;
    public double NtscBrightness { get; set; }
    public double NtscContrast { get; set; } = 1;
    public double NtscGamma { get; set; } = 1;

    /// <summary>Save sync folder (File > Battery Save > Sync folder): battery saves and save states are mirrored both ways with this
    /// folder (e.g. inside Google Drive / OneDrive / Syncthing), newest wins; the Android app can share the same folder. Null = off.</summary>
    public string? SyncFolder { get; set; }
    /// <summary>RetroAchievements: account name and API token from the last login (the password is never stored), hardcore
    /// mode, and the unlock sound.</summary>
    public string RaUser { get; set; } = "";
    public string RaToken { get; set; } = "";
    public bool RaHardcore { get; set; }
    public bool RaSound { get; set; } = true;
    /// <summary>Where achievement popups go: <see cref="RaNotifyWindows"/> (default), <see cref="RaNotifyInGame"/> or <see cref="RaNotifyBoth"/>.</summary>
    public int RaNotify { get; set; } = RaNotifyWindows;
    public const int RaNotifyWindows = 0, RaNotifyInGame = 1, RaNotifyBoth = 2;

    /// <summary>Netplay host: offer the "send the game to players who don't have it" choice in the Host dialog (each session still
    /// asks the host to confirm they may share the file; off by default there). False hides the choice: the game is never sent.</summary>
    public bool NetplayRomSending { get; set; } = true;
    /// <summary>Folder with No-Intro DAT files (read only): netplay names games with them (title, region, revision). Empty = file names.</summary>
    public string NetplayDatFolder { get; set; } = "";

    /// <summary>Video recording (File > Video options): picture, size, quality, sound (NesCore.Video).</summary>
    public NesCore.Video.VideoOptions Video { get; set; } = new();
    /// <summary>Folder of the last recording ("Record video..." starts there); empty = <see cref="DefaultVideoDir"/>.</summary>
    public string VideoFolder { get; set; } = "";
    /// <summary>Where Record video starts: the last recording's folder while it exists, else <see cref="DefaultVideoDir"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string EffectiveVideoDir => VideoFolder is { Length: > 0 } d && Directory.Exists(d) ? d : DefaultVideoDir;

    /// <summary>Game library window (folder, favourites, play history, layout), see LibraryForm.</summary>
    public LibrarySettings Library { get; set; } = new();
    /// <summary>Plugin DLLs the user allowed, refused or switched off (docs/PLUGINS.md).</summary>
    public PluginTrustSettings Plugins { get; set; } = new();
    /// <summary>Plugin platforms' settings (their schemas), by platform id; per-game values too.</summary>
    public NesCore.Systems.PluginSettings PlatformSettings { get; set; } = new();
    /// <summary>Test runs (--selftest): never write settings.json.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool NoSave { get; set; }

    /// <summary>Portable mode: a "portable.txt" next to the exe keeps settings, saves and screenshots in a UserData folder
    /// beside it (the portable zip ships with that file); otherwise %AppData%\BeamRacer (see <see cref="InstalledDir"/>).</summary>
    public static bool Portable { get; } = File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.txt"));
    /// <summary>Test runs (--selftest, --pacing) redirect all user data here so they never touch the real saves.</summary>
    public static string? TestDir { get; set; }
    /// <summary>The folder settings.json lives in (plugins keep their data under it).</summary>
    public static string DataFolder => Dir;
    static string Dir => TestDir ?? (Portable
        ? Path.Combine(AppContext.BaseDirectory, "UserData")
        : InstalledDir);
    /// <summary>%AppData%\BeamRacer; an install from before the rename keeps its %AppData%\NesEmu folder (used in place,
    /// never moved) as long as there is no BeamRacer folder.</summary>
    static string InstalledDir => _installedDir ??= PickInstalledDir(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
    static string? _installedDir;
    /// <summary>The data folder under <paramref name="appData"/>: "BeamRacer", or the legacy "NesEmu" when only that one exists.</summary>
    public static string PickInstalledDir(string appData)
    {
        string current = Path.Combine(appData, "BeamRacer"), legacy = Path.Combine(appData, "NesEmu");
        return !Directory.Exists(current) && Directory.Exists(legacy) ? legacy : current;
    }
    static string FilePath => Path.Combine(Dir, "settings.json");
    /// <summary>The settings folder (%AppData%\BeamRacer or a legacy %AppData%\NesEmu, UserData in portable mode).</summary>
    public static string DataDir => Dir;
    public static string ScreenshotDir => Path.Combine(Dir, "Screenshots");
    /// <summary>Where recordings go unless the user picks another folder: Videos\BeamRacer (test runs: their own folder).</summary>
    public static string DefaultVideoDir => TestDir != null ? Path.Combine(TestDir, "Videos")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "BeamRacer");
    public static string SaveDir => Path.Combine(Dir, "saves");
    /// <summary>Save sync bookkeeping (NesCore.Sync.SyncManifest) and downloaded box art (NesCore.Library.BoxArtCache).</summary>
    public static string SyncManifestPath => Path.Combine(Dir, "sync-manifest.tsv");
    public static string BoxArtDir => Path.Combine(Dir, "boxart");
    /// <summary>Netplay patches the user chose to keep (received from a host; never written next to their ROMs).</summary>
    public static string NetplayPatchDir => Path.Combine(Dir, "netplay-patches");
    /// <summary>RetroAchievements: offline unlock queue and badge image cache.</summary>
    public static string AchievementsDir => Path.Combine(Dir, "achievements");

    /// <summary>Indented; '+' and quotes in binding texts ("Pad Back+RB") written as they are, not \u escapes.</summary>
    public static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Set when settings.json could not be read: the defaults are used and the bad file was kept as settings.json.bad (for a message).</summary>
    public static string? LoadError { get; private set; }

    public static Settings Load() => Load(FilePath);

    /// <summary>Reads a settings file; a missing file gives the defaults. A file that cannot be parsed is renamed to *.bad (so the next
    /// Save does not silently overwrite the user's settings with the defaults) and <see cref="LoadError"/> says why.</summary>
    /// <summary>Settings from settings.json's text, every part present and in range (as <see cref="Load(string)"/> reads them).</summary>
    public static Settings FromJson(string json)
    {
        var st = JsonSerializer.Deserialize<Settings>(json) ?? new Settings();
        st.Display ??= new(); st.Display.Normalize(); st.InputDisplay = (st.InputDisplay ?? NesCore.InputDisplayOptions.Default).Normalize(); st.Video ??= new(); st.Video.Normalize();
        st.Library ??= new(); st.Plugins ??= new(); st.PlatformSettings ??= new(); st.RecentFiles ??= new(); st.RecentBarcodes ??= new(); st.PatchedGames ??= new();
        st.HdPackPaths ??= new(); st.KeyboardMaps ??= new();
        return st;
    }

    public static Settings Load(string path)
    {
        LoadError = null;
        try
        {
            if (File.Exists(path))
                return FromJson(File.ReadAllText(path));
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            LoadError = $"{Path.GetFileName(path)} could not be read ({e.Message}); default settings are used";
            try { File.Copy(path, path + ".bad", true); LoadError += $" and the file was kept as {Path.GetFileName(path)}.bad"; }
            catch (IOException) { } // could not keep a copy: the message still tells the user
            catch (UnauthorizedAccessException) { }
        }
        return new Settings();
    }

    public void Save()
    {
        if (NoSave) return;
        byte[] data = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(this, JsonOptions));
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                // write-then-rename: a crash or full disk mid-write must not leave a truncated settings.json behind
                NesCore.Sync.SaveSync.WriteAtomic(FilePath, data);
                return;
            }
            // a virus scanner or an indexer can hold the file for a moment (a change was lost now and then): try again, briefly
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 3) { Thread.Sleep(20); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; } // read-only folder etc.: settings just are not kept
        }
    }

    public void AddRecent(string path, string? patch = null)
    {
        string item = PatchedGame.EncodeRecent(path, patch);
        RecentFiles.RemoveAll(p => string.Equals(p, item, StringComparison.OrdinalIgnoreCase));
        RecentFiles.Insert(0, item);
        if (RecentFiles.Count > 10) RecentFiles.RemoveRange(10, RecentFiles.Count - 10);
    }

    public void RemoveRecent(string path, string? patch = null)
    {
        string item = PatchedGame.EncodeRecent(path, patch);
        RecentFiles.RemoveAll(p => string.Equals(p, item, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The remembered ROM + patch combination, or null.</summary>
    public PatchedGame? FindPatched(string rom, string patch)
    {
        string k = PatchedGame.KeyFor(Full(rom), Full(patch));
        return PatchedGames.FirstOrDefault(g => g.KeyOf() == k);
    }

    /// <summary>Remembered patches of a ROM, most recently played first.</summary>
    public List<PatchedGame> PatchesOf(string rom)
    {
        string r = Full(rom);
        return PatchedGames.Where(g => string.Equals(Full(g.Rom), r, StringComparison.OrdinalIgnoreCase)).OrderByDescending(g => g.LastPlayed).ToList();
    }

    /// <summary>Records a play of a ROM + patch: adds the combination (default name) if new, updates its last-played time.</summary>
    public PatchedGame RememberPatched(string rom, string patch, long unixMs)
    {
        var g = FindPatched(rom, patch);
        if (g == null)
        {
            g = new PatchedGame { Rom = Full(rom), Patch = Full(patch), Name = PatchedGame.DefaultName(rom, patch) };
            PatchedGames.Add(g);
        }
        g.LastPlayed = unixMs;
        return g;
    }

    /// <summary>Forgets a combination (library entry, recent-files entry); the ROM, the patch and the saves stay on disk.</summary>
    public void ForgetPatched(PatchedGame g)
    {
        PatchedGames.Remove(g);
        RemoveRecent(g.Rom, g.Patch);
    }

    /// <summary>Name to show for a ROM + optional patch (window title): the remembered name, else "rom name [patch name]".</summary>
    public string DisplayName(string rom, string? patch)
        => patch == null ? Path.GetFileNameWithoutExtension(rom)
         : FindPatched(rom, patch) is { Name.Length: > 0 } g ? g.Name : PatchedGame.DefaultName(rom, patch);

    static string Full(string p) { try { return Path.GetFullPath(p); } catch { return p; } }
}
