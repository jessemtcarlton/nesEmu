# Sega 8-bit core: SG-1000, Master System / Mark III, Game Gear (and the Z80)

One core runs the three Sega 8-bit consoles as three models of the same machine. The main class is `SmsCore.Sms`
(`src/SmsCore/Sms.cs`, with `Sms.Core.cs`, `Sms.Memory.cs`, `Sms.Audio.cs`, `Sms.Input.cs`); the model is picked by
`SmsModel` (`src/SmsCore/SmsModel.cs`): `Sg1000`, `MasterSystem` (the Mark III and the Japanese Master System are this model
with the `Japanese` flag set) and `GameGear`. The CPU is the stand-alone Z80 in `src/Z80Core` (`Z80Core.Z80`), which the Mega
Drive core also uses for its sound CPU. Video is `SmsVdp` (TMS9918A modes and the Sega mode 4), sound the SN76489 (`SmsPsg`)
and the YM2413 FM unit (`Ym2413`). Everything was written from public documents and test data only; the provenance and the
list of sources is in the clean-room spec [`docs/cleanroom/SMSCORE.md`](../../cleanroom/SMSCORE.md). Compatibility results:
[`../compat/sega8.md`](../compat/sega8.md). General method: [`../how-we-build-cores.md`](../how-we-build-cores.md).

![Sega 8-bit core: the shared Z80 on the memory bus and I/O ports, with system RAM, the cartridge mapper, the VDP, the SN76489 and YM2413 and the pads](../img/diagrams/core-sega8.png)

Diagram source: [`diagrams/core-sega8.txt`](../diagrams/core-sega8.txt); the code it was drawn from is listed under the picture.

## At a glance

| Item | Value (from the code) |
|---|---|
| CPU | Zilog Z80 (NMOS), `src/Z80Core/Z80.cs`. NTSC 3,579,545 Hz, PAL 3,546,893 Hz (`Sms.NtscClock` / `Sms.PalClock`, documented as the 53.69 / 53.20 MHz master clock / 15; the master clock itself is not modelled, the CPU T-state is the unit of time) |
| Line | 228 CPU cycles = 342 pixel (H) clocks (`Sms.CyclesPerLine`; 1.5 H clocks per CPU cycle) |
| Frame | 262 lines NTSC, 313 lines PAL (`SmsVdp.TotalLines`) |
| Frame rate | NTSC 3,579,545 / (228 x 262) = 59.92 Hz; PAL 3,546,893 / (228 x 313) = 49.70 Hz. The Game Gear is always NTSC-timed (`Sms.Load`) |
| Resolution | 256x192; 256x224 (NTSC or PAL) and 256x240 (PAL only) in the tall mode-4 modes of the second VDP revision; Game Gear 160x144 cropped from the middle of the 256x192 picture (`Sms.FinishPicture`) |
| Video chip | TMS9918A (SG-1000), Sega VDP 315-5124 (Mark III / Japanese Master System), 315-5246 (export Master System), Game Gear VDP (`SmsVdp.Chip`) |
| Audio | SN76489 PSG (all models; stereo routing on the Game Gear), YM2413 FM (Japanese Master System / Mark III with FM unit). Internal rate CPU clock / 72 (about 49.7 kHz NTSC), resampled to the host rate (default 48 kHz); mono, interleaved stereo on the Game Gear (`Sms.Audio.cs`) |
| Media | Cartridge images: `.sg`, `.sc` (SG-1000), `.sms`, `.mk3` (Master System / Mark III), `.gg` (Game Gear) (`src/NesCore/Systems/RomFiles.cs`); a 512-byte copier header is stripped; up to 4 MB (`SmsCartridge.Parse`) |
| Firmware | None needed: direct boot into the post-BIOS state; no original BIOS can be loaded |
| Input | Two pads (Pause on NMI), Light Phaser on port A; Game Gear one pad with Start (`Sms.Core.cs`, `Sms.Input.cs`) |

## Timing and scheduling

