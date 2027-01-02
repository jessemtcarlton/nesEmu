using System.IO.Compression;
using System.Text;
using NesCore;

// Headless test runner.
//   NesTest nestest <nestest.nes> <nestest.log> [maxLines]
//   NesTest blargg <rom-or-dir>... [--frames N] [--shots <dir>]   (blargg $6000 protocol; dirs searched recursively)
//   NesTest shot <rom> <frames> <out.png> [--hold <buttons>@<frame>] [--reset <frame>]
//   NesTest frames <rom> <frames>                                   (speed benchmark)
//   NesTest fuzz [--seed N] [--iters N] [--secs N] [--jobs N] [--only a,b] [--out dir]   (mutation fuzzer for every file/packet parser, see FuzzTest.cs)
//   NesTest leaktest [dir] [--rounds N] [--max N]                   (load/run/state/movie/rewind every ROM repeatedly; heap and handles must not grow)
//   NesTest shot <rom> <frames> <out.png> [input options, see InputOpts.cs]; inputtest   (controller devices)
//   NesTest inputdevtest   (shared device kinds and plugs, light guns, mice, multitaps, the arcade panel; movies and netplay)
//   NesTest wav <rom> <seconds> <out.wav> [--press <hex>@<from>-<to>]...   (render audio to a 16-bit mono WAV)
//   NesTest nsfwav <file.nsf> <track> <seconds> <out.wav> [--rate <hz>]   (render one NSF track (1-based) to a WAV)
//   NesTest audiotest                                               (poke expansion-audio chips, check frequencies)
//   NesTest accuracycoin <AccuracyCoin.nes> [--quiet] [--only <name>] [--shot out.png]   (all AccuracyCoin tests)
//   NesTest chipstudio [--part pitch|mute|registers|taps|loop|song|export|midi|hostile] (chip debugger, loop, studio, MIDI; ChipStudioTest*.cs)
//   NesTest musictest [--sweep <dir>]                             (music player: playlists, path rules, every format's engine, hostile rips; MusicTest*.cs)
//   NesTest nsftest [--root <dir with testroms/>]                  (NSF/NSFe/NSF2 player: fixtures + blargg NSF builds)
//   NesTest testsuite [--root <dir with testroms/>] [--serial]     (every machine-checkable test ROM, CI summary)
//   NesTest ratest [--verbose]                                     (RetroAchievements runtime port vs rcheevos test vectors, hash, client)
//   NesTest tvframetest [--out dir] [--rom file] [--frames n]       (TV frames for the CRT filter: layout, alpha, cache, previews)
//   NesTest rotationtest                                           (picture rotation and the tube's mounting: layout, aiming, CPU filters)
//   NesTest signaltest [rom]                                       (the signal stage: RGB / S-Video / composite / RF under every screen)
//   NesTest pal60test [palRom] [ntscRom] [--seconds N]             ("Run 50 Hz games at 60 Hz": rates, lock, identity, audio)
//   NesTest slowdowntest [romDir] [--frames N]                    ("Reduce slowdown": identity when off, lag frames, audio, blocking)
//   NesTest gbtest [--root <dir with testroms/>] [--only <text>] [--verbose]   (Game Boy core: test ROMs in testroms/gb, states, determinism)
//   NesTest gbboot [build | shot <dir>] [--verbose] [--original <dmg.bin> <cgb.bin>]   (built-in Game Boy boot programs, GbBootTest.cs)
//   NesTest sneschips [sweep <dir> <outdir> [--seconds S]]   (Super NES enhancement-chip replacements, SnesChipTest.cs)
//   NesTest msutest   (the Super NES MSU-1 add-on on synthetic files: registers, tracks, loop, volume, mixing, zip, save states; SnesMsuTest.cs)
//   NesTest snesscrolltest [--roms <dir>]   (Super NES BGnHOFS write-twice and HDMA started mid-frame, synthetic ROMs; --roms Aladdin and Earthworm Jim; SnesScrollTest.cs)
//   NesTest statelayouts <dir> [--core <name>] [--state <rom> <stem>]   (an earlier build's save-state layouts of a core, or a Super NES fixture state of it; scripts/state-layouts.sh)
//   NesTest gbframes <rom> [frames] [--model dmg|cgb]; gbshot <rom> <frames> <out.png>   (Game Boy speed, screenshot)
//   NesTest hiresshot <rom|zip> <frames> <out-prefix> [--scale 2|3|4] [--smooth] [--press frame:hex]... [--bench N]   (high-resolution Mode 7 / rotation: before / after pictures and speed, HiResShot.cs)
//   NesTest gbsensortest [--verbose]; gbsensorshot <rom|zip> <script> <outdir> [--model dmg|cgb] [--picture png]   (Game Boy Camera / MBC7 tilt, GbSensorTest.cs)
//   NesTest scoreboard [--root <dir with testroms/>] [--mesen <Mesen.exe>] [--out md]   (docs/accuracy/scoreboard.md, see Scoreboard.cs)
//   NesTest gbatest [--root <dir with testroms/>] [--only <text>] [--part cpu|roms|bios|hw|state|save] [--max N] [--verbose]
//                                                                  (Game Boy Advance core: ARM7TDMI single-step, test ROMs, BIOS, states)
//   NesTest z80test [--root <dir with testroms/>] [--only <file>] [--part ss|zex|zexdoc|zexall] [--max N] [--verbose]   (Z80: single-step JSON, ZEXDOC/ZEXALL)
//   NesTest mos6502test [--root <dir with testroms/>] [--set 6502|synertek65c02|wdc65c02|rockwell65c02] [--only <file>] [--part ss|dormann] [--max N] [--verbose]   (6502 family: SingleStepTests 65x02, Dormann functional / decimal)
//   NesTest vic6560test [--verbose]                               (VIC-20 video / sound chip 6560 / 6561 alone, Vic6560Test.cs)
//   NesTest viciitest                                              (Commodore 64 VIC-II: timing, modes, sprites, borders; VicIITest.cs)
//   NesTest addontest [--part unit|st|bs|probe|trace] [--sets dir] [--st-bios f] [--bs-bios f] [--frames n] [--shots dir] [--jobs n] [--json dir]   (Sufami Turbo / Satellaview)
//   NesTest vbtest [--part cpu|games|state] [--roms dir] [--shots dir] [--frames n] [--jobs n] [--json file]; vbshot <rom|zip> <frames> <out.png> [--mode anaglyph|left|sbs|cross]   (Virtual Boy core)
//   NesTest vrtest [--part stereo|cardboard|qr|xr|layout] [--vb <rom|zip>] [--shots dir]   (3-D glasses, stereo views, Cardboard, QR reader, OpenXR session, VrTest.cs)
//   NesTest pmtest [--part cpu|games|state] [--roms dir] [--shots dir] [--frames n] [--jobs n]   (Pokémon Mini core)
//   NesTest gwtest [--part cpu|games|state] [--roms dir] [--shots dir] [--frames n]   (Game & Watch core)
//   NesTest gwarttest [--part bzip2|rle|mgw|map|builtin|compose|fallback] [--mgw dir] [--roms dir] [--shots dir] [--frames n] [--map draft.gwart]...; gwarttest --segments <rom|zip> [--hold <button>@<from>-<to>]... [--line <hex>@<from>-<to>] [--levels]   (Game & Watch artwork from .mgw packages, GwArtTest.cs)
//   NesTest mos6502test [--root <dir with testroms/>] [--set 6502|synertek65c02|wdc65c02|rockwell65c02] [--only <file>] [--part ss|dormann] [--max N] [--verbose]   (6502 family: SingleStepTests 65x02, Dormann functional / decimal)
//   NesTest ym2612test   (Mega Drive FM chip alone: pitch, scale, DAC, timers, busy, release, spam, state, speed)
//   NesTest m68ktest [--root <dir with testroms/>] [--only <file>] [--max N] [--jobs N] [--show N] [--verbose]   (68000: SingleStepTests 680x0 JSON)
//   NesTest dcachetest [--part smc|games|speed] [--frames N] [--state-every N] [--mcdbios builtin|<dir>] [game...]   (cached vs plain interpreters)
//   NesTest marstest <rom> [--frames N] [--trace] [--shot <png>] [--input]   (one 32X game: SH-2 / 68000 state, timing, MarsTest.cs)
//   NesTest marsboot [build]   (the built-in 32X boot programs: committed bytes = assembled sources, MarsBootTest.cs)
//   NesTest x86test [--dir <MOO folder>] [--only <file>|extra] [--max N] [--jobs N] [--show N]   (80386: SingleStepTests 80386 real mode + protected-mode checks, X86Test.cs)
//   NesTest fmtownsprobe --roms <folder> --disc <image> [--frames N] [--png N] [--io] [--dma] [--irqs F0-F1] [--inject ...]   (FM Towns: the CD drive investigation tool, FmTownsProbe.cs)
//   NesTest fmtownssweep <folder> --roms <folder> [--seconds N] [--jobs 1|2] [--json <file>]   (FM Towns: boots every disc image in a folder, no pictures kept; FmTownsProbe.cs)
//   NesTest fmtownstest [--roms <folder or zip>]   (FM Towns: chips, floppy and CD images, input; with the user's ROMs a self-written boot floppy, states, determinism, FmTownsTest.cs)
//   NesTest ps1bios [build|probe|trace] [--bios file] ...   (BeamRacer's built-in PlayStation BIOS: committed bytes = assembled sources, the functions, events, threads, interrupts, boot, files and cards; Ps1BiosTest*.cs)
//   NesTest ps1test [--bios file|builtin] [--disc path]... [--frames N] [--shots dir] [--json file]   (PlayStation: CPU, GTE, GPU pixels, DMA, timers, CD on a synthetic disc, pad and card, states; with the BIOS boot checks, Ps1Test.cs)
//   NesTest cardtest [--real dir]   (the memory card manager: PlayStation cards, Sega CD and PC Engine backup RAM, Saturn backup memory, the shared cards, the running game's memory read-only; --real lists a folder's cards, read only, CardTest.cs)
//   NesTest saturntest [--bios file] [--disc path] [--frames N]   (Saturn: SH-2 fetch, SCU DSP / DMA / interrupts, SMPC, VDP2 and VDP1 pixels, CD block on a synthetic disc, SCSP and 68EC000, states; with a BIOS a boot check, SaturnTest.cs)
//   NesTest ps1probe <disc|none|file.exe> --bios <file> [--frames N] [--every K] [--shots dir] [--fast] [--tty]   (PlayStation boot investigation, Ps1Probe.cs)
//   NesTest sh2test [--root <dir with testroms/>] [--only <file>|extra] [--max N] [--show N] [--bench]   (SH-2: SH-4 single-step data + hand-written, Sh2Test.cs)
//   NesTest mdtest [--part units|roms|state|audio] [--sets <ROM-set root>] [--shots dir]; mdshot <rom|zip> <frames> <out.png>; mdprobe <rom|zip> [--frames n] [--pc lo-hi] [--watch addr] [--vdpregs] [--trail] ... (where a cartridge stops, MdProbe.cs); mdbench <rom|zip>... [--frames N]   (Mega Drive core)
//   NesTest smstest [--root <dir with testroms/>] [--part roms|state] [--shots dir]; smsshot <rom|zip> <frames> <out.png> [--model sg|sms|gg]   (Sega 8-bit core)
//   NesTest familybasictest [--part unit|real] [--cart <rom|zip>] [--tape <wav|zip>] [--seconds n] [--shots dir]   (Family BASIC keyboard and Data Recorder)
//   NesTest coretest                                               (system-neutral services on a non-NES test core, CoreTest.cs)
//   NesTest statewalk [gb] [gbc] [snes] [gba] [pce] [md] [sms]     (hostile state-file walk of the cores alone, CoreTest.StateWalk.cs)
//   NesTest keyboardtest                                           (emulated keyboards: typing, bindings, movies, netplay, display, Lua; KeyboardTest.cs)
//   NesTest mediatest                                              (removable media: commands, bay, overlays, states, sets, CD images and CHD; MediaTest.cs)
//   NesTest archivetest [--fuzz N] [--list <file.7z>]              (the 7z reader: coders, games and discs in 7z, refusals, fuzzing; --list: names only; ArchiveTest.cs)
//   NesTest chdverify <file.chd|dir>... [--extract <dir>]          (decode every hunk of CHDs, check CRCs and SHA-1s, speed; ChdVerify.cs)
//   NesTest scdprobe <disc> [--bios builtin|dir] [--frames n] [--trace f] [--romdiff hex] [--wmap] ...  (where a Sega CD disc stops; ScdProbe.cs)
//   NesTest scdromcall <disc> <bios dir> <hex addr> [--frames n] [--a1 hex ...]         (a black-box call of a boot ROM routine on an original BIOS; ScdProbe.cs)
//   NesTest scdref <cue> <bios dir> <out dir> [--frames n] [--at f,f] [--press f] [--side ref|ours|both] [--cdd]   (Sega's BIOS on the reference core and BeamRacer side by side; ScdRef.cs)
//   NesTest cbmdisktest [--sets <dir>] [--rom <1541 zip>]           (Commodore disks: GCR, D64/G64/NIB, CBM DOS, virtual drive and 1541 on the IEC bus)
//   NesTest playstationtest                                        (DualShock 4 / DualSense reports, button names, motion to tilt)
//   NesTest videotest [--out dir] [--rom nes] [--gbrom gb] [--frames n]; videotest check <file.mp4> [--seconds s]   (video recording, VideoTest.cs)
//   NesTest gamerig <profile> <rom> --out <dir> [--frames N] [--shot-every N]   (plays a game with cheats + an input policy: movie, per-level states, shots; GameRig.cs)
//   NesTest compat <dir|rom|@list>... [--seconds 60] [--jobs N] [--csv f] [--md f] [--shots dir]   (library sweep, NES, Game Boy, Sega; --json writes the docs site's compat data; CompatTest.cs)
//   NesTest datachtest <NES set dir>    (the Datach games take a barcode swipe at their card prompt; DatachTest.cs)
//   NesTest layertest [--roms dir] | layertest game <rom> [--seconds S] [--documented-vpc] [--film dir [--every N]] | layertest sheet <dir> <prefix>   (hidden-layer check: SuperGrafx regression, per-layer table, films; LayerTest.cs)
//   NesTest layerview [--roms dir] [--games N] [--bookkeeping] | layerview game <rom> [--every N]   (the layer switches: each layer hidden, alone, in front, on every covered set; the save state unchanged; locks on a host; Lua; the layer hotkeys; LayerViewTest.cs)
//   NesTest strictsweep <set dir>... [--sample 100] [--seconds 20] [--jobs 2] [--examples K] [--tsv f] [--match text] [--context]   (strict-hardware mode on licensed games: warnings per rule, a survey, StrictSweep.cs)
//   NesTest lrtest [--dll dir] [--frames N] [--sets dir] [--only fam,...]   (libretro binding, host, exported cores vs the direct cores; Libretro/LrTest.cs)
//   NesTest lrcompare run [--system id,...] [--count 20] [--frames 1800] [--jobs 2] [--json docs/site/data/compare]   (BeamRacer vs reference libretro cores; Libretro/LrCompare.cs)
//   NesTest lrcompare replay <core.dll|ours> <rom> <inputs> [--frames N] [--words 16,5A] [--locate ram.bin --at F] [--dump-ram f --at F]   (one game under recorded inputs, RAM words each frame; Libretro/LrReplay.cs)
//   NesTest helptest [--root <repo>] [--verbose]   (the in-app help: every embedded page parsed, links, anchors, pictures, context topics, search; HelpTest.cs)
//   NesTest docsite [--html <outdir>]; docsite import <file> --set <id> ...   (documentation site pages from docs/site/data, DocSite.cs, CompatJson.cs)
//   NesTest diagrams [--root <repo>] [--check] [--only <name>]   (block diagrams: docs/site/diagrams/*.txt drawn to docs/site/img/diagrams/*.png and .svg; Diagrams/)
//   NesTest baseline record|check <file.json> [--set <folder under --roms>] ...   (regression hashes, Baseline.cs; baselines/*.json)

