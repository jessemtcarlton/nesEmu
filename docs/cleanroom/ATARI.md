# Atari consoles: clean-room provenance

The Atari cores in `src/AtariCore` (2600, 7800, Lynx) were written from public hardware documentation and from black-box observation
only. No emulator's source code was read (Stella, ProSystem, a7800, Atari800, Altirra's source, Handy, Mednafen / Beetle, MAME
and others), and no Atari firmware was disassembled. The CPU is `src/Mos6502Core` (see [MOS6502.md](MOS6502.md)).

## Sources

| Part | Documents |
| --- | --- |
| 2600 TIA: registers, playfield, players, missiles, ball, NUSIZ copies, VDEL, REFP, priorities and score mode, collisions, WSYNC, VSYNC / VBLANK, input ports and the paddle dump transistors, audio controls | *Stella Programmer's Guide* (Steve Wright, 1979; the public transcription by Charles Sinnett) |
| TIA object counters and timing: the reset delays (the 4 / 5 colour clock start of players, missiles and the ball), the copy start positions, HMOVE's extra clock pulses and the HMOVE "comb" (late HBLANK), the playfield's 4-clock granularity | Andrew Towers, *Atari 2600 TIA Hardware Notes* (public, AtariAge) |
| TIA audio: the AUDC modes, the 4-, 5- and 9-bit polynomials, the divide-by-31 and divide-by-3 modes, the 30 kHz audio clock (two per scan line) | *Stella Programmer's Guide*; the TIA audio description in the public TIA schematics notes (AtariAge archive) |
| RIOT (6532): 128 bytes of RAM, ports A / B with their direction registers, the interval timer (1 / 8 / 64 / 1024), the underflow behaviour (decrement every cycle after zero until read / rewritten), the PA7 edge flag | MOS 6532 data sheet; *Stella Programmer's Guide* section on the PIA |
| Address decoding (A12 cartridge, A7 TIA, A9 RAM / RIOT) | *Stella Programmer's Guide*; the 2600 schematic (public) |
| Bank switching: 2K / 4K, F8 / F6 / F4 / EF and the Superchip RAM, FA (CBS RAM Plus), FE (Activision: the stack access at 01FEh and the next byte's bit 5), E0 (Parker Brothers 1K slices), E7 (M Network RAM banks), 3F (Tigervision), 3E, UA, 0840, SB, X07, CV (Commavid), DPC (Pitfall II's display processor: data fetchers, masks, music mode, random number generator) | Kevin Horton, *Atari 2600 bankswitching methods* (`bankswitch_sizes.txt` / `2600bank.txt`, public); David Crane's DPC patent (US 4,644,495, public) for the DPC; AtariAge's bankswitching notes for 3E, SB and X07 |
| Controllers: joystick (SWCHA nibbles), paddles (INPT0-3 charge time, fire on SWCHA), driving controller (2-bit Gray code on SWCHA), keypads (rows on SWCHA, columns on INPT0/1/4 or 2/3/5), booster grip (INPT0/1 / 2/3 buttons) | *Stella Programmer's Guide*; Atari controller service manuals (public); AtariAge controller pin-out notes |
| Console switches (SWCHB: Reset, Select, colour / B&W, difficulties) | *Stella Programmer's Guide* |
| Supercharger (AR): the 6 KB RAM in three banks, the control byte (ROM power, write enable, the eight bank pairs), RAM writes by reads (the byte latched from an access to 1000h-10FFh and stored by the fifth address change after it), the tape's load format (8 KB of pages and the 256-byte header: start address, control byte, page count, load number, the page table) | Kevin Horton's bankswitching notes; the public Supercharger technical notes (*sctech.txt*) |
| Colours | The NTSC colour carrier phase steps per hue (about 25.7 degrees), the PAL hue arrangement (greys at hues 0, 1, 14, 15) and the SECAM console's eight colours, from the *Stella Programmer's Guide* colour chart and the public TIA colour notes; the RGB values are computed (`AtariPalettes.cs`), not taken from a table |
| 7800: memory map, INPTCTRL, the 1.79 / 1.19 MHz CPU clock, 454-clock lines and 263 / 313-line frames, MARIA's registers, display list list (zones, holey DMA, DLI), display list headers (4- and 5-byte, indirect mode, character width), the graphics modes 160A / 160B / 320A / 320B / 320C / 320D, kangaroo mode, colour kill, DMA cost per header and byte, the joysticks' two-button mode and the Pause switch | *Atari 7800 ProSystem Software Guide* (public), the MARIA chip description in the 7800 development notes on AtariAge |
| 7800 cartridges: the .a78 header (title, size, type bits for POKEY, SuperGame banking and RAM, the 144 KB layout, Absolute, Activision, controllers, TV system, save device) | The public A78 header format notes (AtariAge / the 7800 homebrew community's specification) |
| POKEY: the four channels, AUDCTL (16-bit pairs, 1.79 MHz clocks, the 15 kHz base, high-pass filters, the 9-bit polynomial), the AUDC distortions, the polynomial counters, RANDOM, the paddle scan, the keyboard code, IRQEN / IRQST, the serial port | POKEY data sheet (C012294); *De Re Atari*, chapter on sound; the Atari 400/800 Hardware Manual |
| Lynx: memory map and MAPCTL, Mikey's timers (clock selects, linking, reload, done), the interrupt registers, the audio channels (feedback taps, integrate mode, stereo), the display DMA and palette registers, the serial port, the cartridge's page shift register and counter, SYSCTL1, IODIR / IODAT; Suzy's sprite control blocks (SPRCTL0 / 1, reload depth, palette reload, skip), the sprite data (literal and packed lines, quadrants, sizes, stretch, tilt, flips), the sprite types and collision depository, the math unit, the joystick and switch registers | The Epyx *Handy* hardware specification ("Lynx hardware reference", public) |
| Lynx cartridges: the .lnx header (bank page sizes, title, manufacturer, rotation, EEPROM type) | The public .lnx header description (the Lynx homebrew tools' documentation) |
| Lynx serial EEPROM | 93C46 ... 93C86 data sheets (command set); the cartridge wiring from the Lynx homebrew notes |

## Firmware replacements

- **7800**: without the original BIOS the console is put in the state the BIOS leaves for a 7800 cartridge (INPTCTRL $07: locked, MARIA
  on, BIOS out; MARIA's DMA off; S = $FF, I set) and the CPU starts at the cartridge's reset vector. The BIOS's cartridge
  signature (encryption) check is not done. 2600 cartridges run on the 2600 platform. The original BIOS (4 KB) is selectable;
  it is run as is, never read.
- **2600 Supercharger**: the Supercharger's own ROM reads the tape. BeamRacer does not use it: its stand-in ROM is blank but for
  the reset vector (F800h); when the CPU fetches F800h with the ROM switched in, the cartridge copies the wanted load's pages
  into RAM as the page table says, sets the control byte from the header and feeds the CPU a JMP to the load's start address. At
  power-on that is the image's first load; later (a multi-load game going back to F800h) the load whose number the game left at
  RAM 80h.
- **Lynx**: see "Lynx boot" below.

## Lynx boot

Atari's boot ROM (512 bytes) is optional; with it the console starts at its reset vector as the hardware does. Without it
(`LynxBoot.cs`) the console starts as follows. The layout below was learnt by running the original boot ROM as a black box over
the 74 games of the No-Intro set and watching the bus (NesTest `lynxprobe`): which cartridge bytes were read, where they were
written, and where the CPU ran. The boot ROM's code was never read or disassembled, and neither were the cartridges' loaders.

- The boot ROM clears RAM 0200h-FBFFh, reads the encrypted loader from the start of the cartridge (a block count byte, then
  51-byte blocks: 3 blocks in 68 games, 5 in 6), and the CPU then runs loader code in RAM at 5000h and 0200h; that loader
  reads the cartridge's directory, copies the first file (the title picture) and the second (the program) to their load
  addresses and starts the program.
- The directory starts 256 bytes after the encrypted loader (offset 19Ah after a 3-block loader, 200h after a 5-block one,
  in every game of the set). An entry is 8 bytes: page, offset in the page (2), flags, load address (2), length (2) - the
  layout public Lynx homebrew documentation gives for the cartridge directory. Files run on through the pages (the counter
  running through each page, then the next page).
- BeamRacer's start-up does the last step itself: it clears RAM, sets the display timers to the usual 59.9 Hz and the
  cartridge port's pins (IODIR / IODAT 1Ah) as observed, copies the two files and starts the CPU at the second file's load
  address, with the cartridge's page and counter just past it (where the observed loader leaves them). Nothing is decrypted;
  the encrypted loader is skipped. A cartridge with only one sensible entry gets that file started; one with none starts a
  CPU that idles (a blank screen).
- Checked by booting every game of the set both ways and comparing pictures after 900 frames: with the original ROM 70 of 74
  show a picture at that moment, with the built-in start-up 69; A.P.B., Bubble Trouble and Jimmy Connors' Tennis show a
  picture only with the original ROM (a gap: some state the loader leaves that the start-up does not).

## 7800 headerless images

Dumps without an .a78 header do not say how their cartridge switches banks. BeamRacer guesses from the size (144 KB:
SuperGame with its first bank at 4000h; more than 48 KB: SuperGame; else flat) and keeps a short table of CRC-32s for the
dumps whose type the size does not give (`Cart7800.KnownTypes`). The table was made by running each such game under every
header type (`NesTest a78probe --shots`) and keeping the type whose pictures show the game; no other emulator's or
database's data was used.

## What was observed instead of read

- Frame shape: games that make 262 lines (NTSC) or 312 (PAL) are shown 160 x 228 (NTSC) or 160 x 240 (PAL); the window of
  lines shown follows the first line VBLANK leaves visible, and moves only when three frames agree (a picture that bounces by
  a line now and then stays still). The frame rate follows the line count the game makes.
- Cartridge detection: by size and by counting byte patterns that only one scheme's code uses (stores to 3Fh / 3Eh, accesses of
  the E0 hot spots from the fixed last 1 KB, accesses of the E7 hot spots, accesses of 0800h / 0840h, the FE scheme's JSRs from
  the F000h bank into D000h-DFFFh and no F8 hot spot accesses, stores into the Commavid RAM window), and a Superchip is assumed
  when its RAM's write port is stored to often or the first 256 bytes of every bank are the same fill.
- The RIOT timer's power-on state is undefined; it starts at 40h counting by 1024, because games that wait on it before
  ever setting it (Activision's Boxing, Pitfall II) need it still counting at its slow rate. Written from the scheme descriptions above, then tuned on the
  No-Intro set's results (game titles only, no code).

## Test material

- `tools/NesTest/fixtures/atari/bars2600.s`: a 2600 test program written for this project (MIT), assembled by NesTest's own
  assembler: colour bars, a joystick-driven player, missile and ball, a tone on Fire, Reset and Select read from SWCHB.
- `tools/NesTest/fixtures/atari/box7800.s`: a 7800 test program (MIT): a display list list built every frame, a
  joystick-driven box, a display list interrupt, a TIA tone.
- `tools/NesTest/fixtures/atari/box_lynx.s`: a Lynx test program (MIT), wrapped by NesTest into a .lnx with a directory entry:
  palette, display buffer, a Suzy sprite moved by the pad, Suzy's multiply, a tone on audio channel 0.
- The No-Intro 2600, 7800 and Lynx sets (not in the repository) for the compatibility sweeps; hashes-only baselines
  `tools/NesTest/baselines/a2600-set.json`, `a7800-set.json`, `lynx-set.json`.