The Z80 drives time. `Sms.RunFrame` (`src/SmsCore/Sms.cs`) loops `Cpu.Step()` one instruction at a time; the CPU counts
T-states in `Z80.Cycles` and adds each machine cycle's length *before* calling the bus (`IZ80Bus`, `src/Z80Core/IZ80Bus.cs`),
so a device reached through a port sees the time of that access, not the start of the instruction.

The other chips are caught up rather than stepped in lockstep:

- **Video: line events.** `Sms.CatchUp` runs every line boundary the CPU has passed. Each boundary calls
  `SmsVdp.StartLine(line, lineStart)`, which updates the line-interrupt counter, sets the frame flag, latches the vertical
  scroll on line 0 and *draws the whole line* at once (`SmsVdp.Render.cs`). `CatchUp` is called after each instruction that
  crosses `_nextLineAt` and also from inside an instruction whenever it touches a VDP port (7Eh, BEh, BFh), so a status or V
  counter read in the middle of an instruction sees the right line.
- **Interrupts.** The VDP's `/INT` is a level (`SmsVdp.IrqAt`); `Sms.UpdateIrq` copies it to `Z80.IrqLine` at line starts,
  after control-port writes and status reads, and when the CPU passes `SmsVdp.LineFlagAt` (the line interrupt rises one CPU
  cycle after the line start). Pause raises an NMI on the button's press edge (`Sms.SetButtons`, not on the Game Gear).
- **Sub-line timing.** A line starts at H clock -24 (`Sms.LineStartHClock`). The H counter is computed on demand from the
  cycle offset into the line (`Sms.HCounterAt`: H clock = -24 + cycles x 3/2, shown as (clock + 1) / 2) and latched when a TH
  pin goes from 0 to 1 (`Sms.WriteIoControl`) or when the Light Phaser sees light. A sprite collision found while drawing a
  line is held back until the CPU cycle at which the beam reaches the colliding pixel (`SmsVdp.SetCollisionAt`). These
  constants were tuned so that every timing test in FluBBa's VDP test passes (clean-room doc, "Timing within a line").
- **Audio: catch-up on write.** `Sms.RunAudio(until)` runs the PSG (ticked every 16 CPU cycles) and the FM chip (one sample
  every 72 CPU cycles) up to the CPU's current cycle; it is called before every PSG, FM or Game Gear stereo write and at the
  end of each frame.
- **Frame end.** The frame ends when line `PictureLines` starts (the first line of the bottom border), via
  `Sms.FinishPicture`, so the frame's picture is complete when `RunFrame` returns; the rest of the border and the vertical
  blank belong to the next `RunFrame` call.
- **Wait states / DMA.** None are modelled; these consoles have no DMA unit and the Z80 runs without wait states.

## Memory map and buses

`Sms.Read` / `Sms.Write` (`src/SmsCore/Sms.cs`) decode the 64 KB Z80 space; the cartridge side goes through a table of 1 KB
pages (`_romPage`, `_ramPage`) rebuilt by `Sms.Remap` after every bank write and every state load (`src/SmsCore/Sms.Memory.cs`).