Limits.Init();

switch (Environment.GetEnvironmentVariable("NES_REGION")?.ToLowerInvariant())
{
    case "pal": Cartridge.ForceRegion = Region.Pal; break;
    case "ntsc": Cartridge.ForceRegion = Region.Ntsc; break;
    case "dendy": Cartridge.ForceRegion = Region.Dendy; break;
}

// chip revisions for blargg / shot / accuracycoin runs: NES_CPU=2a03|2a03g|2a07|ua6527p..., NES_PPU=2c02e|2c03b|2c05-02|2c07|ua6538...
RevEnv.Cpu = ConsoleRevisions.ParseCpu(Environment.GetEnvironmentVariable("NES_CPU"));
RevEnv.Ppu = ConsoleRevisions.ParsePpu(Environment.GetEnvironmentVariable("NES_PPU"));

if (Environment.GetEnvironmentVariable("NES_GAMEDB") == "0") GameDb.Enabled = false; // header-only loading (A/B against the game DB)

return args.Length == 0 ? Usage() : args[0] switch
{
    "nestest" => NesTest(args),
    "blargg" => Blargg(args),
    "shot" => Shot(args),
    "fbhash" => FbHashCmd(args),
    "frames" => Bench(args),
    "statetest" => StateTest(args),
    "statecompat" => StateCompatTest.Run(args),
    "statelayouts" => SnesStateLayouts.Run(args),
    "ziptest" => ZipTest(args),
    "jamtrace" => CompatTest.JamTrace(args),
    "dump" => Dump(args),
    "probe" => Probe(args),
    "trace" => Trace(args),
    "wav" => AudioTools.Wav(args),
    "nsfwav" => AudioTools.NsfWav(args),
    "audiotest" => AudioTools.AudioTest(),
    "stretchtest" => StretchTest.Run(args),
    "audioviewtest" => AudioViewTest.Run(),
    "fdstest" => FdsTest.Run(args),
    "fdsbiostest" => FdsBiosTest.Run(args),
    "mappertest" => MapperTest.Run(),
    "uniftest" => UnifTest.Run(),
    "ssbench" => RewindTest.Bench(args),
    "rewindtest" => RewindTest.Run(args),
    "debugtest" => DebugTest.Run(args),
    "compat" => CompatTest.Run(args),
    "datachtest" => DatachTest.Run(args),
    "layertest" => LayerTest.Run(args),
    "layerview" => LayerViewTest.Run(args),
    "lrtest" => LrTest.Run(args),
    "lrcompare" => LrCompare.Run(args),
    "diff" => DiffTest.Run(args),
    "dbgen" => DbGen.Run(args),
    "dbcheck" => DbGen.Check(args),
    "baseline" => Baseline.Run(args),
    "docsite" => DocSite.Run(args),
    "diagrams" => DocDiagrams.DiagramsCommand.Run(args),
    "zappertest" => ZapperTest.Run(),
    "tvframetest" => TvFrameTest.Run(args),
    "rotationtest" => RotationTest.Run(),
    "signaltest" => SignalTest.Run(args),
    "palettetest" => PaletteTest.Run(args),
    "pc10test" => PaletteTest.RunPc10(),
    "cheattest" => CheatTest.Run(args),
    "cheatsystest" => CheatSystemsTest.Run(args),
    "chtdbgen" => CheatDbTool.Gen(args),
    "chtmatch" => CheatDbTool.Match(args),
    "chtdbtest" => CheatDbTool.Test(args),
    "ramsearchtest" => RamSearchTest.Run(args),
    "spritetest" => SpriteLimitTest.Run(args),
    "enhancetest" => EnhanceTest.Run(args),
    "patchtest" => PatchTest.Run(args),
    "filterbench" => FilterTest.Bench(args),
    "filtershots" => FilterTest.Shots(args),
    "ntsccal" => FilterTest.Calibrate(),
    "debugtest2" => DebugTest2.Run(args),
    "inputtest" => InputTest.Run(),
    "inputdevtest" => InputDevTest.Run(args),
    "familybasictest" => FamilyBasicTest.Run(args),
    "androidinputtest" => AndroidInputTest.Run(),
    "tvtest" => TvTest.Run(),
    "inputmaptest" => InputMapTest.Run(),
    "playstationtest" => PlayStationTest.Run(),
    "movietest" => MovieTest.Run(args),
    "tasall" => TasAllTest.Run(args),
    "netplaytest" => NetplayTest.Run(args),
    "rollbacktest" => RollbackTest.Run(args),
    "fuzz" => FuzzTest.Run(args),
    "leaktest" => LeakTest.Run(args),
    "luatest" => LuaTest.Run(args),
    "luashot" => LuaTest.Shot(args),
    "luarun" => LuaRun.Run(args),
    "pacingsim" => PacingSim.Run(args),
    "pal60test" => Pal60Test.Run(args),
    "shaders" => ShaderDump.Run(args),
    "runaheadtest" => RunAheadTest.Run(args),
    "coretest" => CoreTest.Run(args),
    "statewalk" => CoreTest.RunStateWalk(args),
    "keyboardtest" => KeyboardTest.Run(args),
    "mediatest" => MediaTest.Run(args),
    "archivetest" => ArchiveTest.Run(args),
    "chdverify" => ChdVerify.Run(args),
    "scdprobe" => ScdProbe.Run(args),
    "scdromcall" => ScdProbe.RomCall(args),
    "scdref" => ScdRef.Run(args),
    "cbmdisktest" => CbmDiskTest.Run(args),
    "plugintest" => CoreTest.RunPlugins(args),
    "videotest" => VideoTest.Run(args),
    "gamerig" => GameRig.Run(args),
    "slowdowntest" => SlowdownTest.Run(args),
    "hdpacktest" => HdPackTest.Run(args),
    "hdtiletest" => HdTileTest.Run(args),
    "accuracycoin" => AccuracyCoinTest.Run(args),
    "revisiontest" => RevisionTest.Run(args, (rom, frames) => RunBlargg(rom, frames, null)),
    "ratest" => global::NesTest.RaTest.Run(args),
    "libtest" => LibraryTest.Run(args),
    "frontendtest" => FrontendTest.Run(args),
    "helptest" => HelpTest.Run(args),
    "anaglyphprobe" => FrontendTest.AnaglyphProbe(args),
    "anaglyphsweep" => FrontendTest.AnaglyphSweep(args),
    "menuaudit" => MenuScopeTest.Audit(args),
    "menunames" => MenuNamesTest.Run(args),
    "settingsmodel" => SettingsModelTest.Run(args), // the Settings window's model and the separator rule (SettingsModelTest.cs)
    "settingspages" => SettingsPagesTest.Run(args) == 0 ? 0 : 1, // the Android Settings screen against the model (SettingsPagesTest.cs)
    "nsftest" => NsfTest.Run(args),
    "musictest" => MusicTest.Run(args),
    "chipstudio" => ChipStudioTest.Run(args),
    "nsfprobe" => NsfTest.Probe(args),
    "gbtest" => GbTest.Run(args),
    "inspecttest" => InspectTest.Run(args),
    "disasmtest" => DisasmTest.Run(args),
    "cpudebugtest" => CpuDebugTest.Run(args),
    "androidtoolstest" => AndroidToolsTest.Run(args),
    "idedebugtest" => IdeDebugTest.Run(args),
    "strictsweep" => StrictSweep.Run(args),
    "debugmutetest" => DebugMuteHostTest.Run(args),
    "gbboot" => GbBootTest.Run(args),
    "sneschips" => SnesChipTest.Run(args),
    "gbframes" => GbTest.Frames(args),
    "gbshot" => GbTest.Shot(args),
    "hiresshot" => HiResShot.Run(args),
    "gbsensortest" => GbSensorTest.Run(args),
    "gbsensorshot" => GbSensorTest.Shot(args),
    "snestest" => SnesTest.Run(args),
    "gsutest" => SuperFxTest.Run(args),
    "sa1test" => SnesSa1Test.Run(args),
    "addontest" => SnesAddOnTest.Run(args),
    "msutest" => SnesMsuTest.Run(args),
    "snesscrolltest" => SnesScrollTest.Run(args),
    "gbatest" => GbaTest.Run(args),
    "z80test" => Z80Test.Run(args),
    "mos6502test" => Mos6502Test.Run(args),
    "vic6560test" => Vic6560Test.Run(args),
    "sidtest" => SidTest.Run(args),
    "viciitest" => VicIITest.Run(args),
    "ataritest" => CoreTest.RunAtari(args),
    "lynxprobe" => LynxProbe.Run(args),
    "a26probe" => A26Probe.Run(args),
    "a78probe" => A78Probe.Run(args),
    "a52probe" => A52Probe.Run(args),
    "jagprobe" => JaguarProbe.Run(args),
    "jaguartest" => JaguarTest.Run(args),
    "ym2612test" => Ym2612Test.Run(args),
    "m68ktest" => M68kTest.Run(args),
    "dcachetest" => DecodeCacheTest.Run(args), // the cached interpreters against the plain ones (DecodeCacheTest.cs)
    "sh2test" => Sh2Test.Run(args),
    "x86test" => X86Test.Run(args),
    "fmtownstest" => FmTownsTest.Run(args),
    "ps1test" => Ps1Test.Run(args),
    "cardtest" => CardTest.Run(args), // the memory card manager's formats and rules (CardTest.cs)
    "saturntest" => SaturnTest.Run(args),
    "sndinterp" => SoundInterpTest.Tool(args), // the S-DSP's and SPU's sample interpolation on a game: WAVs, bands, speed (SoundInterpTest.Tool.cs)
    "n64test" => N64Test.Run(args),
    "ps1probe" => Ps1Probe.Run(args),
    "ps1bios" => Ps1BiosTest.Run(args),
    "fmtownsprobe" => FmTownsProbe.Run(args),
    "fmtownssweep" => FmTownsSweep.Run(args, (path, list) => CompatJson.Write(path, "fmtowns", "FM Towns", "NesTest fmtownssweep, 60 s per disc, original ROMs",
        "NesTest fmtownssweep --json", null, list.Select(r => new CompatJson.Entry(r.Title, r.Check, r.Reason)))),
    "marsboot" => MarsBootTest.Run(args),
    "marstest" => MarsTest.Run(args),
    "mdtest" => MdTest.Run(args),
    "segacdtest" => SegaCdTest.Run(args),
    "compatjsontest" => CompatJsonTest.Run(args),
    "cbmtest" => CbmTest.Run(args),
    "cbmprobe" => CbmTest.Probe(args),
    "msxtest" => MsxTest.Run(args),
    "msxshot" => MsxTest.ShotCmd(args),
    "msxmapscan" => MsxTest.MapScanCmd(args),
    "cbmshot" => CbmTest.ShotCmd(args),
    "cbmdebug" => CbmTest.DebugCmd(args),
    "mdshot" => MdTest.Shot(args),
    "mdprobe" => MdProbe.Run(args),
    "mdbench" => MdTest.Bench(args),
    "smstest" => SmsTest.Run(args),
    "pcetest" => PceTest.Run(args),
    "pcecdtest" => PceCdTest.Run(args),
    "smsshot" => SmsTest.Shot(args),
    "vbtest" => VbTest.Run(args),
    "vrtest" => VrTest.Run(args),
    "vbshot" => VbTest.Shot(args),
    "pmtest" => PmTest.Run(args),
    "gwtest" => GwTest.Run(args),
    "gwarttest" => GwArtTest.Run(args),
    "consolebench" => ConsoleBench.Run(args),
    "snesrun" => SnesTest.Boot(args),
    "snessweep" => SnesTest.Sweep(args),
    "testsuite" => TestSuite.Run(args, (rom, frames) => RunBlargg(rom, frames, null)),
    "scoreboard" => Scoreboard.Run(args, (rom, frames) => RunBlargg(rom, frames, null)),
    "mesenshot" => Scoreboard.MesenShot(args),
    _ => Usage(),
};

