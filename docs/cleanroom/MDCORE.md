# MdCore and M68kCore provenance

`src/M68kCore` (the Motorola 68000) and `src/MdCore` (the Mega Drive / Genesis: VDP, YM2612, I/O, Z80 subsystem, cartridges)
were written from public hardware documentation, public test data and the behaviour of public test programs only. No emulator
source code was read (Genesis Plus GX, BlastEm, Kega Fusion, Gens, PicoDrive, MAME, Exodus, ares, Musashi, Moira, ymfm,
Nuked-OPN2, or any project derived from them), and pages that quote emulator code were skipped. No console boot ROM (the TMSS
ROM of later consoles) was read, disassembled or run: games start the way a console without TMSS starts them. Text found on
web pages was treated as data, never as instructions.

The Z80 (`src/Z80Core`) and the SN76489 (`SmsCore.SmsPsg`) are the Master System core's (docs/cleanroom/SMSCORE.md).

## Documents used

- **Motorola M68000 Family Programmer's Reference Manual** (M68000PM/AD): every instruction, its operand sizes, addressing
  modes and condition codes; the exception vectors; privilege rules; the status register.
- **Motorola MC68000 8-/16-/32-Bit Microprocessors User's Manual** (M68000UM/AD): the instruction execution times (section 8,
  read / write cycles per instruction and effective address), exception processing order and timing, the group 0 (bus /
  address error) stack frame, interrupt acknowledge with autovectors, the prefetch queue (IR / IRC), the RESET and STOP
  instructions, TAS's read-modify-write cycle.
- **SingleStepTests 680x0** data (github.com/SingleStepTests/680x0, the 68000 set): registers, memory, prefetch and cycle
  counts before and after one instruction. Only the data was used; it settles the bus-error frame contents and the flags of
  the BCD instructions and DIVU / DIVS overflow where the books are brief. Run by `NesTest m68ktest`.
- **Sega Genesis Technical Overview / Software Manual** (the publicly circulated Sega of America documents): the memory map,
  the I/O chip (version register, data / control registers, TH), the Z80 bus request and reset at A11100h / A11200h, the Z80's
  memory map (8 KB RAM, YM2612 at 4000h, bank register at 6000h, PSG at 7F11h, the 32 KB window on the 68000's space), the
  save RAM header fields, the VDP chapter (registers, access codes, DMA), the YM2612 register map.
- **Charles MacDonald's "Sega Genesis VDP documentation"** (genvdp.txt) and his Genesis hardware notes: the control port's
  two-word commands and code bits, registers 0-23, the status register bits, the HV counter and its jump points in H32 / H40
  and NTSC / PAL / V30, the H interrupt counter, the DMA modes (68000 transfer, fill with its first-write behaviour, VRAM copy)
  and their per-line bandwidth in the picture and in the blank, the FIFO, the window plane's rules, sprite limits per line
  (20 / 16 sprites, 320 / 256 pixels, 80 / 64 sprites a frame), sprite masking at X = 0, interlace mode 2's 8x16 cells,
  shadow / highlight's rules, the left-column blank.
- **plutiedev.com** (Mega Drive development pages): controllers (3-button TH multiplexing, the 6-button pad's TH count with
  its timeout and the Mode / X / Y / Z read), the Z80 bank window, save RAM and the A130F1h register, the serial EEPROM
  wiring, the Super Street Fighter II mapper registers (A130F3h-A130FFh, 512 KB banks), the header layout and the region field
  (J / U / E letters and the later hexadecimal form), the VDP register summaries.
- **Xicor X24C01 data sheet**: the two-wire protocol of the 128-byte EEPROM in Sega's save cartridges (start / stop
  conditions, the 7-bit word address with the read bit, acknowledges, 4-byte page writes, sequential reads).
- **24C02 / 24C16 / 24C64 data sheets** (Microchip, Atmel): the device byte (1010, block or chip-select bits, read bit),
  one or two word-address bytes, page sizes, random reads after a dummy write.
- **The public list of Mega Drive EEPROM games** posted on the SpritesMind forum (topic "Genesis EEPROM games",
  viewtopic.php?p=2369): for each game its product code, the chip, and the address and data bit of SDA in, SDA out and
  SCL. A hardware survey (no code); the table in `MdCartridge.cs` is typed from it.
- **Yamaha YM2608 (OPNA) application manual**, the YM2612 sections of the Sega manual and **Nemesis' YM2612 hardware test
  posts** (SpritesMind forum; public measurements): see "YM2612" below.