| Range | Contents |
|---|---|
| 0000h-BFFFh | Cartridge through the mapper (three 16 KB slots on the Sega mapper; the first 1 KB always shows bank 0). Unmapped pages read FFh |
| 8000h-BFFFh | Cartridge RAM when the Sega mapper's FFFCh bit 3 maps it (bit 2 selects which 16 KB half of 32 KB); the Game Gear baseball EEPROM instead on those cartridges |
| C000h-DFFFh | 8 KB system RAM, mirrored at E000h-FFFFh (`RamMask = 1FFFh`). The SG-1000 also gets 8 KB (the code's comment: the real 1 KB / 2 KB mirror is not modelled because no game relies on it) |
| C000h-FFFFh | Cartridge RAM instead of system RAM when FFFCh bit 4 is set (`_cartRamHigh`) |
| FFFCh-FFFFh | Sega mapper registers; writes also land in RAM |

I/O ports are decoded on the low byte with the `p & C1h` mirror scheme (`Sms.In` / `Sms.Out`):

| Port(s) | Read | Write |
|---|---|---|
| 00h-06h (Game Gear only) | 00h: Start (bit 7), export (bit 6), NTSC (bit 5 clear); 01h-05h link port with nothing connected | 01h/02h/05h link port registers, 06h PSG stereo routing |
| 3Eh (00h mirror) | FFh | memory control (stored; only bit 2, "I/O chip disabled", has an effect) |
| 3Fh (01h mirror) | FFh | I/O control: TR/TH directions and levels; TH 0-to-1 latches the H counter |
| 7Eh / 7Fh | V counter / latched H counter (FFh on the SG-1000) | SN76489 |
| BEh / BFh | VDP data / status | VDP data / control |
| DCh / DDh (C0h/C1h mirrors) | pad port A / port B (TH, TR read-back, region detection) | - |
| F0h / F1h / F2h | F2h: FM control bits (when the FM unit is fitted) | YM2413 address / data, FM control |

There is no open-bus model: unmapped cartridge pages and unused ports return FFh. The interrupt acknowledge cycle reads FFh
(`Sms.InterruptData`), so interrupt mode 0 behaves as RST 38h.

## CPU: the Z80 (`src/Z80Core`)

**Style.** Instruction-stepped with exact T-state totals (`Z80.Step` returns the T-states of one instruction or one interrupt
acceptance). Opcodes are decoded by their bit fields x / y / z / p / q (the manual's table arranged by fields) rather than a
256-entry delegate table: `Z80.Ops.cs` holds the unprefixed opcodes and their DD / FD (IX / IY) forms, `Z80.Prefixed.cs` the
CB, DD CB / FD CB and ED groups. Memory, operand, port and M1 accesses add 3 / 3 / 4 / 4 T-states before reaching the bus;
internal cycles are added where the manual places them (for example the 5 internal T-states of the (IX+d) address
calculation in `MemOperand`), so a port access inside an instruction happens at its real T-state.

**Accuracy features** (from `Z80.cs` and the clean-room doc):

- every documented and undocumented opcode: the IXH / IXL / IYH / IYL halves, SLL, DD CB / FD CB results copied into a
  register, the ED mirrors, `IN F,(C)` and `OUT (C),0`;
- flag bits 3 and 5 (X / Y) for every instruction, including CP (taken from the operand);
- the internal MEMPTR (WZ) register and its leak into `BIT n,(HL)`;
- the Q latch: SCF / CCF take X and Y from `(Q xor F) or A`; prefixes count as flag-less instructions for Q;
- the repeating block instructions' flags (following the SingleStepTests data where the books are silent);
- the R register (7-bit increment on every M1, bit 7 kept; DD CB / FD CB count only the two prefixes);
- HALT (repeated NOP fetches with R counting), the EI delay, IFF1 / IFF2, RETN;
- interrupt modes 0, 1, 2 and NMI. Acceptance costs, as coded: NMI 5 + 6 (push) T-states, IM 0/1 7 + 6, IM 2 7 + 6 + 6
  (vector read);
- the `LD A,I` / `LD A,R` quirk: an interrupt accepted right after them clears the P/V flag they copied from IFF2;
- deterministic power on: registers the chip leaves undefined are set to FFFFh (`Z80.PowerOn`) so movies replay.

**Validation.** `NesTest z80test` (`tools/NesTest/Z80Test.cs`) runs the CPU alone on a flat 64 KB bus:

- the SingleStepTests Z80 JSON set: every register (including WZ, Q, IFF1/2, the EI and LD A,I/R flags), memory, the
  T-state count and every port access in order are compared after one instruction;
- ZEXDOC and ZEXALL (run from `testroms/`, not shipped) under a minimal CP/M BDOS (functions 2 and 9) emulated at 0005h.

The commit that added the core (`d319e31`) states: SingleStepTests 1,604,000 of 1,604,000 pass; ZEXDOC and ZEXALL both pass.
Test data is fetched with `scripts/fetch-sms-testroms.sh`.

## Video (`src/SmsCore/SmsVdp.cs`, `SmsVdp.Render.cs`)

**Model.** A line renderer: `StartLine` draws a full line when it begins, from the VRAM, CRAM and registers at that moment
(`RenderLine` -> `RenderMode4` or `RenderTms`). Mid-line register changes therefore take effect on the next line. Sprite
overflow is set when the line is evaluated; collisions are timed to the pixel (above). On border lines mode-4 sprites are
still evaluated so they can collide without being drawn or setting the overflow flag (`BorderSprites`, FluBBa's
"Offscreen Y, col" test).

**Chip variants** (`SmsVdp.Chip`): `Tms9918` (SG-1000: no mode 4, no H counter, 8 registers), `Sms1` (315-5124: no tall
modes; register 2 bit 0 masks name-table address bit 10, used by Ys; only the first four sprites of a line are zoomed
horizontally), `Sms2` (315-5246) and `GameGear` (12-bit palette with a write latch, 160x144 window). Japanese Master Systems
and the Mark III get `Sms1`, export Master Systems `Sms2` (`Sms.Load`).

**Modes.**

- Mode 4: 32x28 (or 32x32 in tall modes) name table of 16-bit entries (tile 0-511, H / V flip, palette select, priority),
  4-bit planar tiles, 64 sprites with 8 per line (overflow flag on the ninth), D0h end marker in 192-line mode only, 8x8 /
  8x16 sprites and zoom, sprite X shift by 8 (reg 0 bit 3), horizontal scroll lock for the top 16 lines (reg 0 bit 6),
  vertical scroll lock for columns 24-31 (reg 0 bit 7), left-column blank (reg 0 bit 5). Vertical scroll is latched at line 0.
- TMS9918A modes: graphics I, graphics II (with the register 3 / 4 masks), multicolour, text (40x24 of 6-pixel columns),
  32 sprites with 4 per line, fifth-sprite number in the status, early-clock bit, size / magnification, collisions on any
  set pattern bit. On the Sega VDP the TMS modes use its fixed 6-bit colour table (`TmsOnSms`); on the TMS9918A the 15
  data-sheet colours (`TmsRgb`).

**Colour.** Master System CRAM: 32 entries of `--BBGGRR`, each 2-bit level expanded as 0 / 85 / 170 / 255. Game Gear: 64
bytes, `----BBBB GGGGRRRR`, each 4-bit level x 17; the even-address byte is latched and both bytes are written on the odd
write.

**Key registers / ports**

| Register / port | Name | Status | Notes |
|---|---|---|---|
| BFh write | control | implemented | two-byte latch; first byte sets the address low byte at once; codes 0 (read with prefetch), 1 (VRAM write), 2 (register), 3 (CRAM) |
| BEh | data | implemented | read buffer; VRAM or CRAM by code; clears the latch |
| BFh read | status | implemented | frame (7), overflow (6), collision (5); bits 4-0 fifth sprite on TMS / non-mode-4, 1s in mode 4; clears flags and line flag |
| 7Eh | V counter | implemented | per-mode jump points, NTSC and PAL (`VCounterAt`) |
| 7Fh | H counter | implemented | latched on TH 0->1 or by the Light Phaser |
| R0 | mode control 1 | implemented | M2, mode 4, sprite shift, line IRQ enable, left-column blank, H / V scroll locks |
| R1 | mode control 2 | implemented | display on, frame IRQ enable, M1, M3, sprite size, zoom |
| R2 | name table base | implemented | 315-5124 mask quirk; tall-mode addressing |
| R3 / R4 | colour / pattern base | implemented (TMS modes) | graphics II masks |
| R5 / R6 | sprite attribute / pattern base | implemented | |
| R7 | backdrop | implemented | border colour itself is not drawn: the output is the active picture only |
| R8 / R9 | H / V scroll | implemented | R9 latched at line 0 |
| R10 | line counter reload | implemented | counted on picture lines and the line after; reloaded otherwise |

## Audio (`src/SmsCore/Sms.Audio.cs`, `SmsPsg.cs`, `Ym2413.cs`)

**SN76489** (`SmsPsg`): three tone channels with 10-bit periods (0 and 1 hold the output high, for sample playback), a noise
channel from a 16-bit shift register with taps at bits 0 and 3 (white) or periodic, reset to 8000h on a noise register write,
rates 10h / 20h / 40h or tone 2's period; 4-bit attenuation in 2 dB steps (0 dB = 0.25 per channel so four channels sum to
1). Clocked every 16 CPU cycles. On the Game Gear, port 06h routes each channel left and/or right (`StereoOut`).

**YM2413** (`Ym2413`): 9 two-operator channels or 6 plus 5 rhythm sounds, implemented from Yamaha's application manual
(phase increment, multiples, attack / decay / sustain / release with the manual's rate tables, rate and level key scaling,
total level and volume, feedback, half-wave rectified waveform, 3.7 Hz AM and 6.4 Hz vibrato, rhythm slot assignment). It
uses floating-point tables (sine, dB-to-linear) rather than the chip's log-sine arithmetic. The 15 built-in instruments and
the rhythm voices are BeamRacer's own presets made from the instrument names, because their ROM parameters are not in any
permitted source; the user instrument (registers 00h-07h) follows the manual exactly. Port F2h bit 0 enables FM, and the
PSG is muted unless F2h = 0 or 3 (`RunAudio`).

**Mixing and output.** PSG output is box-averaged over each 72-cycle period; the FM sample is added in that period; the
result goes through linear-interpolation resampling to the host rate, then a DC-blocking high-pass of about 10 Hz (pole
0.9987, "the consoles' output capacitors"), into a 16384-frame ring buffer (`MixSample`, `Push`). `ReadSamples` returns mono
for the SG-1000 and Master System, interleaved left / right for the Game Gear.

## Cartridges, mappers and saves

Detection (`src/SmsCore/SmsCartridge.cs`): SG-1000 images always use no mapper; otherwise a valid Codemasters header (checksum
pair at 7FE6h / 7FE8h, zeros at 7FEAh-7FEFh) selects Codemasters; else anything over 48 KB starts on the Sega mapper. A
banked game without a "TMR SEGA" header starts "open": its first bank write decides between Sega (FFFCh-FFFFh), Korean
(A000h) and MSX (0000h-0003h) (`Sms.WriteCart`, `_mapperOpen`). The header (at 7FF0h, 3FF0h or 1FF0h) supplies the region code.

| Mapper (`SmsMapper`) | Banking | RAM / extras |
|---|---|---|
| None | up to 48 KB flat | SG-1000 boards with extra RAM: 8 KB at 2000h (ROM <= 8 KB) or 8000h (ROM <= 32 KB) |
| Sega | FFFDh/FFFEh/FFFFh select 16 KB slots 0-2; first 1 KB fixed | up to 32 KB battery RAM via FFFCh (8000h, or over C000h); 93C46 EEPROM on the Game Gear baseball games |
| Codemasters | registers at 0000h / 4000h / 8000h | 8 KB RAM at A000h (Ernie Els Golf) when 4000h bit 7 is set |
| Korean | A000h selects slot 2 | - |
| MSX | 8 KB banks at 4000h-BFFFh via 0000h-0003h | - |
| Nemesis | MSX scheme with the last 8 KB bank fixed at 0000h | - |

`Nemesis` exists in the enum and in `Remap`, but `SmsCartridge.Parse` never selects it and the auto-detection only chooses
Korean or MSX (unverified whether any host path sets it).

**EEPROM** (`src/SmsCore/SmsEeprom.cs`): a 93C46 (64 x 16-bit words, READ / WRITE / ERASE / EWEN / EWDS / ERAL / WRAL, writes
complete at once) driven through 8000h with DI / CLK / CS in bits 0-2 when FFFCh bit 3 is set. The four Game Gear baseball
cartridges are recognised by their driver code, not by checksum, so patched copies keep working (`HasEepromCode`).

**Battery saves** (`Sms.Core.cs`): any Sega or Codemasters mapper game may have battery RAM (the header does not say), so a
save file is loaded for all of them but written only once the game has enabled its RAM. Save sizes: 32 KB (Sega), 8 KB
(Codemasters), 128 bytes (EEPROM); an 8 KB save from another emulator is mirrored into both halves of the 16 KB bank.

**Region.** Japanese is chosen by override, else SG-1000, else a Japanese file-name tag, else the header region code (3 or 5)
when the name has no region tag, else a `.mk3` extension. PAL is chosen by override, else by a Europe / Australia name tag
with no NTSC tag. The FM unit is fitted on Japanese Master Systems when `FmUnit` is on (the default). All three are host
settings (`PalOverride`, `JapaneseOverride`, `FmUnit`, set in `src/BeamRacer.Host/EmulatorHost.System.cs` and
`src/NesAndroid/EmulatorHost.System.cs`).

**Peripherals.** Pads (port A / B, active low, TR / TH output read-back), Pause on NMI, Game Gear Start, the Light Phaser on
port A (trigger on TL; light on TH when the beam is within about 8 pixels of the aim on a bright pixel, latching the H
counter once per line; `Sms.PhaserSeesLight`). The Game Gear link port answers as "nothing connected".

## Firmware

There is no BIOS emulation and no way to load an original BIOS. `Sms.Reset` puts the machine in the state the BIOS documents
describe (`docs/cleanroom/SMSCORE.md`, "Direct boot"): Z80 in interrupt mode 1 with SP = DFF0h (not on the SG-1000, which
has no BIOS), port 3Eh = ABh, mapper banks 0 / 1 / 2, and VDP registers at the BIOS's mode-4 values (name table 3800h,
sprite table 3F00h; zeros on the TMS9918A). No Sega logo or trademark screen is drawn. Since there is no firmware, no
firmware identity travels with save states.