static int Usage()
{
    Console.WriteLine("usage: nestest <rom> <log> | blargg <rom|dir>... [--frames N] [--shots dir] | shot <rom> <frames> <out.png> | frames <rom> <n>");
    return 2;
}

static int NesTest(string[] a)
{
    var nes = new Nes();
    nes.LoadCartridge(Cartridge.Load(nes, a[1]));
    var lines = File.ReadAllLines(a[2]);
    int max = a.Length > 3 ? int.Parse(a[3]) : lines.Length;
    var cpu = nes.Cpu;
    cpu.PC = 0xC000; cpu.SP = 0xFD; cpu.P = 0x24; cpu.A = cpu.X = cpu.Y = 0;
    nes.CycleCount = 7;
    for (int i = 0; i < Math.Min(max, lines.Length); i++)
    {
        string l = lines[i];
        ushort pc = Convert.ToUInt16(l[..4], 16);
        byte A = Hex(l, "A:"), X = Hex(l, "X:"), Y = Hex(l, "Y:"), P = Hex(l, "P:"), SP = Hex(l, "SP:");
        long cyc = long.Parse(l[(l.IndexOf("CYC:") + 4)..].Trim());
        string got = $"PC:{cpu.PC:X4} A:{cpu.A:X2} X:{cpu.X:X2} Y:{cpu.Y:X2} P:{cpu.P:X2} SP:{cpu.SP:X2} CYC:{nes.CycleCount}";
        string exp = $"PC:{pc:X4} A:{A:X2} X:{X:X2} Y:{Y:X2} P:{P:X2} SP:{SP:X2} CYC:{cyc}";
        if (got != exp)
        {
            Console.WriteLine($"MISMATCH at log line {i + 1}:\n  log: {l}\n  exp: {exp}\n  got: {got}");
            if (i > 0) Console.WriteLine($"  prev log line: {lines[i - 1]}");
            return 1;
        }
        cpu.Step();
    }
    Console.WriteLine($"nestest: all {Math.Min(max, lines.Length)} lines match. ($02={nes.Peek(2):X2} $03={nes.Peek(3):X2})");
    return 0;

    static byte Hex(string l, string key) { int i = l.IndexOf(key, 48); return Convert.ToByte(l.Substring(i + key.Length, 2), 16); }
}