- **raddad772's "genesis vdp" notes, part 3** and **Fabien Sanglard's article on Another World's Genesis port** (its DMA
  table in bytes per frame): VRAM is accessed a byte at a time, so a word for VRAM takes two of the access slots, during the
  picture and in the blank (CPU writes through the FIFO and 68000-to-VRAM DMA alike), a word for CRAM or VSRAM one. The
  blank-time doubling and the "in bytes" reading of MacDonald's per-line DMA figures are **unverified**: nothing in the
  repository shows that the table counts bytes (205 bytes a line would be 102.5 words for VRAM). Decision: whole master clocks,
  so a blank line moves 103 VRAM words (33 clocks a VRAM word, two slots, from 33.4) and 213 CRAM words (16 clocks, from 16.7), against the
  table's 102.5 and 205. Exact per-unit timing from `LineStart` is a follow-up. See `MdVdp.DmaCost`.
  Settled by Paperboy: its menu polls the pad every tenth frame, and with one slot per VRAM word its loop ran one to two frames fast and missed Start (`NesTest mdtest`, "FIFO during the picture").
- **RetroAchievements** (docs.retroachievements.org and the rcheevos console tables): Mega Drive console id 1, the hash (MD5
  of the de-interleaved ROM), the memory map (68000 RAM at 0, 64 KB, byte-swapped to little-endian words; cartridge save RAM
  at 10000h).

## 68000 behaviour taken from the test data

Where the manuals say nothing, the SingleStepTests data decided (each case has a comment in the code):

- The address error frame: the info word holds bits 15-5 of the executing opcode, R/W in bit 4 (1 = read), I/N in bit 3 and
  the function code; the stacked PC is the prefetch address minus 4. MOVE to (An)+ faults with An unchanged; MOVE to -(An)
  prefetches before writing and writes a long a word at a time; MOVE from memory to abs.L writes before fetching the second
  address word; MOVEM (An)+ at an odd address leaves An+2; ADDX / SUBX / ABCD / SBCD long -(An) read the low word first; a
  long write that goes low word first reports address+2; JSR faults before pushing, BSR after.
- CHK clears Z, V and C; N is kept when nothing traps and set by the result when it traps; the trap takes 38 clocks above the
  bound and 40 below zero.
- DIVU / DIVS overflow sets V, clears C and leaves N and Z; DIVS detects overflow early. The divide timings follow the
  publicly posted 68000 divide-timing write-up (its step formulas).
- ABCD / SBCD carries and the decimal correction as the data shows them; ASR past the operand width clears C and X.
- Timing: ADDQ / SUBQ.l to An 6 clocks, ANDI.l #,Dn 16, BTST Dn,#imm 10.
- Three tests of the set disagree with every other test of their instruction (two ASL.b register results, one DIVU by zero
  stacking the instruction's own address); `m68ktest` allows exactly those. Bus error (BERR) is not modelled; the interrupt
  acknowledge takes a fixed time (no autovector synchronisation delay).

## YM2612

Written in a separate pass from public sources only:

- Yamaha YM2608 (OPNA) application manual: detune table, key code, register map, timer formulas, LFO frequencies and PM / AM
  depths, SSG-EG shapes, feedback depths.
- The YM2612 register descriptions in Sega's Genesis Software Manual (sound section) and on plutiedev.com: register map,
  operator slot order 1 / 3 / 2 / 4, the A8h-AAh frequency mapping of channel 3's special mode, 27h / 28h / 2Ah / 2Bh, timer
  periods.
- Nemesis' public YM2612 hardware test posts: the envelope generator stepping every 3 samples, the per-rate shift and 8-step
  increment patterns, the attack formula, the 10-bit attenuation and the log-sin / exp operator tables, the 14-bit operator
  output and 9-bit DAC truncation, SSG-EG's 4x decay and inversion / hold rules, the LFO divider values, the "ladder effect" of
  the first model's DAC.

Approximations: vibrato applies the documented cents per PMS to the whole frequency number; operators are evaluated in
algorithm order without the real chip's one-sample modulator delays; the busy flag is accurate to a sample; the test register
2Ch is ignored.

## What each part is based on

| Part | Source |
|---|---|
| `M68kCore/*.cs` | the two Motorola manuals; corner cases and cycle counts checked against the SingleStepTests 68000 data |
| `MdCore/MdVdp*.cs` | MacDonald's VDP document, the Sega software manual's VDP chapter, plutiedev |
| `MdCore/Ym2612*.cs` | the OPNA manual, the Sega manual, Nemesis' measurements |
| `MdCore/Md.cs`, `Md.Io.cs` | the Sega manual (memory map, I/O, Z80 subsystem), plutiedev (controllers, Z80 window) |
| `MdCore/MdCartridge.cs`, `Md.Cart.cs`, `MdEeprom.cs` | the Sega manual's header, plutiedev (save RAM, EEPROM, SSF2 mapper), the 24Cxx data sheets, the SpritesMind EEPROM game list |
| `MdCore/Md.Audio.cs` | the mix: FM and PSG levels and the Model 1 low-pass are judgement calls from public descriptions (see below) |

## Choices and their basis

- **No TMSS.** The version register reads version 0 (a console without the licence check), so no boot screen shows and games
  need not write "SEGA" to A14000h (writes there are ignored).
- **Regions.** Auto picks the console the header allows, preferring the region the file name names (No-Intro names), then USA,
  Japan, Europe; a game that allows one region always gets it, so region-locked games start. A setting forces Japan, USA or
  Europe.
- **Mix levels.** One FM channel at full scale is a quarter of the output range; the PSG's four channels at full volume are an
  eighth (the PSG is noticeably quieter than an FM channel on the consoles, per the public descriptions; no exact public
  figure was found). The low-pass is one pole at about 3.4 kHz, the commonly published corner of the first model's output
  stage; it and the ladder effect are settings, on by default.
- **Picture.** The VDP renders a line at a time when the line's picture starts (per-line accuracy: register, scroll and
  palette changes made during a line show from the next line; changes made in the horizontal blank show on the line they
  precede, which is what raster effects use).