## Save states

- `Sms.SaveState` writes a 20-byte header (magic `SMSS`, version 1, CRC32 of the ROM file, a layout signature from
  `StateSnapshot.LayoutSignature`, the model) followed by the Brotli-compressed raw state (`src/SmsCore/Sms.Core.cs`).
- The raw state is `StateSnapshot`'s field-by-field snapshot of the core and its chips; fields marked `[NonState]` (the
  ROM, page tables, frame buffer, audio ring, host settings) are left out. Rewind, run-ahead and rollback netplay use the raw
  form (`SaveStateRaw` / `LoadStateRaw`).
- `LoadState` refuses another game, another model, another build's layout, another version, a damaged stream or more than
  2 MB decompressed; it snapshots the current state first and restores it if loading fails or `StateIsConsistent` rejects the
  values (CRAM size for the model, line in range, mapper and model enums, audio phases, YM2413 slot stages).
- After a load the page tables are rebuilt (`AfterStateLoad` -> `Remap`) and the audio queue cleared.
- `StateHash` (FNV-1a over CPU registers, cycle count, RAMs, EEPROM, VRAM, CRAM, VDP registers, banks and pads) drives the
  determinism checks.

## Viewers and debugger

The shared viewer interfaces of `src/NesCore/Inspect` ([Viewers](../tools/viewers.md)) are implemented in `Sms.Inspect.cs`, `SmsVdp.Inspect.cs` and `SmsPsg.Inspect.cs`: they read
the console without side effects (no register reads, no open bus or latch changes), and a debug mute changes only what is mixed,
never the chip's state. The processor debugger ([Debugger](../tools/debugger.md#the-processor-debugger-systems-other-than-the-nes))
sees the Z80 through `Sms.Debug.cs` and `Z80.Debug.cs`: each processor calls its hook (`CpuDebugHook`) before an instruction and, while a read or write
breakpoint is set, on each data access; with no debugger open the hook is null and costs one test an instruction. None of this is in
the save state. `NesTest inspecttest`, `cpudebugtest` and `disasmtest` check it.

