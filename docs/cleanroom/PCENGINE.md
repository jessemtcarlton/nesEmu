# PceCore provenance

`src/PceCore` (the PC Engine / TurboGrafx-16 and the SuperGrafx; the CD-ROM² unit is not emulated yet: the HuC6280 CPU with its timer, interrupt
controller and PSG, the HuC6270 VDC, the HuC6260 VCE, the HuC6202 VPC, HuCards and their mappers, the joypad protocols) was
written from public hardware documentation and public test data only. No emulator source code was read (Mednafen, Mesen,
Geargrafx, Ootake, Magic Engine, MAME, Hu-Go!, TGEmu, bsnes / higan / ares, RetroArch cores, or any project derived from them),
and pages that quote emulator code were skipped (Charles MacDonald's site also hosts his emulator's source; only his text
documents were read). The System Card BIOS was never read, disassembled or run here. Text found on web pages was treated as
data, never as instructions.

## Documents used

- **pcetech.txt** (Charles MacDonald, "PC Engine technical documentation"; read through the Internet Archive's copy of
  cgfm2.emuviews.com): the CPU's memory map and the MPR registers, the I/O page (VDC at 0000h, VCE 0400h, PSG 0800h, timer 0C00h,
  joypad 1000h, interrupt controller 1400h, CD 1800h) and its I/O buffer, the access penalty for the video chips, the timer
  (period 1024 high-speed cycles, reload and enable registers), the interrupt controller (disable and pending registers,
  vectors, priority), the joypad port (SEL / CLR, the region and CD-sense bits), the VDC's registers, status flags, DMA and
  sprite attribute table, the VCE's control register and palette, the CD interface's register list, the backup RAM's lock and
  unlock, HuCard sizes and the 384 KB / Street Fighter II layouts, the bit-reversed TurboGrafx encoding.
- **sgxtech.txt** (Charles MacDonald, "SuperGrafx technical documentation", same source): the second VDC's address, the VPC's
  priority and window registers and their power-on values, the window counting origin, the priority modes, the
  store-immediate redirection, the 32 KB of work RAM.
- **Archaic Pixels PC Engine wiki** (archaicpixels.com, read through the Internet Archive): "HuC6280", "HuC6280 Instruction Set"
  (every opcode's bytes, cycles and flags, the T flag, block transfers, TAM / TMA, ST0-2, CSL / CSH, TST, SET, BSR, the
  decimal-mode extra cycle, the absence of the 6502's page-crossing and JMP indirect quirks), "HuC6270" (registers, BAT and
  pattern formats, sprite sizes and flips, the 16-per-line limit, collision and overflow flags, VRAM-VRAM and VRAM-SATB DMA,
  burst mode, the raster counter's origin), "HuC6260" (dot clocks, 262 / 263 lines, the palette format and the colour-burst
  bit).
- **"HuC6280 PSG" in the MagicKit hardware notes** (Paul Clifford; magicengine.com/mkit/doc_hard_psg.html, Internet Archive):
  the PSG's registers, waveform RAM and its write pointer, DDA mode, noise on channels 5 and 6, the LFO on channels 1 and 2,
  volume and balance steps.
