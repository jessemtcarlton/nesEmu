# Atari consoles: clean-room provenance

The Atari cores in `src/AtariCore` (2600, 5200, 7800, Lynx, the 400/800/XL/XE computers) were written from public hardware documentation and from black-box observation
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
| Colours | The NTSC colour carrier phase steps per hue (about 25.7 degrees), the PAL hue arrangement (greys at hues 0, 1, 14, 15) and the SECAM console's eight colours, from the *Stella Programmer's Guide* colour chart and the public TIA colour notes; the RGB values are computed (`AtariPalettes.cs`), not taken from a table. The 7800's NTSC hue step was checked again against the public measurement threads (AtariAge "definitive NTSC palettes", the Gopher2600 blog's NTSC colour posts): they put it between about 24 and 27.7 degrees depending on the console's colour pot and warm-up, 25.7 (180 / 7, hue 1 meeting hue 15) as the usual setting, and disagree on whether hue 1 is the colour burst's phase; the 25.7 kept here is within them. Kung-Fu Master's floor (blue here, yellow in ProSystem) is not a palette difference but a display-list-interrupt timing one (docs/site/data/platforms/atari8.json) |
| 7800: memory map, INPTCTRL, the 1.79 / 1.19 MHz CPU clock, 454-clock lines and 263 / 313-line frames, MARIA's registers, display list list (zones, holey DMA, DLI), display list headers (4- and 5-byte, indirect mode, character width), the graphics modes 160A / 160B / 320A / 320B / 320C / 320D, kangaroo mode, colour kill, DMA cost per header and byte, the joysticks' two-button mode and the Pause switch | *Atari 7800 ProSystem Software Guide* (public), the MARIA chip description in the 7800 development notes on AtariAge |
| 7800 cartridges: the .a78 header (title, size, type bits for POKEY, SuperGame banking and RAM, the 144 KB layout, Absolute, Activision, controllers, TV system, save device) | The public A78 header format notes (AtariAge / the 7800 homebrew community's specification) |
| POKEY: the four channels, AUDCTL (16-bit pairs, 1.79 MHz clocks, the 15 kHz base, high-pass filters, the 9-bit polynomial), the AUDC distortions, the polynomial counters, RANDOM, the paddle scan, the keyboard code, IRQEN / IRQST, the serial port | POKEY data sheet (C012294); *De Re Atari*, chapter on sound; the Atari 400/800 Hardware Manual |
| Lynx: memory map and MAPCTL, Mikey's timers (clock selects, linking, reload, done), the interrupt registers, the audio channels (feedback taps, integrate mode, stereo), the display DMA and palette registers, the serial port, the cartridge's page shift register and counter, SYSCTL1, IODIR / IODAT; Suzy's sprite control blocks (SPRCTL0 / 1, reload depth, palette reload, skip), the sprite data (literal and packed lines, quadrants, sizes, stretch, tilt, flips), the sprite types and collision depository, the math unit, the joystick and switch registers | The Epyx *Handy* hardware specification ("Lynx hardware reference", public) |
| Lynx cartridges: the .lnx header (bank page sizes, title, manufacturer, rotation, EEPROM type) | The public .lnx header description (the Lynx homebrew tools' documentation) |
| ANTIC: display list instructions (blank, jump, JVB, LMS, DLI, scroll bits), the playfield modes 2-F (heights, bytes per line, colours, hi-res), character sets (CHBASE alignment, CHACTL inversion / blanking / reflection, mode 3 descenders), fine scrolling (HSCROL widening the fetch, VSCROL starting and ending regions), playfield widths and their colour-clock windows, the 1 KB display list wrap, P/M DMA addressing (PMBASE, one- and two-line), the DMA cycle map (missile 0, display list 1, players 2-5, LMS 6-7, refresh from 25 every 4, playfield / character starts and rates, the cycle 106 stop), NMIST / NMIEN / NMIRES, the VBI at line 248 and DLI timing, WSYNC (cycle 105, the 104 deadline), VCOUNT, line and frame timing (114 cycles, 262 / 312 lines) | Avery Lee, *Altirra Hardware Reference Manual* (a public PDF document, chapters 4 and 14); *De Re Atari* (display lists, DLIs); the Atari 400/800 Hardware Manual |
| GTIA: registers, P/M positions and widths, graphics latches (GRACTL, VDELAY), the priority logic (the manual gives it as equations, used as given), fifth player and multicolour players, hi-res playfields, GTIA modes 9 / 10 / 11, collisions, triggers and their latch, CONSOL, the PAL register, the colour clock positions of the playfield widths, the delays of mid-line writes | *Altirra Hardware Reference Manual*, chapters 6 and 14; *De Re Atari* |
| 5200: memory map (RAM, the 32 KB cartridge window, GTIA at C000h, ANTIC at D400h, POKEY at E800h, the 2 KB firmware), the controllers (pots for the stick, CONSOL bits 0-1 selecting the keypad, bit 2 powering the pots, the keypad's KBCODE table, the top button on KR2 as shift / break, the bottom button on the triggers, keyboard debounce off) | *Altirra Hardware Reference Manual*, chapter 13 |
| 5200 firmware interface: the page-zero shadows (POKMSK 00h, RTCLOK 01h-02h, CRITIC 03h, ATRACT 04h, SDLSTL 05h-06h, SDMCTL 07h, PCOLR0-3 08h-0Bh, COLOR0-4 0Ch-10h, PADDL0-7 11h-18h) and the page-two vectors (VIMIRQ 200h ... VTIMR4 21Ah) | cc65's public 5200 headers (`_atari5200os.h`, the library's documentation of the console's RAM layout, read as a document) |
| 5200 cartridge boards: one-chip, two-chip 16 KB and the 40 KB Bounty Bob board | Worked out from the dumps' own code (where absolute operands point), see "5200 firmware" below; the Bounty Bob bank registers (4FF6h-4FF9h / 5FF6h-5FF9h) are as the computer version of that board is publicly described (unverified for the 5200) |
| 400/800/XL/XE memory map: RAM, the cartridge windows (8000h / A000h, TRIG3 on the XL / XE), the OS ROM (C000h-CFFFh and D800h-FFFFh), the self-test window (5000h-57FFh), I/O at D000h-D5FFh, PIA port B on the XL / XE (bit 0 OS ROM, bit 1 BASIC, bits 2-3 the 130XE bank, bit 4 CPU and bit 5 ANTIC bank access, bit 7 self-test), the 800's port B as joysticks 3-4 | *Altirra Hardware Reference Manual*, chapters 2, 5 and 8; the Atari 400/800 Hardware Manual (PIA) |
| Keyboard codes (the 64 key codes, Shift / Control bits, Break, the console keys on CONSOL) and POKEY's keyboard scan and interrupts | *Altirra Hardware Reference Manual*, chapter 7 (keyboard table); the Atari 400/800 Hardware Manual |
| Cartridges: standard 8 / 16 KB, XEGS 32-128 KB (D500h bank register), right-slot 8 KB; the .car header (CART, the type number, checksum) | *Altirra Hardware Reference Manual*, chapter 8 (cartridge types); the public .car format notes |
| OS interface: the documented vectors (E450h-E47Fh: DISKIV, DSKINV, CIOV, SIOV, SETVBV, SYSVBV, XITVBV, ... WARMSV, COLDSV), the page-zero and page-two variables (CASINI, WARMST, BOOT?, DOSVEC, DOSINI, POKMSK, RTCLOK, CRITIC, ATRACT, the screen variables, VDSLST ... VVBLKD, the timers, the shadows, HATABS, the IOCBs, the DCB), CIO's commands and status codes, the handler table layout (open, close, get, put, status, special minus one, JMP init), SIO's DCB, the boot process (the boot header, DOSINI / CASINI, BOOT?, the cartridge's flags at BFFDh and its init / run vectors), binary load files (INITAD / RUNAD), the graphics modes 0-15 (their ANTIC modes, sizes, the text window), ATASCII and the screen codes | *De Re Atari* (chapters on the OS, display lists and the I/O system); the *Altirra Hardware Reference Manual* where it names OS addresses |
| SIO disk commands (R, W, P, S, format) and status bytes, the 810's timing (command 2.63 ms, ACK 0.59 ms, 3.22 ms to the controller command, 9.66 ms to read a sector, 74.06 ms to return it, 5.3 ms a track step and 10 ms to settle, 288 rpm) | *Altirra Hardware Reference Manual*, chapter 10 (tables 51 and 56 and the 810 section) |
| Disk images: .atr (the 16-byte header, short boot sectors), .atx (the "AT8X" header, track records, sector lists with status and angular position, weak-sector chunks), .cas ("FUJI", "baud", "data" chunks), .xex (FFFFh segments) | The public descriptions of the formats (the .atr / .cas documents of the SIO2PC tools, the A8 preservation project's ATX description); checked by parsing the set's own images |
| KryoFlux flux dumps of 810 disks: the stream file's blocks (Flux1 / Flux2 / Flux3, Nop, Ovl16, OOB with index, stream end, KFInfo "sck" and end of file), FM recording (a clock pulse each bit cell, a data pulse in its middle for a 1), the 1771's ID and data marks with their missing clock bits (FEh / FBh / F8h with clock C7h), the ID field and the CCITT CRC-16 from FFFFh over the mark and the field | the KryoFlux stream file documentation (the format of the dump tool's files); the FD1771 data sheet (FM format, marks, CRC); that the 810 puts the complement of each data byte on the disk was shown by the dumps themselves (see below) |
| Lynx serial EEPROM | 93C46 ... 93C86 data sheets (command set); the cartridge wiring from the Lynx homebrew notes |

## Firmware replacements

- **400/800/XL/XE OS**: BeamRacer's own OS (`A8/Atari8Os.cs`, `Atari8.Os.cs`, `Atari8.Cio.cs`): a 16 KB image with the
  documented vector table, handler tables and RAM layout. Its routines are traps into C# (CIO, SIO, the disk interface, SETVBV,
  the system VBI, the keyboard IRQ, the device handlers, the boot); the NMI and IRQ entries, XITVBV and the memo pad are short
  6502 routines written for it. A blocking operation (a disk transfer, a handler waiting for a key) jumps to a wait loop so
  interrupts keep running while the drive's time passes. CIO calls handlers as 6502 routines through HATABS, so a DOS's D:
  handler loaded from disk works. The font is BeamRacer's own (the 5200's). There is no BASIC replacement; the user's original
  OS (10 KB / 16 KB) and BASIC (8 KB) are optional (unverified: no original ROMs were available here to run). Nothing of the
  originals was read.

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
- **5200**: see "5200 firmware" below.

## 5200 firmware

The 5200's firmware has "no defined vectors" (the hardware manual), yet games jump into it and read it. What BeamRacer's
replacement (`A5200/Bios5200.cs`) has to provide was learnt by running the original firmware as a black box under
BeamRacer's 5200 core (`NesTest a52probe --trace --bios <zip>`): for every entry into F800h-FFFFh from game code, the entry
and exit addresses, the stack pointer before and after, and the writes to page zero, page two and the chip registers made
before the CPU came back to the game; and the RAM and chip state at the game's first instruction. Games' own code was read
where they jump into or read the firmware (a game is not Atari firmware). The firmware's code was never read or
disassembled. Findings:

- A cartridge with FFh at BFFDh starts at line 0 of the first frame with nothing set up (S = FFh, I set). Any other starts
  about 258 frames later (after the title screen, which BeamRacer does not draw) with RAM and the chips cleared, the vectors
  VIMIRQ FC03h, VVBLKI FCB8h, VVBLKD FCB2h, VDSLST FEA1h, VKEYBD FD02h, VKEYPD FCB2h (the rest zero; BeamRacer points
  them at FCB2h), NMIEN C0h, SKCTL 02h, CONSOL 00h, and page zero holding the title screen's leftovers (RTCLOK FFh, SDLSTL
  2000h, SDMCTL 22h, PCOLR0 1Dh, COLOR1 0Fh, PADDL E4h). Defender builds its display list at 2000h and writes only the
  hardware pointer, so it needs SDLSTL to be 2000h.
- BeamRacer also leaves CHBASE at F8h, the firmware's font, which the title screen shows (unverified: the register cannot
  be read back); games that print text without setting it (the RealSports games' score lines) need it.
- The NMI enters at FCA2h, writes NMIRES and goes on through VDSLST or VVBLKI with nothing pushed.
- The IRQ enters at FC00h, then VIMIRQ (FC03h); keyboard interrupts reach VKEYBD with three bytes pushed and are answered
  by writing IRQEN with the other bits, then POKMSK. Defender's break handler ends PLA RTI, so the break interrupt is passed
  on with only A pushed.
- VVBLKD's default FCB2h pops three bytes and returns (PLA TAY PLA TAX PLA RTI); Gorf, Astro Chase, Frogger, K-Razy
  Shoot-Out and Wizard of Wor end their handlers by jumping there. Blue Print pushes the registers itself and jumps to
  FCBDh, five bytes into the system VBI at FCB8h (the length of the three pushes).
- The system VBI (seen in a test cartridge written for this, which left the vectors alone): RTCLOK's low byte (02h), and
  when it wraps 01h and ATRACT; DLISTH / DLISTL from 06h / 05h, DMACTL from 07h, COLBK down to COLPM0 from 10h down to 08h,
  PADDL7 down to PADDL0 from the pots, POTGO.
- Pitfall! and K-Razy Shoot-Out copy 12 bytes from FE95h to 200h: the default vector table (the six vectors above), which
  ends where the default DLI routine (FEA1h) starts.
- The keypad routine's result: Defender's VKEYPD routine compares A with 0Ch, 0Dh and 0Eh (Start, Pause, Reset), so the
  routine passes a key number in A; the digits' numbers follow, the numbers of * (0Ah) and # (0Bh) are unverified.
- Games show text in the firmware's font (CHBASE F8h); BeamRacer's font (`A8/AtariFont.cs`) is its own drawing in the same
  character order.

Checked over the 71 games of the No-Intro set: with the built-in firmware the same games reach a picture as with the original
(compat sweep in `docs/site/data/compat/a5200.json`).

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
- Errata: the timer's power-on state is recorded as a gap in the public documents in `docs/site/errata.md` ("Atari 2600: the
  RIOT timer at power-on").

## 400/800/XL/XE: what was observed

- The set's images were parsed (a short Python script, not in the repository) to check the .atx reading: three of the five
  files are track images (40 tracks), one ".atx" is really an 8 KB cartridge dump and opens as one. A.E. (Side A) has phantom
  (duplicate) sectors on track 5 and two empty tracks; its loader reads a chain of them whose path depends on the drive's exact
  timing. With the manual's ideal 810 timing it takes a path that crashes; changing the timing moves the crash, so it does
  not boot (cause unverified: the 810's real timing differs from the ideal, or the protection checks something else).
- Air Rescue I is a DOS 2 disk: DOS boots, installs its D: handler and loads AUTORUN.SYS through BeamRacer's CIO; the program
  then returns to DOS, which looks for DUP.SYS (not on the disk) and crashes. On a machine with BASIC, DOS returns to the
  BASIC cartridge instead; the disk's other files are CHOPPER.CAS and CHOPPER1.DTA, so it most likely needs BASIC (unverified).
- The KryoFlux set (three Sargon III disks, `NesTest compat` on "Atari - 8-bit Family (Kryoflux)") was decoded with the FM rules
  above (`AtariFlux.cs`; first tried with a short Python script, not in the repository). The dumps were made on a 96 tpi
  drive: every even dump track holds a disk track (its IDs say which), the odd ones are half tracks between. Every sector's
  CRC checks, but the boot sectors read as nonsense (a count of 252 sectors loaded at F8FFh) until each data byte is
  complemented: then they are DOS 2 boot sectors (3 sectors at 0700h, DOSINI 1540h, as on Air Rescue I's .atx). So the 810
  writes data complemented (its controller's data bus is inverted); the ID fields are not. The Program Disk and the Opening
  Book Disk are DOS 2 data disks without DOS.SYS: their boot code returns with carry set, a boot error on the machine too.
  Great Games and Chess Problems boots its own loader, reads 260 sectors, then sectors 1-5 of track 39 (a track with a second
  copy of sector 6 and a deleted data mark on sector 17), asks the drive's status and overwrites page 2 with its own data:
  most likely its copy protection deciding the disk is a copy (unverified: what it measures is not known).

## Test material

- `CoreTest.Atari8Flux.cs` writes the boot8 disk as a KryoFlux dump (FM, complemented data, two turns a track with index
  blocks, one sector with a bad data CRC), zips it and boots it.
- `tools/NesTest/fixtures/atari/hello8.s` (MIT): a binary load file that puts a line on E:, opens K:, reads keys, runs a
  deferred VBI through SETVBV, moves player 0 with the joystick and plays a POKEY tone. `boot8.s`: a boot disk's sectors (the
  documented boot header) that read a fourth sector through DSKINV. The test also builds an .atx of that disk with a missing
  sector, a one-record boot tape and an 8 KB cartridge.

- `tools/NesTest/fixtures/atari/bars2600.s`: a 2600 test program written for this project (MIT), assembled by NesTest's own
  assembler: colour bars, a joystick-driven player, missile and ball, a tone on Fire, Reset and Select read from SWCHB.
- `tools/NesTest/fixtures/atari/box7800.s`: a 7800 test program (MIT): a display list list built every frame, a
  joystick-driven box, a display list interrupt, a TIA tone.
- `tools/NesTest/fixtures/atari/box_lynx.s`: a Lynx test program (MIT), wrapped by NesTest into a .lnx with a directory entry:
  palette, display buffer, a Suzy sprite moved by the pad, Suzy's multiply, a tone on audio channel 0.
- `tools/NesTest/fixtures/atari/box5200.s`: a 5200 test program (MIT): a display list with a mode 7 title in the
  firmware's font, a DLI, player 0 moved by the stick, a POKEY tone on the bottom button, its own keypad interrupt handler.
- The No-Intro 2600, 5200, 7800 and Lynx sets (not in the repository) for the compatibility sweeps; hashes-only baselines
  `tools/NesTest/baselines/a2600-set.json`, `a5200-set.json`, `a7800-set.json`, `lynx-set.json`; the 8-bit family set (a zip of
  zips, extracted outside the repository for the sweep) in `a8-set.json`.

## Controllers (`A2600/Atari2600.Input.cs`, `A8/Atari8.Ports.cs`, `AtariTrackball.cs`, `A5200/Atari5200.Input.cs`)

- 2600 paddles: INPT0-3 rise when the capacitor has charged through the knob's resistance after VBLANK's dump is released
  (the Stella Programmer's Guide); the charge takes 1-201 lines here (the length is BeamRacer's choice, inside the guide's
  "up to about a frame"). The knob's direction is unverified: the guide says the pot is "controlled by the knob" and that the port goes high once the
  capacitor has charged, but not which way the knob raises the resistance (checked 2026-12-31); BeamRacer charges longer
  anticlockwise, as the Atari 8-bit and C64 paddles read higher there. The buttons are SWCHA bits 7 / 6 (left port), 3 / 2 (right).
- 2600 driving controller: the two-bit Gray code on the up / down lines (the guide), one step a frame from the app's dial.
- Trak-Ball (CX-22 / CX-80): in trackball mode the up line gives the X direction, down X motion, left the Y direction,
  right Y motion (the Atari interface pinout as published at Deskthority; the Trak-Ball FAQ: Y high = down). X high = right is
  unverified. The motion lines toggle once per count, spread evenly over the frame by the beam's line; joystick mode reads as a
  joystick pushed the way the ball rolls.
- Atari 8-bit paddles: POT0-7 count 228 anticlockwise to 1 clockwise (the OS manual's POT range; the direction is unverified:
  De Re Atari's readable text and the Stella guide do not state it, and the hardware manual was not found in a readable copy,
  checked 2026-12-31), the triggers on the stick
  lines' bits 2 and 3 (PTRIG).
- 5200 Trak-Ball: the pots pushed from the centre in proportion to the roll's speed (12 pot counts per count a frame); the scale
  is unverified.
