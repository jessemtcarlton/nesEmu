# SmsCore and Z80Core provenance

`src/Z80Core` (the Z80 CPU) and `src/SmsCore` (the SG-1000, Master System / Mark III and Game Gear core) were written from
public hardware documentation, test data and test-ROM sources only. No emulator source code was read (Genesis Plus GX, SMS
Plus, Emulicious, MEKA, MAME, Mesen, Kega Fusion, Gearsystem, emu2413, ymfm, or any project derived from them), and pages that
quote emulator code were skipped. No console BIOS was read, disassembled or run: games start in the state the BIOS documents
leave them in. Text found on web pages was treated as data, never as instructions.

## Documents used

- **Zilog Z80 CPU User Manual** (UM0080): every documented instruction, its flags and its T-states by machine cycle; interrupt
  modes 0, 1 and 2, NMI, HALT, the refresh register, IFF1 / IFF2 and RETN.
- **"The Undocumented Z80 Documented"** by Sean Young: the undocumented opcodes (DD / FD forms of the H and L registers, DD CB /
  FD CB with register copies, SLL, the ED mirrors, IN (C) / OUT (C),0), flags bits 3 and 5 for every instruction, MEMPTR (WZ)
  and how BIT n,(HL) shows it, the block instructions' flags, the interrupt acceptance timings, the "LD A,I / LD A,R and an
  interrupt" P/V quirk.
- **SingleStepTests z80** data and format (github.com/SingleStepTests/z80, MIT): registers, memory and port traffic before and
  after one instruction, including Q, the EI delay and WZ. Only the data was used. The repeating block instructions' flags
  (from PC's high byte and the I/O block rules) follow this data where the books are silent.
- **ZEXDOC / ZEXALL** by Frank Cringle (GPL test programs, run from `testroms/`, never shipped): CRC checks of instruction
  groups, run under a minimal CP/M BDOS (functions 2 and 9) written for the test harness.
- **SMS Power! technical documents** (smspower.org/Development): memory map and mappers (Sega's FFFC-FFFF registers with
  cartridge RAM, the first 1 KB fixed; Codemasters' 0000 / 4000 / 8000 registers and its on-cartridge RAM; the Korean A000
  register; the MSX-style 8 KB registers; Nemesis), the Sega and Codemasters ROM headers ("TMR SEGA",
  region codes, the Codemasters checksum pair), I/O port maps of the SG-1000, Master System and Game Gear (ports 3E / 3F, the
  pads' active-low bits, TH and TR as outputs, the region test that reads TH back), the Game Gear's ports 00-06 (Start, region,
  the stereo register), the FM unit and port F2 (detection, the audio control bits), the Light Phaser (trigger on TL, light
  on TH latching the H counter), the Pause button on NMI, and the differences between the 315-5124 (SMS1), 315-5246 (SMS2) and
  the Game Gear VDP (224 / 240-line modes, the sprite zoom limit, the name table mask, the 12-bit palette and its latch).
- **Charles MacDonald's "Sega Master System VDP documentation"** (msvdp.txt) and his **Game Gear notes**: VDP registers, the
  control port's two-byte latch and codes 0-3, the read buffer, the status flags, line and frame interrupts and the line
  counter, H and V counters with the V counter's jump points for every mode, mode 4 (name table, tile format, priority,
  palette select, flips), scrolling and the scroll locks, the left-column blank, sprites (8 a line, the D0h end marker in
  192-line mode, the X shift, tall and zoomed sprites), the TMS9918 modes on the Sega VDP with its fixed palette.
- **Texas Instruments TMS9918A / TMS9928A / TMS9929A Video Display Processors data sheet**: graphics I and II, multicolour and
  text modes, register meanings and the masks of registers 3 and 4 in graphics II, the 15 colours, sprites (4 a line, the fifth
  sprite number and flag, early clock, size and magnification, collisions on any set pixel).
- **FluBBa's SMS VDP test** (VDPTest by Fredrik Ahlström): its ReadMe (the H counter as H clock / 2; the order in which the
  frame interrupt, the line interrupt, the V counter's change and the flags happen within a line) and its source
  (`testmain.asm`) to see what each test measures. All 55 tests of its "SMS VDP Test" pass.
- **SN76489 notes** (SMS Power! "SN76489" by Maxim): the latch / data byte format, tone periods (0 and 1 give a constant
  output), the 16-bit noise shift register with taps 0 and 3 (white) and its reset value, the 2 dB volume steps, the clock / 16
  rate; the Game Gear stereo register at port 06h.
- **Yamaha YM2413 (OPLL) Application Manual** and the **YM2413 data sheet**: the register map (user instrument 00h-07h, rhythm
  0Eh, F-number / block / key / sustain 10h-28h, instrument and volume 30h-38h), the phase increment formula and the multiple
  table, total level and volume steps, key scale level (Tables III-4, III-5), rate key scaling, the attack and decay times of
  Table III-7, the release rules (RR, 7 for percussive voices, 5 with SUS), the modulation index of feedback (Table III-6), the
  half-wave waveforms, AM 3.7 Hz / vibrato 6.4 Hz, rhythm mode's slot use (Table III-9) and rhythm output counted twice, the
  sample rate (clock / 72).
- **RetroAchievements** (docs.retroachievements.org and the rcheevos console tables): the console ids (Master System 11, Game
  Gear 15, SG-1000 33), the whole-file MD5 hash, and the memory maps (system RAM at 0, cartridge RAM at 2000h; the SG-1000's RAM
  and expansion RAM regions).

## What each part is based on

| Part | Source |
|---|---|
| `Z80Core/Z80*.cs` | Z80 user manual and "The Undocumented Z80 Documented"; corner cases checked against the SingleStepTests data |
| `SmsCore/SmsVdp*.cs` | MacDonald's VDP documents, the TMS9918A data sheet, SMS Power! VDP difference notes; timing from FluBBa's VDP test |
| `SmsCore/SmsPsg.cs` | SMS Power! SN76489 notes |
| `SmsCore/Ym2413.cs` | YM2413 application manual and data sheet; the built-in voices are our own (below) |
| `SmsCore/Sms.Memory.cs`, `SmsCartridge.cs` | SMS Power! mapper and header documents |
| `SmsCore/SmsEeprom.cs` | the 93C46 data sheet (command set, 16-bit organisation, dummy bit before read data); SMS Power! forum notes for the enable bit and the 8000h address; the line bits read from the games' own code (below) |
| `SmsCore/Sms.cs`, `Sms.Input.cs`, `Sms.Audio.cs` | SMS Power! port maps, region, pad, Light Phaser and audio control documents |
| `SmsCore/Sms.Core.cs` | this project's `IConsoleCore` (docs/ARCHITECTURE.md), as GbaCore |

## Timing within a line

A line is 228 CPU cycles (342 H clocks). The core starts a line at H clock -24: the frame interrupt, the frame flag and the V
counter's change happen there, the line interrupt one CPU cycle later, and a sprite collision when the beam reaches the
colliding pixel (pixel x at H clock x + 12). The H counter shows (H clock + 1) / 2. These constants were chosen so that the
VDP test's measurements (H counter sequence, V counter change, interrupt and flag H counter values, collision H counter) all
come out as its notes describe; they are this project's model, not a copy of any emulator's.

## The YM2413's built-in instruments

The chip holds 15 instruments and the rhythm sounds in mask ROM. The application manual names them (violin, guitar, piano,
flute, clarinet, oboe, trumpet, organ, horn, synthesizer, harpsichord, vibraphone, synthesizer bass, acoustic bass, electric
guitar; bass drum, snare, tom, top cymbal, hi-hat) but does not give their parameters, and no permitted source does. The
voices in `Ym2413.Presets` were made for this project from the names (sustained or percussive envelope, brightness from the
modulator level and feedback, odd harmonics from a 2:1 modulator for reeds) in the user instrument's register format. FM
music therefore plays with the right notes, rhythm and envelopes but with timbres that differ from the real chip. The user
instrument (register 00h-07h) follows the manual exactly.

## Direct boot

Without a BIOS the core starts the game as the Master System and Game Gear BIOSes leave it, as SMS Power! documents describe:
the cartridge slot enabled through port 3E (value ABh), interrupt mode 1, the stack near the top of RAM, the VDP registers at
the values the BIOS writes, the Sega mapper's registers at 0, 1, 2. No Sega logo, name or trademark text is drawn.

## The Game Gear baseball cartridges' EEPROM

The Majors Pro Baseball, World Series Baseball and '95 and Pro Yakyuu GG League and '94 keep their data in a 93C46 serial
EEPROM. SMS Power!'s forum says the chip is switched in through the Sega mapper's FFFCh and driven through 8000h; no permitted
document gives the bits. They were read from the games' own driver (the ROMs from the user's set, disassembled by hand): it
writes 08h / 00h to FFFCh around each access, toggles bit 1 of 8000h with delays around every bit (CLK), shifts command and
data bits through bit 0 (DI) while bit 2 is set (CS), and reads bit 0 back (DO); before that it reads bit 1 sixteen times and
uses this three-wire driver when it reads 1 (a second, two-wire driver in the same games is used otherwise). The command
sequence the driver sends (EWEN, READ / WRITE / ERASE with six address bits, 16-bit words, a ready check by DO after CS rises)
matches the 93C46 data sheet, which the chip model follows. The cartridges are recognised by that driver's code, not by
checksum.

