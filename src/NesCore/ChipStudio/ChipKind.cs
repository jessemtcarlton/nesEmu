namespace NesCore.ChipStudio;

/// <summary>
/// The sound chips the chip debugger, the chip loop and the chip studio know. The 2A03's expansion chips (VRC6, Namco 163,
/// Sunsoft 5B / FME-7, MMC5, FDS) are options of <see cref="Apu2A03"/> (a log's or a song's <c>Variant</c> holds them as
/// <see cref="Nsf.NsfChips"/> bits), since they sit on the same bus and an NSF carries them together.
/// </summary>
public enum ChipKind
{
    /// <summary>The NES / Famicom 2A03 (two pulse, triangle, noise, DMC) and its expansion chips. Registers are CPU addresses.</summary>
    Apu2A03,
    /// <summary>The Game Boy's sound (two pulse, wave, noise). Registers are FF10h-FF3Fh.</summary>
    GbApu,
    /// <summary>The SN76489 / Sega PSG (three tone, noise). Register 0 is the byte written to the chip, 1 the Game Gear's stereo byte.</summary>
    Sn76489,
    /// <summary>The YM2612 (six FM channels, the DAC on channel 6). Register = part x 100h + address.</summary>
    Ym2612,
    /// <summary>The HuC6280's PSG (six wave channels, noise on 5 and 6). Registers 0-9 (0800h-0809h).</summary>
    HuC6280,
    /// <summary>The Super NES S-DSP (eight sample voices) with the sound RAM. Registers 0-7Fh; sound RAM bytes at 10000h + address.</summary>
    SDsp,
    /// <summary>The AY-3-8910 (three tone, noise, envelope). Registers 0-15.</summary>
    Ay8910,
    /// <summary>The MOS 6581 / 8580 SID (three voices, filter). Registers 0-18h.</summary>
    Sid,
    /// <summary>Atari's POKEY (four channels). Registers 0-0Fh.</summary>
    Pokey,
}