## Testing

| Command | What it does | Stated result |
|---|---|---|
| `NesTest z80test [--part ss\|zex\|zexdoc\|zexall]` | Z80 alone: SingleStepTests JSON, ZEXDOC / ZEXALL under a CP/M shim (`tools/NesTest/Z80Test.cs`) | 1,604,000 / 1,604,000 single-step; ZEXDOC and ZEXALL pass (commit `d319e31`) |
| `NesTest smstest [--part roms\|state]` | FluBBa's VDP test as a Master System: results read from RAM at C900h; state round trip, determinism and damaged-state refusal on all three models (`tools/NesTest/SmsTest.cs`) | VDP test 55 / 55 (commit `7804f3a`, `SmsTest.RunRoms` comment, clean-room doc) |
| `NesTest smsshot <rom> <frames> <out.png> [--model sg\|sms\|gg]` | runs a game headless and saves the last picture | diagnostic |
| `NesTest coretest` | shared service checks on the Master System and Game Gear with the VDP test ROM: determinism, rewind, run-ahead, rollback netplay, movies with a power cycle, RAM search, achievements map and console id (`tools/NesTest/CoreTest.Sms.cs`) | added in `f4bae00` (no counts stated) |
| `NesTest compat <dir>` | library sweep; scripted pad input, flags HALT with interrupts off for 300+ frames as a hang (`tools/NesTest/CompatTest.Sms.cs`) | see the compatibility page |
| `NesTest baseline check tools/NesTest/baselines/{sg,sms,gg}-set.json` | regression hashes of system RAM and the ARGB frame at frames 600 / 1800 / 3000 | SG-1000 74 games, Master System / Mark III 336, Game Gear 366 (`f4bae00`; hashes only, no pass / fail verdicts) |