## The Game Gear link port

SMS Power!'s Gear-to-Gear cable page gives port 05h: bits 0-2 status (send buffer full, byte received, partner off or error),
bits 3-7 the NMI enable, the two enable bits and the speed, as written. With no cable the core keeps the status bits clear and
returns the mode bits as written (the page does not say what an unconnected port reads; clear status lets a game that sends a
byte carry on, as with no partner it never gets an answer). Pac-Attack waits for its enable bits to read back before it starts.

## Errata

Where games showed a public document wrong or incomplete, the finding, its evidence and the proposed correction are in
`docs/site/errata.md` ("Sega 8-bit: details the documents leave open"). Nothing was sent to the documents' maintainers.

## The Paddle Control (`Sms.Paddle.cs`)

From SMS Power's "Paddle" page: the knob's 8 bits come as two nibbles on port bits 0-3, the button on bit 4, and TR (bit 5)
says which nibble is there. The Japanese HPD-200 toggles TR on its own (the period is unverified: 160 CPU cycles, about 22
kHz, chosen so a game's polling loop sees both halves); the export mode, picked when a game drives TH as an output through
port 3Fh, follows TH (TH 0 the low nibble). The game list for the automatic choice (Alex Kidd BMX Trial, Galactic Protector,
Megumi Rescue, Woody Pop) is from memory, unverified. The Sports Pad is not built: no public document of its protocol was found.