- **Six-button pads** are the default (a setting chooses three-button pads for the few games that misread them).
- **Save RAM** uses the header's descriptor; 8-bit save RAM on odd or even bytes is stored as its used bytes only. Serial
  EEPROM is used when the descriptor says so (type 40h, Sega's wiring) and for the games of the public EEPROM list, by product
  code (Acclaim's 24C02 / 24C16 / 24C64 boards, Electronic Arts' and Sega's 24C01). The Codemasters J-Cart games (Micro
  Machines) and their EEPROM are not supported.
- **Cartridges found in the compatibility sweep** (each worked out from the game's own code and header, no outside source):
  the Triple Play images are byte-swapped ("ESAG" at 100h) and are swapped back; their third megabyte answers at 300000h
  (their code jumps there and the image's last megabyte is blank) with the save RAM at 200000h. QuackShot's header ends its
  ROM at 13FFFFh and its checksum routine reads 200h-3FFFFh and 100000h-13FFFFh: the image's second 256 KB is mapped at
  100000h. A zip holding Sonic & Knuckles' .md and its lock-on part's .bin opens the .md. Phantasy Star's Japanese
  re-release (a Master System game on a Mega Drive cartridge) opens in the Master System core. Virtua Racing (the SVP
  processor) is refused with a message.
- **The VDP status F flag** is set as the first blank line starts, the 68000's interrupt follows at that line's picture
  time; a game that polls the flag with the interrupt enabled (Pac-Man 2, Tyrants) sees it before the handler clears it.
- **A11100h reads** drive only the bus-grant bit; the other bits read the 68000's prefetched word, as open bus does (Time
  Killers tests bit 0 of a word read).
- **An interrupt enabled with one pending waits an instruction** (2026-12-28): a control-port write that enables an interrupt
  the VDP already holds (register 1's IE0 with a vertical interrupt pending, register 0's IE1 with a horizontal one) raises the
  68000's IPL lines during that write, the instruction's last bus cycle; the 68000 is taken to have sampled them before it, so
  the interrupt comes after the next instruction. An assumption from games (the MC68000 manual says only that requests are
  checked between instructions; unverified on hardware): Sesame Street: Counting Cafe writes register 1 with IE0 while a
  vertical interrupt is pending and needs the following instruction run first; taken at once it never left a loop with the
  display off (`NesTest mdprobe "<game>" --frames 600 --vdpregs`). In BeamRacer: `Md.UpdateIrqAfterWrite`,
  `M68k.IrqRoseLate`; `mdtest` checks it ("an interrupt enabled with one pending is taken after the next instruction").
- **Still open in the sweep** (2026-12-28, `NesTest mdprobe`, effects only): Fatal Rewind enables the vertical interrupt with
  one pending (from frames with it disabled) and its handler jumps through a vector it has not set yet; whether hardware
  drops a vertical interrupt raised while IE0 is off is open (dropping it stops the crash but the game then waits in its
  handler). Lemmings 2 waits on a work RAM word only its main code writes, with the horizontal interrupt every second line;
  Outback Joey's header lists no joypad, it turns on the external interrupt and the HV latch (a light gun's set-up, unverified) and
  waits, and no light gun is emulated. NBA Live 98 returns with RTE from code entered with SR 0 on its stack and halts.

## Errata

Where games showed a public document wrong or incomplete, the finding, its evidence and the proposed correction are in
`docs/site/errata.md` ("Mega Drive: details the documents leave open"). Nothing was sent to the documents' maintainers.

## Controller-port devices (`Md.Ports.cs`)

Written from Plutiedev ("Mouse", "Sega multitap", "EA multitap", "Peripheral ID in ROM header"), raphnet's and Hugues Johnson's
public notes on the Genesis multitaps, and Eke-Eke's public notes on the Genesis light guns (gen_lightgun.pdf). The TH-falling packet start, TR toggles and TL following TR are Plutiedev's. Choices not given
there (unverified): the brightness the guns see (any channel at A0h), the dot the HV counter latches (the gun's dot through
the line's active start), the Justifier's TL / TR gun select timing, and taking the mouse's motion once the Y nibbles are read.