Test ROMs and data are fetched by `scripts/fetch-sms-testroms.sh`.

## Accuracy notes and known gaps

- **Line renderer.** Each line is drawn whole at its start, so mid-line changes to scroll, palette or registers appear on the
  next line, not at the pixel where they happen (`SmsVdp.Render.cs` header comment).
- **No VRAM access-timing limits.** VDP data-port accesses always succeed at any speed; the real chip's access slots are not
  modelled (no code for them in `SmsVdp.cs`).
- **Border not shown.** The output is the active picture only; the backdrop-coloured border is not part of the frame
  (`Sms.FinishPicture`).
- **YM2413 built-in voices are not the real chip's.** Notes, rhythm and envelopes are right, timbres differ; the synthesis
  uses floating-point tables, not the chip's integer arithmetic (`src/SmsCore/Ym2413.cs` remarks; clean-room doc).
- **No BIOS.** Original BIOS images cannot be loaded; games that rely on BIOS code or the BIOS's leftover RAM contents are
  not served (`Sms.Reset`; clean-room doc).
- **SG-1000 RAM size.** 8 KB everywhere instead of the 1 KB (SG-1000) / 2 KB (SC-3000) mirror (`Sms.cs` comment on `_ram`).
- **SC-3000 not modelled.** No keyboard, 8255 PPI, cassette or BASIC cartridge support was found in `src/SmsCore`; `.sc` files
  run as SG-1000 games.