static int Blargg(string[] a)
{
    int maxFrames = 60 * 60;
    string? shots = null;
    var roms = new List<string>();
    for (int i = 1; i < a.Length; i++)
    {
        if (a[i] == "--frames") maxFrames = int.Parse(a[++i]);
        else if (a[i] == "--shots") shots = a[++i];
        else if (Directory.Exists(a[i])) roms.AddRange(Directory.GetFiles(a[i], "*.nes", SearchOption.AllDirectories).Order());
        else roms.Add(a[i]);
    }
    if (shots != null) Directory.CreateDirectory(shots);
    int pass = 0, fail = 0;
    foreach (var rom in roms)
    {
        string result; bool ok;
        try { (ok, result) = RunBlargg(rom, maxFrames, shots); }
        catch (Exception e) { ok = false; result = "EXCEPTION " + e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace; }
        if (ok) pass++; else fail++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {rom}");
        if (!ok) foreach (var line in result.Split('\n')) if (line.Trim().Length > 0) Console.WriteLine("        " + line.TrimEnd());
    }
    Console.WriteLine($"\n{pass} passed, {fail} failed");
    return fail == 0 ? 0 : 1;
}

static (bool, string) RunBlargg(string rom, int maxFrames, string? shots)
{
    var nes = new Nes(); nes.Ppu.RemoveSpriteLimit = Environment.GetEnvironmentVariable("NES_NOSPRITELIMIT") == "1";
    RevEnv.Apply(nes);
    nes.LoadCartridge(Cartridge.Load(nes, rom));
    bool started = false;
    int resetAt = -1; bool stale = false;
    for (int f = 0; f < maxFrames; f++)
    {
        nes.RunFrame();
        bool sig = nes.Peek(0x6001) == 0xDE && nes.Peek(0x6002) == 0xB0 && nes.Peek(0x6003) == 0x61;
        if (!sig)
        {
            // ROMs without the $6000 protocol print their result on screen
            if (f % 30 == 29)
            {
                string scr = ScreenText(nes);
                string name = Path.GetFileNameWithoutExtension(rom);
                if (scr.Contains("PASSED", StringComparison.OrdinalIgnoreCase)) return (true, scr);
                if (scr.Contains("FAILED", StringComparison.OrdinalIgnoreCase)) return (false, scr);
                if (scr.Contains("All tests complete")) return (true, scr); // nes_cpu_test5 (lists failures before this line)
                // 2005-era blargg tests show only a result code: $01 = pass, anything else = failure number
                var code = System.Text.RegularExpressions.Regex.Match(scr.Trim(), @"^\$([0-9A-F]{2})$");
                if (code.Success) return (code.Groups[1].Value == "01", scr);
                string[] crcs = name switch
                {
                    "dma_2007_read" => new[] { "159A7A8F", "5E3DF9C4" },
                    "double_2007_read" => new[] { "85CFD627", "F018C287", "440EF923", "E52F41A5" },
                    _ => Array.Empty<string>(),
                };
                if (crcs.Any(c => scr.Contains(c))) return (true, scr);
            }
            continue;
        }
        byte st = nes.Peek(0x6000);
        if (st == 0x80) { started = true; stale = false; continue; }
        if (st == 0x81)
        {
            if (stale) continue; // leftover from before the reset
            if (resetAt < 0) resetAt = f + 10;
            else if (f >= resetAt) { nes.Reset(); resetAt = -1; stale = true; }
            continue;
        }
        if (started)
        {
            string text = ReadText(nes);
            if (shots != null) SavePng(nes.Ppu.FrameBuffer, Path.Combine(shots, Path.GetFileNameWithoutExtension(rom) + ".png"));
            return (st == 0, $"status={st:X2}\n{text}");
        }
    }
    if (shots != null) SavePng(nes.Ppu.FrameBuffer, Path.Combine(shots, Path.GetFileNameWithoutExtension(rom) + ".png"));
    return (false, $"TIMEOUT after {maxFrames} frames (started={started}, $6000={nes.Peek(0x6000):X2}) PC={nes.Cpu.PC:X4}\n{ReadText(nes)}");
}

