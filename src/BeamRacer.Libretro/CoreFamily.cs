using NesCore.Systems;

namespace BeamRacer.Libretro;

/// <summary>
/// A group of systems published as one libretro core (one DLL, <c>beamracer_&lt;Id&gt;_libretro.dll</c>): its name, the file
/// extensions it accepts, the systems it runs, its options and the firmware files it looks for in the frontend's system
/// directory (each optional: BeamRacer's built-in firmware runs without them).
/// </summary>
public sealed record CoreFamily(string Id, string Name, IReadOnlyList<string> Extensions, IReadOnlyList<ConsoleSystem> Systems,
    IReadOnlyList<CoreOption> Options, IReadOnlyList<string> Firmware)
{
    static readonly string[] Auto3 = ["auto", "builtin", "original"];

    /// <summary>Every family, in publishing order.</summary>
    public static readonly IReadOnlyList<CoreFamily> All =
    [
        new("nes", "BeamRacer NES", ["nes", "fds", "unf", "unif"], [ConsoleSystem.Nes],
        [
            new("beamracer_nes_region", "Region", ["auto", "ntsc", "pal", "dendy"]),
            new("beamracer_nes_sprite_limit", "Sprite limit (8 per line)", ["on", "off"]),
            new("beamracer_fds_bios", "FDS BIOS (original = disksys.rom)", Auto3),
        ], ["disksys.rom"]),
        new("gb", "BeamRacer Game Boy", ["gb", "gbc", "cgb", "sgb"], [ConsoleSystem.GameBoy, ConsoleSystem.GameBoyColor],
        [
            new("beamracer_gb_model", "Model", ["auto", "dmg", "cgb"]),
            new("beamracer_gb_sprite_limit", "Sprite limit (10 per line)", ["on", "off"]),
            new("beamracer_gb_colour", "Colour correction (Game Boy Color LCD)", ["off", "on"]),
        ], []),
        new("snes", "BeamRacer Super NES", ["sfc", "smc", "swc", "fig"], [ConsoleSystem.SuperNes],
        [
            new("beamracer_snes_region", "Region", ["auto", "ntsc", "pal"]),
            new("beamracer_snes_sprite_limit", "Sprite limit (32 sprites / 34 tiles per line)", ["on", "off"]),
            new("beamracer_snes_mode7_hires", "High-resolution Mode 7", ["off", "2x", "3x", "4x"]),
            new("beamracer_snes_mode7_smooth", "Smooth Mode 7 perspective", ["off", "on"]),
            new("beamracer_snes_interpolation", "Sound interpolation (Gaussian = the console)", NesCore.Audio.SampleInterpolator.Keys),
        ], []),
        new("gba", "BeamRacer GBA", ["gba", "agb"], [ConsoleSystem.GameBoyAdvance],
        [
            new("beamracer_gba_bios", "BIOS (original = gba_bios.bin)", Auto3),
            new("beamracer_gba_sprite_limit", "Sprite limit (drawing time per line)", ["on", "off"]),
            new("beamracer_gba_colour", "Colour correction (GBA LCD)", ["off", "on"]),
            new("beamracer_gba_rotation_hires", "High-resolution rotation", ["off", "2x", "3x", "4x"]),
        ], ["gba_bios.bin"]),
        new("sms", "BeamRacer Sega 8-bit", ["sms", "gg", "sg", "sc", "mk3"], [ConsoleSystem.Sg1000, ConsoleSystem.MasterSystem, ConsoleSystem.GameGear],
        [
            new("beamracer_sms_region", "Video standard", ["auto", "ntsc", "pal"]),
            new("beamracer_sms_fm", "FM sound unit", ["on", "off"]),
            new("beamracer_sms_sprite_limit", "Sprite limit (8 per line; SG-1000: 4)", ["on", "off"]),
        ], []),
        new("md", "BeamRacer Mega Drive", ["md", "gen", "smd", "bin", "32x", "cue", "ccd", "iso", "chd"], [ConsoleSystem.MegaDrive, ConsoleSystem.Sega32X, ConsoleSystem.SegaCd],
        [
            new("beamracer_md_region", "Region", ["auto", "usa", "japan", "europe"]),
            new("beamracer_md_six_button", "Six-button pads", ["on", "off"]),
            new("beamracer_mcd_bios", "Sega CD BIOS (original = bios_CD_U.bin, bios_CD_E.bin, bios_CD_J.bin)", Auto3),
            new("beamracer_md_sprite_limit", "Sprite limit (20 sprites / 320 dots per line)", ["on", "off"]),
        ], ["bios_CD_U.bin", "bios_CD_E.bin", "bios_CD_J.bin"]),
        new("pce", "BeamRacer PC Engine", ["pce", "sgx"], [ConsoleSystem.PcEngine, ConsoleSystem.SuperGrafx],
        [
            new("beamracer_pce_console", "Console", ["auto", "pce", "tg16"]),
            new("beamracer_pce_six_button", "Six-button pads", ["off", "on"]),
            new("beamracer_pce_multitap", "Multitap (5 players)", ["off", "on"]),
            new("beamracer_pce_sprite_limit", "Sprite limit (16 per line)", ["on", "off"]),
        ], []),
        new("vb", "BeamRacer Virtual Boy", ["vb", "vboy"], [ConsoleSystem.VirtualBoy],
        [
            new("beamracer_vb_view", "3-D view", ["anaglyph", "left", "side-by-side", "cross-eye"]),
        ], []),
        new("pm", "BeamRacer Pokemon Mini", ["min"], [ConsoleSystem.PokemonMini],
        [
            new("beamracer_pm_bios", "BIOS (original = bios.min)", Auto3),
        ], ["bios.min"]),
        new("gw", "BeamRacer Game & Watch", ["bin"], [ConsoleSystem.GameAndWatch], [], []),
        new("cbm", "BeamRacer Commodore", ["prg", "crt", "d64", "g64", "t64", "tap", "p00", "20", "40", "60", "a0", "b0"],
            [ConsoleSystem.Vic20, ConsoleSystem.Commodore64],
        [
            new("beamracer_cbm_machine", "Machine for .prg / .tap / .d64 (by name otherwise)", ["auto", "c64", "vic20"]),
            new("beamracer_cbm_video", "Video standard", ["auto", "pal", "ntsc"]),
            new("beamracer_c64_sid", "C64 SID", ["6581", "8580"]),
        ], []),
        new("msx", "BeamRacer MSX", ["rom", "mx1", "mx2", "cas", "dsk"], [ConsoleSystem.Msx, ConsoleSystem.Msx2],
        [
            new("beamracer_msx_model", "Machine (auto: MSX2 for .mx2 and MSX2 sets)", ["auto", "msx1", "msx2"]),
            new("beamracer_msx_bios", "BIOS (original = MSX.ROM; MSX2.ROM and MSX2EXT.ROM; DISK.ROM)", Auto3),
            new("beamracer_msx_fm", "FM unit (MSX-MUSIC)", ["on", "off"]),
            new("beamracer_msx_sprite_limit", "Sprite limit (4 per line; MSX2 modes: 8)", ["on", "off"]),
        ], ["MSX.ROM", "MSX2.ROM", "MSX2EXT.ROM", "DISK.ROM"]),
        new("ps1", "BeamRacer PlayStation", ["cue", "ccd", "iso", "chd", "pbp", "m3u", "exe", "psx"], [ConsoleSystem.PlayStation],
        [
            new("beamracer_ps1_bios", "BIOS (yours = SCPH1001.BIN etc.; built-in = BeamRacer's own, fewer games run)", ["yours", "built-in"]),
            new("beamracer_ps1_fast_boot", "Fast boot (skip the BIOS intro)", ["off", "on"]),
            new("beamracer_ps1_precise", "Precise geometry (PGXP, less wobble)", ["off", "on"]),
            new("beamracer_ps1_perspective", "Perspective-correct textures (needs precise geometry)", ["off", "on"]),
            new("beamracer_ps1_subpixel", "Subpixel rasterising (needs precise geometry)", ["off", "on"]),
            new("beamracer_ps1_scale", "Internal resolution", ["1x", "2x", "3x", "4x", "5x", "6x", "7x", "8x"]),
            new("beamracer_ps1_true_colour", "True colour (no dithering)", ["off", "on"]),
            new("beamracer_ps1_widescreen", "Widescreen 16:9 (needs precise geometry)", ["off", "on"]),
            new("beamracer_ps1_filter", "Texture filtering (bilinear)", ["off", "on"]),
            new("beamracer_ps1_sharp_2d", "Keep 2D sharp (with texture filtering)", ["on", "off"]),
            new("beamracer_ps1_analog", "Pads start in analog mode (DualShock; the RetroPad has no Analog button)", ["off", "on"]),
            new("beamracer_ps1_interpolation", "Sound interpolation (Gaussian = the console)", NesCore.Audio.SampleInterpolator.Keys),
        ], [.. Ps1Core.Ps1Bios.KnownFileNames]),
        new("n64", "BeamRacer Nintendo 64", ["z64", "n64", "v64"], [ConsoleSystem.Nintendo64],
        [
            new("beamracer_n64_save_type", "Save type (auto: the game list)", ["auto", "eeprom4k", "eeprom16k", "sram", "flash"]),
            new("beamracer_n64_expansion", "Expansion Pak (8 MB)", ["on", "off"]),
            new("beamracer_n64_pak1", "Pak in controller 1", ["controller", "rumble", "none"]),
            new("beamracer_n64_pak2", "Pak in controller 2", ["none", "controller", "rumble"]),
            new("beamracer_n64_pak3", "Pak in controller 3", ["none", "controller", "rumble"]),
            new("beamracer_n64_pak4", "Pak in controller 4", ["none", "controller", "rumble"]),
        ], []),
        new("saturn", "BeamRacer Saturn", ["cue", "ccd", "iso", "chd", "m3u"], [ConsoleSystem.Saturn],
        [
            new("beamracer_saturn_region", "Region (auto: the disc's)", ["auto", "jp", "us", "eu"]),
            new("beamracer_saturn_clock", "Set the clock at power on (off: the BIOS asks for the date and time)", ["on", "off"]),
        ], [.. SaturnCore.SaturnBios.KnownFileNames]),
        new("atari", "BeamRacer Atari", ["a26", "a78", "a52", "lnx", "lyx", "j64", "jag", "abs"], [], [], ["5200.rom", "lynxboot.img", "jagboot.rom"]),
    ];

    /// <summary>The family of an id, or null.</summary>
    public static CoreFamily? Find(string id) => All.FirstOrDefault(f => f.Id == id);

    /// <summary>The <c>valid_extensions</c> string of retro_get_system_info.</summary>
    public string ExtensionList => string.Join('|', Extensions);
}