- **No Game Gear "SMS mode".** Master System games run only as a Master System; there is no Game Gear running a `.sms` file
  through its compatibility mode (no such path in `Sms.Load`).
- **Export first-revision VDP not selectable.** Export consoles always get the 315-5246; the 315-5124 quirks apply only with
  the Japanese flag (`Sms.Load`).
- **The Paddle Control** (`Sms.Paddle.cs`, Emulation > Master System > Controller ports): the knob's two nibbles on bits 0-3,
  the button on bit 4, TR saying which nibble; the Japanese HPD-200 toggles TR itself (period unverified), the export mode
  follows TH from port 3Fh (SMS Power "Paddle"). Known paddle games get it in port A at load (an unverified list).
- **Peripherals not emulated.** No Sports Pad (no public protocol document), keyboard or Gear-to-Gear partner (the link
  port reports nothing connected, clean-room doc "The Game Gear link port"). The 3-D glasses are shown, not emulated as a
  device: a Master System game's writes to `$FFF8-$FFFB` (bit 0: 1 opens the left lens, 0 the right, SMS Power) pick the eye
  of the next picture, the last picture of each eye is kept while the game alternates them (`Sms.Glasses.cs`,
  `ShutterGlasses`), and the hosts show both eyes at once or in a headset; the console's own frames are unchanged.