static string ReadText(Nes nes)
{
    var sb = new StringBuilder();
    for (ushort p = 0x6004; p < 0x7000; p++) { byte b = nes.Peek(p); if (b == 0) break; sb.Append((char)b); }
    return sb.ToString();
}

static int Shot(string[] a)
{
    var nes = new Nes(); nes.Ppu.RemoveSpriteLimit = Environment.GetEnvironmentVariable("NES_NOSPRITELIMIT") == "1";
    RevEnv.Apply(nes);
    nes.LoadCartridge(Cartridge.Load(nes, a[1]));
    int frames = int.Parse(a[2]);
    // optional input scripting, see InputOpts.cs (--press/--press2.., --turbo, --zapper, --paddle, --powerpad, --mic, --dev, --auto)
    var script = InputOpts.Parse(a, 4);
    if (script.Auto && InputDb.Suggest(nes.Cart!) is { } hc) script.Config = hc;
    if (script.Config is { } cfg) nes.InputConfig = cfg;
    Console.WriteLine($"input: {nes.InputConfig}");
    for (int i = 4; i < a.Length - 1; i++)
    {
        if (a[i] == "--palette") Palettes.Select(int.Parse(a[i + 1]));
        if (a[i] == "--pal") { Palettes.LoadPal(File.ReadAllBytes(a[i + 1])); Palettes.Select(Palettes.Custom); }
    }
    bool debugPal = a.Contains("--debugpal");
    // FDS: --side <n>@<frame> switches to side n (0-based), --side -1@<frame> ejects
    var sideSwitches = new List<(int side, int frame)>();
    for (int i = 4; i < a.Length; i++)
        if (a[i] == "--side") { var p = a[++i].Split('@'); sideSwitches.Add((int.Parse(p[0]), int.Parse(p[1]))); }
    // --reset <frame>: press the console's reset button before that frame
    var resets = new List<int>();
    for (int i = 4; i < a.Length - 1; i++) if (a[i] == "--reset") resets.Add(int.Parse(a[i + 1]));
    for (int f = 0; f < frames; f++)
    {
        if (resets.Contains(f)) nes.Reset();
        foreach (var sw in sideSwitches)
            if (sw.frame == f && nes.Mapper is NesCore.Mappers.FdsMapper fm) { if (sw.side < 0) fm.Eject(); else fm.SwitchSide(sw.side); }
        nes.ApplyInput(script.At(f));
        if (debugPal) for (int i = 0; i < 32; i++) nes.Ppu.PaletteRam[i] = (byte)(i % 4 == 0 ? 0x0F : 0x10 + (i / 4) * 0x11 % 0x0C + (i % 4) * 0x10 - 0x10 + 1);
        nes.RunFrame();
    }
    SavePng(nes.Ppu.FrameBuffer, a[3]);
    Console.WriteLine($"saved {a[3]} after {frames} frames, PC={nes.Cpu.PC:X4}");
    return 0;
}