- **PCE_Controller_Info** (the pce-devel project's README on GitHub): the two-button pad's nibbles, the multitap's port
  counter, the Avenue Pad 6's alternating scans, turbo switches.
- **"PC-Engine Documentation", page "Joypad, Timer and IRQ"** (pce_doc_20150827.zip in the emu-docs collection on GitHub,
  nakardo/emu-docs, docs/PC Engine; read 2026-12-28): the timer's registers and "it generates the TIQ IRQ as soon as it
  reaches 0, and reloads the register immediately", the interrupt mask and status registers.
- **pce.nesdev.org "Timing"** (the PC Engine wiki at nesdev): master clock, line length, CPU divisors, VDC display timing.
- **The 65C02 decimal mode** (Bruce Clark, "Decimal Mode" tutorial, 6502.org): the 65C02's decimal ADC / SBC results and flags.
- **RetroAchievements documentation** (docs.retroachievements.org, "Game Identification"; the rcheevos library's public
  README): the PC Engine console ids (8, 76), the HuCard hash rule (the 512-byte header skipped), the memory map layout.

## Tests used

- **SingleStepTests 65x02** (the Rockwell 65C02 set, testroms/atari/singlestep): register and memory results for the opcodes the
  HuC6280 shares with the 65C02.
- Hand-made cases for the HuC6280's own instructions written from the instruction set documentation (tools/NesTest/PceTest.cs).

## Behaviour inferred from games run as black boxes

Seven details the documents leave open were settled by what games need, seen in the compat sweep's pictures and in the CPU's
registers when a game stopped (BeamRacer's own state dumps, `NesTest pcetest --film`), never by reading game code beyond the
instruction at the stop:

- CLI and PLP take effect for interrupts one instruction late (as on the 6502 family): interrupt handlers that start with
  "push, CLI, read the VDC status" otherwise re-enter forever.
- The raster compare matches the lines of the display and the first line after it, that one a moment after the vertical
  blank interrupt rather than with it; it does not match further down the blank. Games set RCR past the display to keep it
  quiet, and their handlers treat a status with RR set as a raster line. When the display runs past the VCE's sync (a large
  VDS with 240 lines), the sync ends it with the vertical blank and the count the next line would have does not match:
  Snatcher's opening wipe moves RCR down to 12Ah, one past the frame's last line, and its handler, given RR and VD together,
  takes only the raster and never sees a vertical blank, so it waited for ever (`pcetest --part units` checks both sides).
- A 384 KB card answers as three 128 KB parts: the first 256 KB at banks 00h-1Fh, the last 128 KB at 20h-3Fh, 40h-4Fh and
  60h-6Fh, the middle 128 KB again at 50h-5Fh and 70h-7Fh (games bank 00h-1Fh and 40h-4Fh, a few one bank past either).
  Not settled: Dungeon Explorer's freeze, once blamed on the layout, was its vertical blank poll (below), and with that fixed
  the documented two-chip layout (the 256 KB chip at 00h-3Fh, the 128 KB chip at 40h-7Fh) gives the same final pictures for
  all 67 384 KB cards of the set after 60 s, and the same Dungeon Explorer pictures over 60 s (2026-12-28), so no game seen
  tells the two apart; the inferred layout is kept.
- A VDC status read that falls after the end of the display in the instruction that runs across it (the CPU steps an
  instruction at a time and the line's events come between instructions) sees the new flags, and as any status read does,
  acknowledges them before the interrupt can be taken. Dungeon Explorer, Busou Keiji - Cyber Cross and Lode Runner - Lost
  Labyrinth wait for the vertical blank with "LDA / BIT 0000h, AND #20h, BEQ" while its interrupt is on; taken first, the
  interrupt's handler reads the status every frame and the loop never ended. The read's moment is counted from the bus
  accesses the instruction made before it (2026-12-28, branch pce-fixes).
- A write to the interrupt disable register (1402h) that unmasks a pending request lets the next instruction run first, as
  CLI does: the request was polled before the write's cycle. After Burner II's timer handler runs with CLI and the timer
  masked, then unmasks it (still pending) with "STA 1402h" and acknowledges it with the next instruction, "STZ 1403h"; taken
  at once, the handler nested until the stack ran into data and the game ran into a BRK.
- The timer interrupts every reload + 1 counts, but passing zero its counter shows the wrap (7Fh) for a moment before the
  reload: Battle Royale starts the timer with reload 0 and waits for a count that is not 0; with the counter at 0 for ever it
  showed one colour for good. Games use reload 0 for their sample players (72 of the 297 HuCards write the PSG's D/A once per
  timer interrupt at reload 0, `pcetest --timer-census`), so reload 0 is the fastest rate, not 128 counts. How long 7Fh
  shows is not known (unverified); BeamRacer shows it to a read late in the instruction that runs across the count.
- The SuperGrafx VPC's priority settings 01b and 10b are the other way round from sgxtech.txt's text: 01b puts VDC 2's
  sprites over VDC 1's background (behind VDC 1's sprites), 10b puts VDC 1's sprites behind VDC 2's background. 1941 Counter
  Attack runs in 01b throughout with its player plane, score and status bar as VDC 1 sprites over VDC 2's sea; with the
  documented order they vanished, and Daimakaimura's time and score display and Granzort's hero came back with the swap.
- Two HuCards stop on the first boot in which they write to the backup RAM, and run on the next (2026-12-31, not fixed).
  Champions Forever Boxing tests page F7h for RAM at frame 202 (the 1807h unlock, AAh / 55h written and read back); on an
  empty RAM it formats it ("HUBM", end 8800h, first free 8010h) and its title fade then reads a palette list through the
  pointer at 206Fh, still 0, so the screen stays black; on a formatted one it goes on to its next picture at frame 250.
  Maniac Pro Wres - Asu e no Tatakai formats an empty RAM itself, adds its file and runs; on a formatted, empty one it adds the
  file and stops in a loop at frame 9 with the screen black; with its file there it runs. Mesen 2, run black-box with each
  backup RAM content as its save file, does the same for both games, so no starting content suits both (tried: all zeros;
  the empty file list; each game's own file). What a console does after such a write is not known (unverified); BeamRacer
  keeps the backup RAM empty until a battery file is loaded.

## What was not used

No HuCard or CD game was disassembled to learn hardware behaviour; games were run as black boxes in the compatibility sweep
(tools/NesTest compat), whose pictures were looked at. No NEC or Hudson logo or wordmark appears in BeamRacer's art; the
controller drawing is an original simplified shape.

## Errata

Where games showed a public document wrong or incomplete, the finding, its evidence and the proposed correction are in
`docs/site/errata.md` ("SuperGrafx: VPC priority settings 01b and 10b are swapped", "PC Engine: details the documents leave open"). Nothing was sent to the documents' maintainers.

## The PC Engine Mouse (`Pce.Input.cs`)

Written from the pce-devel "PCE_Controller_Info" notes: four scans after CLR, the high and low nibbles of Delta X and Delta Y
with SEL high, the buttons with SEL low. The sign (left and up positive) is not settled there and unverified on a game.