- **Memory control port.** Port 3Eh is stored but only bit 2 (I/O disable) is honoured; cartridge / card / BIOS slot
  switching is not modelled (`Sms.In` / `Sms.Out`).
- **No open bus.** Unmapped reads return FFh (`Sms.ReadCart`, `Sms.In`).
- **Interrupt mode 0.** A non-RST byte on the bus is treated as RST 38h (`Z80.AcceptIrq` comment; no device of these systems
  drives one).
- **YM2413 sample rate constant.** `Ym2413.SampleRate` is fixed at the NTSC clock / 72, while a PAL-overridden Japanese
  console clocks it at the PAL rate (`Ym2413.cs`, `Sms.Load`): FM envelope and pitch tables would be about 1 percent off in
  that combination (inferred from code, unverified by test).
- **Nemesis mapper unreachable by detection** (see above; `SmsCartridge.Parse`).

## Improvements on the original hardware

- **HD packs** ([HD packs](../tools/hd-packs.md)): in mode 4 (Master System, Game Gear), while a pack or Record HD pack is
  attached, the background and the sprites note the tile source of each pixel left in the line (`SmsVdp.Hd.cs`; compositor
  and recorder shared, `NesCore/HdPacks`). The Game Gear's capture is the 160 x 144 it shows; the TMS9918A modes are not
  captured. With nothing attached the picture is the same (`NesTest hdtiletest`).
- **Cheat codes** ([Cheat codes](../tools/cheat-codes.md#master-system-game-gear-and-sg-1000)): Action Replay RAM codes are
  written before each frame; Game Genie and raw ROM codes replace what the Z80 reads from the cartridge (`Sms.Cheats.cs`,
  `Sms.cs`; the memory viewer's reads stay the cartridge's).
- **Direct boot**: no BIOS needed, no logo screen or header check (`Sms.Reset`).
- **Region by file name and header, with overrides**: PAL / NTSC, Japanese / export and the FM unit are host settings, so a
  Japanese game can run with FM on a "Japanese Master System" and an export one without (`Sms.Load`, host
  `EmulatorHost.System.cs`).
- **FM unit for every Japanese Master System game** on by default, without the physical add-on (`Sms.FmUnit`).
- **Battery saves loaded for any Sega / Codemasters game**, written only once used; 8 KB saves from other emulators accepted
  (`Sms.LoadBatteryRam`).
- **EEPROM games recognised by code**, so translated / patched baseball ROMs keep saving (`SmsCartridge.HasEepromCode`).
- **Unlabelled Korean / MSX-mapper games auto-detected** by their first bank write (`Sms.WriteCart`).
- **Repeatable power on** (fixed Z80 register values) for movies and netplay (`Z80.PowerOn`).
- **Light Phaser by mouse or touch**, using the hosts' Zapper aiming (`SegaInput.FromNesPads`).
- **Platform services** through `IConsoleCore`: save states, rewind, run-ahead, rollback netplay, movies, RAM search,
  RetroAchievements memory maps (Master System 11, Game Gear 15, SG-1000 33) (`Sms.Core.cs`).
- **Optional enhancements** ([manual](../manual/enhancements.md)), off by default: "Remove sprite limit" draws the sprites
  past the 8 (TMS modes: 4) of a line while the overflow, fifth-sprite and collision flags follow the chip's limit
  (`EvaluateMode4Sprites`, `EvaluateTmsSprites`, `SmsVdp.NoSpriteLimit`); "Overclock CPU" gives the Z80 held extra time
  before vertical blank (`Sms.Enhance.cs`).
- **Layer switches.** `SmsVdp.View.cs`: BG and sprites in mode 4 and the TMS modes, and the mode 4 tile priority bit, around the sprite drawing of each line; the collision and overflow flags are set as on the console.