static int Bench(string[] a)
{
    var nes = new Nes();
    nes.LoadCartridge(Cartridge.Load(nes, a[1]));
    int frames = int.Parse(a[2]);
    var sw = System.Diagnostics.Stopwatch.StartNew();
    for (int f = 0; f < frames; f++) nes.RunFrame();
    Console.WriteLine($"{frames} frames in {sw.Elapsed.TotalSeconds:F2}s = {frames / sw.Elapsed.TotalSeconds:F1} fps");
    return 0;
}

static int FbHashCmd(string[] a)
{
    // fbhash <rom> <frames>: prints a hash of every 10th frame plus the last (palette-change regression check)
    var nes = new Nes();
    nes.LoadCartridge(Cartridge.Load(nes, a[1]));
    uint h = 2166136261;
    int frames = int.Parse(a[2]);
    for (int f = 0; f < frames; f++) { RunPadFrame(nes); nes.RunFrame(); if (f % 10 == 9 || f == frames - 1) h = (h ^ FbHash(nes)) * 16777619; }
    Console.WriteLine($"{Path.GetFileName(a[1])} {h:X8}");
    return 0;
}

static uint FbHash(Nes nes)
{
    uint h = 2166136261;
    foreach (var px in nes.Ppu.FrameBuffer) h = (h ^ px) * 16777619;
    return h;
}

