# Commodore 64 SID (MOS 6581 / 8580): sources

`src/CommodoreCore/Sid.cs`, `Sid.Waves.cs` and `Sid.Audio.cs` were written from public documentation and published
observations of the chip only. No emulator's source code was read (reSID, reSIDfp, libsidplayfp, VICE, MAME, Frodo, Hoxs64 or
any other), not even quoted fragments. No ROM was read. Test: `NesTest sidtest` (`tools/NesTest/SidTest.cs`).

## Sources

| Source | Used for |
|---|---|
| MOS 6581 Sound Interface Device data sheet (Commodore / MOS, 1981-82; https://archive.org/details/mos-6581-sid-data-sheet and the October 1982 preliminary edition, https://archive.org/details/mos_6581_sid_preliminary_october_1982) | Register map, frequency formula (Fout = Fn x Fclk / 16777216), 12-bit pulse width, control register bits (gate, sync, ring mod, test, waveforms), the attack / decay / release time table (2 ms ... 8 s and 6 ms ... 24 s at 1 MHz), sustain levels, filter cutoff register, resonance, routing, mode and volume bits, 3OFF, POTX / POTY, OSC3 / ENV3 |
| Commodore 64 Programmer's Reference Guide, chapter 4 (sound and music) and appendix O (the 6581 data sheet), https://archive.org/details/c64-programmer-ref | The same register descriptions, the PAL / NTSC note tables (A4 = 7382 at PAL, used by the pitch test), clock rates, the "3OFF" use of voice 3 as a modulation source via OSC3 / ENV3 |
| Andreas Varga, e-mail interview with Bob Yannes (August 1996), hosted on https://sidmusic.org (and quoted in https://kernal-club.eu/articles/sid-chip.html) | The design as its designer describes it: 24-bit accumulators, the 23-bit noise LFSR, the waveform DAC, the envelope's 8-bit counter and its piecewise "exponential" divider, combined waveforms as an unintended AND-like interaction of the generators, the filter being a state-variable design, the 6581's DC offset in the output |
| C64-wiki, "SID", https://www.c64-wiki.com/wiki/SID | Register summary, the 6581 / 8580 differences (filter curve, combined waveforms, the volume-register sample trick being weak on the 8580), reading write-only registers |
| codebase64.org articles on the SID: hard restart and the ADSR rate counter ("classic hard-restart and about ADSR in generally", https://codebase64.org/doku.php?id=base:classic_hard-restart_and_about_adsr_in_generally), the noise waveform and its lock-up, sample playback through $D418 | The rate counter periods observed on real chips (9, 32, 63, ... 31251 cycles), the counter being compared for equality so a shorter period can mean waiting for a 15-bit wrap (the "ADSR bug"), the exponential divider's thresholds (levels 93, 54, 26, 14, 6 with periods 2, 4, 8, 16, 30), the zero freeze, noise clocked by accumulator bit 19, the taps (bits 22 and 17) and the eight output bits, noise lock-up when combined and the test bit's reset, the volume-register digi |
| Wikipedia, "MOS Technology 6581", https://en.wikipedia.org/wiki/MOS_Technology_6581 | Overview, 6581 vs 8580, filter cutoff ranges (about 30 Hz to 12 kHz), the DC offset and digi playback |
| Published measured filter cutoff curves of 6581 and 8580 chips (graphs of cutoff in Hz against the FC register, posted by hobbyists and researchers, e.g. in the SID community's filter measurement threads) | Read as data only: the shape of the 6581 curve (a floor of about 200 Hz over the bottom third, a steep rise above, a top of 10-18 kHz depending on the chip) and the 8580's near-linear one |

## What is exact and what is approximated

Exact to the documented behaviour, cycle by cycle: the 24-bit accumulators, the four waveforms, pulse width compare, the test
bit, hard sync and ring modulation (voice 1 from 3, 2 from 1, 3 from 2), the 23-bit noise LFSR and its output bits, the ADSR
rate counter with its periods and the equality compare (the "ADSR bug"), the exponential divider, the sustain compare and the
zero freeze, OSC3 / ENV3. The CPU-visible behaviour does not depend on how the machine batches `Clock` calls.

Approximated (documented as observed behaviour, not reproduced from silicon):

- Combined waveforms: a bitwise AND where each 1 also needs enough neighbouring 1s to survive (`Sid.Waves.cs`), with the 6581
  pulling harder than the 8580. The shapes are plausible, not sampled from a chip; ring modulation is ignored in saw+tri.
- Noise lock-up: the combined output's zero bits are written back into the LFSR when it is clocked. Real chips also have a short
  delay before the shift and a slow refill of ones while the test bit is held; here the test bit refills it at once.
- Waveform 0: the voice keeps its last output (the floating DAC); the slow leak to zero on real chips is not modelled.
- The 6581 filter cutoff curve: a piecewise log-linear curve through typical published measurements; real chips vary by a
  factor of two or more. The 8580: linear, 30 Hz to 12 kHz. Resonance: 8580 Q from 0.707 to about 2.8, 6581 to about 1.75.
  The filter is an ideal two-integrator state-variable filter, one step per cycle; the 6581's distortion is not modelled.
- DAC: ideal (no 6581 bit-weight errors). The waveform zero level sits at 0x380 on the 6581 and mid-scale on the 8580, and the
  6581 mixer carries a DC offset of one full voice (the 8580 6 % of one), scaled by the master volume: that is what makes
  volume-register samples loud on the 6581 and faint on the 8580.
- The data bus on reads of write-only registers: the last value written or read, held for 7000 cycles (6581) or 600000
  (8580), then 0. The real leak is gradual and chip-dependent.
- POTX / POTY: the machine supplies the values; the 512-cycle measuring cycle is not modelled. The external audio input is absent.