static void RunPadFrame(Nes nes)
{
    // deterministic pseudo-random input derived from the frame counter (so it is part of the replayed state)
    uint x = (uint)(nes.Ppu.FrameCount / 4) * 2654435761u;
    nes.Pads[0].Buttons = (byte)((x >> 13) & 0xFF & (x >> 5));
    nes.RunFrame();
}

// statetest <rom>... [--n N] [--m M]: run N frames, save, run M frames (record hashes), load, run M frames again and compare.
static int StateTest(string[] a)
{
    int n = 120, m = 120;
    var roms = new List<string>();
    for (int i = 1; i < a.Length; i++)
    {
        if (a[i] == "--n") n = int.Parse(a[++i]);
        else if (a[i] == "--m") m = int.Parse(a[++i]);
        else roms.Add(a[i]);
    }
    int fails = 0;
    foreach (var rom in roms)
    {
        try
        {
            var nes = new Nes();
            nes.LoadCartridge(Cartridge.Load(nes, rom));
            for (int f = 0; f < n; f++) RunPadFrame(nes);
            var state = nes.SaveState();
            var h1 = new uint[m];
            for (int f = 0; f < m; f++) { RunPadFrame(nes); h1[f] = FbHash(nes); }
            long cyc1 = nes.CycleCount;
            int lag1 = nes.LagCount;
            var end1 = nes.SaveState();

            nes.LoadState(state);
            var h2 = new uint[m];
            for (int f = 0; f < m; f++) { RunPadFrame(nes); h2[f] = FbHash(nes); }
            var end2 = nes.SaveState();
            int bad = -1;
            for (int f = 0; f < m; f++) if (h1[f] != h2[f]) { bad = f; break; }
            bool same = bad < 0 && cyc1 == nes.CycleCount && lag1 == nes.LagCount && end1.AsSpan().SequenceEqual(end2);

            // fresh instance of the same ROM must also accept the state
            var nes2 = new Nes();
            nes2.LoadCartridge(Cartridge.Load(nes2, rom));
            nes2.LoadState(state);
            for (int f = 0; f < m; f++) { RunPadFrame(nes2); if (FbHash(nes2) != h1[f]) { bad = f; same = false; break; } }

            Console.WriteLine($"{(same ? "PASS" : "FAIL")}  {rom}  (state {state.Length} bytes, {lag1} lag frames{(same ? "" : $", first mismatch at frame {bad}")})");
            if (!same) fails++;
        }
        catch (Exception e) { fails++; Console.WriteLine($"FAIL  {rom}  {e.GetType().Name}: {e.Message}"); }
    }
    Console.WriteLine($"{roms.Count - fails} passed, {fails} failed");
    return fails == 0 ? 0 : 1;
}

// ziptest <rom>: wraps the ROM in a zip (with a decoy entry first) and checks it loads identically.
static int ZipTest(string[] a)
{
    string dir = Path.Combine(Path.GetTempPath(), "nesziptest_" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    try
    {
        string zip = Path.Combine(dir, "test.zip");
        using (var za = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(za.CreateEntry("readme.txt").Open())) w.Write("decoy");
            za.CreateEntryFromFile(a[1], Path.GetFileName(a[1]));
        }
        uint Run(string path) { var nes = new Nes(); nes.LoadCartridge(Cartridge.Load(nes, path)); for (int f = 0; f < 30; f++) nes.RunFrame(); return FbHash(nes); }
        uint direct = Run(a[1]), zipped = Run(zip);
        var nes2 = new Nes();
        nes2.LoadCartridge(Cartridge.Load(nes2, File.ReadAllBytes(zip), "test.zip"));
        for (int f = 0; f < 30; f++) nes2.RunFrame();
        bool ok = direct == zipped && direct == FbHash(nes2);
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  zip load matches direct load ({direct:X8} / {zipped:X8})");
        return ok ? 0 : 1;
    }
    finally { Directory.Delete(dir, true); }
}

static void SavePng(uint[] argb, string path, int w = 256, int h = 240)
{
    var raw = new byte[h * (w * 3 + 1)];
    int o = 0;
    for (int y = 0; y < h; y++)
    {
        raw[o++] = 0;
        for (int x = 0; x < w; x++)
        {
            uint c = argb[y * w + x];
            raw[o++] = (byte)(c >> 16); raw[o++] = (byte)(c >> 8); raw[o++] = (byte)c;
        }
    }
    using var ms = new MemoryStream();
    using (var z = new ZLibStream(ms, CompressionLevel.Optimal, true)) z.Write(raw);
    using var fs = File.Create(path);
    fs.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
    var ihdr = new byte[13];
    BE(ihdr, 0, (uint)w); BE(ihdr, 4, (uint)h); ihdr[8] = 8; ihdr[9] = 2;
    Chunk(fs, "IHDR", ihdr); Chunk(fs, "IDAT", ms.ToArray()); Chunk(fs, "IEND", Array.Empty<byte>());

    static void BE(byte[] b, int i, uint v) { b[i] = (byte)(v >> 24); b[i + 1] = (byte)(v >> 16); b[i + 2] = (byte)(v >> 8); b[i + 3] = (byte)v; }
    static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; BE(len, 0, (uint)data.Length); s.Write(len);
        var td = new byte[4 + data.Length]; Encoding.ASCII.GetBytes(type).CopyTo(td, 0); data.CopyTo(td, 4);
        s.Write(td);
        var crc = new byte[4]; BE(crc, 0, Crc(td)); s.Write(crc);
    }
    static uint Crc(byte[] d)
    {
        uint c = 0xFFFFFFFF;
        foreach (var b in d) { c ^= b; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; }
        return ~c;
    }
}

static string ScreenText(Nes nes)
{
    var sb = new StringBuilder();
    for (int y = 0; y < 30; y++)
    {
        var line = new StringBuilder();
        for (int x = 0; x < 32; x++) { int t = nes.Mapper.PpuRead((ushort)(0x2000 + y * 32 + x)); line.Append(t >= 0x20 && t < 0x7F ? (char)t : ' '); }
        var l = line.ToString().TrimEnd();
        if (l.Length > 0) sb.AppendLine(l);
    }
    return sb.ToString();
}

static int Trace(string[] a)
{
    // trace <rom> <count> [skip]: instruction trace with registers, PPU position and cycle count
    var nes = new Nes();
    nes.LoadCartridge(Cartridge.Load(nes, a[1]));
    long count = long.Parse(a[2]), skip = a.Length > 3 ? long.Parse(a[3]) : 0;
    var c = nes.Cpu;
    for (long i = 0; i < skip + count; i++)
    {
        if (i >= skip)
            Console.WriteLine($"{c.PC:X4}  {Disassembler.Disassemble(nes.Peek, c.PC, out _),-14} A:{c.A:X2} X:{c.X:X2} Y:{c.Y:X2} P:{c.P:X2} SP:{c.SP:X2} PPU:{nes.Ppu.Scanline,3},{nes.Ppu.Dot,3} CYC:{nes.CycleCount}");
        c.Step();
    }
    return 0;
}

static int Probe(string[] a)
{
    // probe <rom> <frames> [every]: per-sample frame stats (distinct colours, non-backdrop pixels, PPU regs, palette)
    var nes = new Nes();
    nes.LoadCartridge(Cartridge.Load(nes, a[1]));
    int frames = int.Parse(a[2]), every = a.Length > 3 ? int.Parse(a[3]) : 60;
    for (int f = 1; f <= frames; f++)
    {
        nes.RunFrame();
        if (f % every != 0) continue;
        var fb = nes.Ppu.FrameBuffer;
        var colours = new HashSet<uint>(fb);
        int nonBg = fb.Count(c => c != fb[0]);
        Console.WriteLine($"f={f,5} colours={colours.Count,3} nonBg={nonBg,6} mask={nes.Ppu.Mask:X2} ctrl={nes.Ppu.Ctrl:X2} PC={nes.Cpu.PC:X4} pal={Convert.ToHexString(nes.Ppu.PaletteRam)} chrNZ={nes.Cart!.Chr.Count(b => b != 0)} ntNZ={Enumerable.Range(0x2000, 0x800).Count(i => nes.Ppu.PeekVram((ushort)i) != 0)} oam0={Convert.ToHexString(nes.Ppu.Oam, 0, 4)}");
    }
    return 0;
}

static int Dump(string[] a)
{
    var nes = new Nes();
    nes.LoadCartridge(Cartridge.Load(nes, a[1]));
    int frames = int.Parse(a[2]);
    for (int f = 0; f < frames; f++) nes.RunFrame();
    for (int y = 0; y < 30; y++)
    {
        var sb = new StringBuilder();
        for (int x = 0; x < 32; x++) { int t = nes.Mapper.PpuRead((ushort)(0x2000 + y * 32 + x)); sb.Append(t >= 0x20 && t < 0x7F ? (char)t : (t == 0 ? ' ' : '?')); }
        var line = sb.ToString().TrimEnd();
        if (line.Length > 0) Console.WriteLine(line);
    }
    ushort pc = nes.Cpu.PC;
    for (int i = 0; i < 6; i++) { var d = Disassembler.Disassemble(nes.Peek, pc, out int len); Console.WriteLine($"{pc:X4}  {d}"); pc += (ushort)len; }
    if (Environment.GetEnvironmentVariable("RAM") != null) for (int pg = 0; pg < 8; pg++) { Console.WriteLine($"RAM page {pg}:"); for (int r = 0; r < 16; r++) { var sb2 = new StringBuilder(); for (int i = 0; i < 16; i++) sb2.Append($" {nes.Peek((ushort)(pg * 256 + r * 16 + i)):X2}"); Console.WriteLine($"{pg * 256 + r * 16:X4}:{sb2}"); } }
    { var zp = new StringBuilder("ZP:"); for (int i = 0; i < 0x40; i++) zp.Append($" {nes.Peek((ushort)i):X2}"); Console.WriteLine(zp); }
    Console.WriteLine($"PC={nes.Cpu.PC:X4} $6000={nes.Peek(0x6000):X2} mask={nes.Ppu.Mask:X2} ctrl={nes.Ppu.Ctrl:X2}");
    return 0;
}
