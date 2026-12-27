# FM Towns core and 80386 CPU: clean-room record

This file records how `src/X86Core` (the 80386 and 387) and `src/FmTownsCore` (the FM Towns) were written, every source used,
what was learned by running the user's own firmware as a black box, what is unverified, and what a BeamRacer replacement for
the FM Towns boot ROM must provide.

**Rule followed.** No emulator's source code was opened: not Tsugaru (whose executables sit in the test folder), MAME, UNZ,
DOSBox, Bochs, QEMU, 86Box or any other. One web-search result summary quoted comments from an emulator driver source file;
that text was discarded and nothing from it is used. Tsugaru was not run. The original ROMs and boot disks were used only as
black boxes: they run on the core, and what they do at the I/O ports was watched (port traces, the order of commands, the
replies they accept). The ROMs' code was not disassembled to copy routines; no ROM, disk or disc byte is in the repository.

## Sources

| Tag | Source | Used for |
|---|---|---|
| [I386] | Intel, *Intel386 DX Microprocessor Programmer's Reference Manual* (1990) and the *80386 Programmer's Reference Manual* (1986): instruction set pages, chapters on real mode, protected mode, paging, multitasking, exceptions, virtual-8086 mode, I/O permission; Appendix with the instruction clock counts | `src/X86Core`: decoding, every instruction, flags, segment and descriptor checks, gates, task switches, exceptions, paging and the TLB, V86, the per-instruction clocks |
| [I387] | Intel, *80387 Programmer's Reference Manual*: data types, registers, the tag word, exceptions and masking, instruction set | `Cpu386.Fpu.cs`, `Fpu387.cs` |
| [SST] | SingleStepTests 80386 (github.com/SingleStepTests/80386): README, the MOO format (github.com/dbalsom/moo), the real-mode test data | `NesTest x86test` (data fetched by `scripts/fetch-x86-testroms.sh`, never committed; the data is public domain) |
| [TDB] | *FM TOWNS Technical Databook* (千葉憲昭, ASCII), Part I, English translation by Joe Groff (gist.github.com/jckarter/de5e9fd383d69556fb10b93564628a83) | the machine: memory map, I/O ports, PIC / PIT / DMAC / RTC wiring, the system registers, the whole display chapter (modes, VRAM layouts, palette, sprites, CRTC registers and standard register sets, video output controller, FMR-50 compatibility), sound (volume, RF5C68 PCM, YM2612), CD-ROM registers, keyboard interface, pad, mouse, FDC |
| [WIKI] | FMTOWNS知識WIKI (wiki3.jp/fmtowns): IOMap and the per-register pages (iomap-XXXX), MemoryMap, PIC, PIT, CPU ID, CMOS RAM, IPL, real-mode BIOS list, Databook errata | register bit layouts, model differences, the IPL4 boot sector convention and entry registers, the errata (kanji ROM window, PIT modes, serial ROM, sprite page register, FDC side bit) |
| [DUR] | Durian Software, "How the FM TOWNS boots from CD-ROM" (duriansoftware.com/joe/how-the-fm-towns-boots-from-cd-rom) | boot device order, IPL4 loaded at B000:0000 and called at B000:0004 |
| [YS] | ysflight.in.coocan.jp/FM/towns/internalCDROM/e.html (a documentation page) | INT 93h CD-ROM BIOS function numbers only |
| [8259] | Intel 8259A datasheet | `Pic8259.cs` |
| [8253] | Intel 8253 / 8254 datasheet | `Pit8253.cs` |
| [71071] | NEC uPD71071 DMA controller datasheet | `Dmac71071.cs` |
| [58321] | OKI MSM58321 datasheet | `Rtc58321.cs` |
| [8877] | Fujitsu MB8877A (WD1793-compatible) FDC data; the WD179x command set | `Fdc8877.cs` |
| [RF5C68] | Ricoh RF5C68 register description (as in [TDB] 5.3 and the WIKI PCM pages) | `Rf5c68.cs` |
| [D88] | the .d88 / .d77 floppy image layout (a public format description: 2B0h header, 164 track offsets, 16-byte sector headers) | `FloppyDisk.cs` |
| [CUE] | the CloneCD .ccd control file (public format descriptions of its sections and keys) | `src/NesCore/Media/Cd/CloneCdSheet.cs` (the shared CD layer, which reads the cue sheets) |

The YM2612 is BeamRacer's own (`src/MdCore`, written clean-room for the Mega Drive: see [MDCORE.md](MDCORE.md)).

## Learned by running the original firmware (black box)

These are not in the public sources; they were found by running the user's ROMs (and the MS-DOS 6.2 boot disk) on the core and
watching which values they accept. Each is marked where it is used.

| Fact | How it was found | Where |
|---|---|---|
| A 1 MHz free-running counter at 0026h (word) and a 1 us wait port at 006Ch are polled by the boot ROMs of later sets | the boot ROM looped on 0026h until it counted | `Towns.Io.cs` |
| The FMR text VRAM (C8000h) and kanji VRAM (CA000h) windows are 4 KB each of sprite RAM (at 0 and 2000h): the boot ROM's text renderer reads them back from 81000000h / 81002000h | memory traces of the ROM drawing text | `Towns.cs` (MapC0, Read8 / Write8) |
| The FMR registers at CFF80h-CFFDFh are also reached as I/O ports FF80h-FFDFh | port traces of MS-DOS | `Towns.Io.cs` |
| The kanji ROM is laid out in lines of 32 glyphs: a JIS row's columns 21h-40h, 41h-60h, 61h-7Eh are three blocks, eight rows' blocks stored together | the font ROM rendered as an image | `Towns.Io.cs` (KanjiOffset) |
| Keyboard key codes of the main block (Esc 01h, digits 02h-0Bh, Tab 10h, Q row 11h-1Ch, Return 1Dh, A row 1Eh-29h, Z row 2Ah-34h, space 35h, keypad 36h-47h) | the key-to-character table MS-DOS 6.2 carries on its boot disk lists them in code order; typing VER at its prompt printed the version | `TownsKeyboard.cs` |
| CD-ROM: a seek with status (20h) answers 00h at once and **04h** when done (00h, 06h, 22h make the boot ROM repeat it); a read (22h / 62h) answers 00h, then 22h per sector ready and 06h when the range is read (the end MSF is inclusive); the table of contents (25h) is 00h then pairs of 16h / 17h packets (A0h first track, A1h last track, A2h lead-out, then each track: control 40h data / 00h audio, BCD number; MSF); the drive hands its statuses over one interrupt each | the boot ROM and a game's IPL issuing commands and the replies they took | `Towns.Cd.cs` |
| CD-ROM: 04C6h starts the transfer of **one** sector. A drive that went on transferring each new sector as it arrived sent it to the previous sector's DMA address, before the game's driver had set the channel up for it: the buffer stayed empty and the game ran an empty program (Image Fight's DOS started a .COM of zeros; Nova sat at its logo). With a start per sector every disc at hand that has an IPL got to its title screen | the games' CD drivers, watched with `NesTest fmtownsprobe` (`--dma` shows the channel at each 04C6h write; the sector had already gone before the write) | `Towns.Cd.cs` (CdSectorDone) |
| CD-ROM: after the program acknowledges an interrupt (04C0h bit 7) and while it reads that status packet, the drive does not raise the interrupt again for the same packet; only a second packet queued behind it does. Raising it again left an interrupt with no status, and the games' drivers wait in their handler for the status that never comes (Wrestle Angels Special, Secre, after their first long read) | the interrupt handler's port accesses (`--irqs`) | `Towns.Cd.cs` (CdTick) |
| CD-ROM: command 80h with parameter 08h 01h before a read and 08h 00h after it answers one status (00h); what it sets is not known. The game that seemed to wait for a second status after it was waiting on the empty buffer above | injecting a second status of every first-byte value (`--inject`) got no game further | `Towns.Cd.cs` |
| A CD game's user disk can be a boot disk: Wrestle Angels Special's has an IPL4 sector and starts the game from the floppy and the CD; without it the game stays on its first picture | the boot sweep | `FmTowns.cs` (Load puts the disk in drive A) |
| Keyboard: the cursor keys send the FMR control codes at MS-DOS 6.2's prompt (right 1Ch, left 1Dh, up 1Eh, down 1Fh, shown as ^¥ ^] ^^ ^_), Home (4Eh) 0Bh; PF1 (5Dh) and PF3 (5Fh) act as DOS's F1 and F3 template keys; CAPS (55h) shows 英大, カタカナ (5Ah) shows カナ and 56h returns to 英 | typing at the prompt of the user's MS-DOS 6.2 boot disk | `TownsKeyboard.cs` |

## Unverified

- The CD-ROM commands the games were not seen to rely on: the meaning of 80h's parameters, sub-channel Q replies, play / pause
  / stop replies, the status bytes of errors.
- Keyboard codes not checked at a prompt (Ins, Del, PF2 and PF4-PF12, 実行 / 取消, 漢字, 変換 / 無変換, the label of 56h):
  from the FMR-series layout.
- The VRAM interleave of the two-layer view and the 15-bit colour bit order (GGGGGRRRRRBBBBB): from [TDB]'s text, the
  diagrams are not translated; the boot logos and MS-DOS's text look right.
- The PCM output rate and the YM2612 clock on the Towns (8 MHz / 144 and 8 MHz / 384 assumed).
- uPD71071 count semantics (N + 1 transfers per count assumed, as the datasheet's convention).
- The model ID (0101h, Model 1 / 2) while the user's ROM sets come from later models (they boot with it).

## What a replacement boot ROM must provide

BeamRacer has no boot ROM of its own for the FM Towns yet: `TownsFirmwareChoice.BuiltIn` refuses to start with a message, and
the platform is marked partial. A replacement (a 256 KB image mapped at FFFC0000h, its last 32 KB also at F8000h while 0480h
bit 1 is clear) must do what the games and the OSes rely on:

1. **Reset entry** at FFFFFFF0h: initialise the PICs (master vector 40h, slave 48h, cascade on IR7), the PITs, the DMAC, the
   CRTC and video output controller to a standard mode (640 x 400 or 640 x 480, register sets in [TDB] table I-4-23), the
   palette, the FMR text screen (C8000h / CA000h in sprite RAM), the sound chips muted, CMOS defaults when the CMOS is blank.
2. **Memory size** in the CMOS and the AX bitmap of 64 KB blocks below 1 MB present.
3. **Boot device probe** in the documented order (floppy drives, internal CD-ROM, IC card, SCSI; CMOS 3180h-3184h may force a
   device): read the first sector(s) of the device, check "IPL4" at offset 0, load to B000:0000 and `call far B000:0004` with
   BL = device type (1 SCSI, 2 floppy, 4 IC card, 8 CD-ROM), BH = unit, AX = memory bitmap; on `retf`, try the next device.
4. **The ROM disk service** at `call far FFFB:0014` (INT 93h-style read / seek / status for floppy, SCSI and CD) that IPLs use
   before the OS has a BIOS, and the **real-mode BIOS interrupts** the FMR-compatible software calls: 8Eh, 90h keyboard, 91h
   console, 92h graphics, 93h disk and CD-ROM, 94h printer, 96h-98h clock and timer, 99h mouse, 9Bh RS-232C, 9Eh buzzer, AEh,
   AFh, FDh soft timer ([WIKI] real-mode BIOS list). Towns OS replaces most of them with its own TBIOS once loaded.
5. **The kanji / ANK fonts** are a separate ROM (fmt_fnt.rom); a replacement needs its own glyphs (public-domain JIS fonts
   exist) at the same layout, or the OS ROM's MS-DOS (fmt_dos.rom) cannot draw text.
6. **The OS ROM** (fmt_dos.rom: ROM-resident MS-DOS) is copyrighted software that games booting from CD do not all need; a
   replacement set would boot CD and floppy software only.

## Tests

`NesTest x86test` (SingleStepTests 80386 real mode), `NesTest fmtownstest` (chips, images, the CD drive's per-sector
transfer start and its interrupt handshake, input; with `--roms` the boot of a floppy the test writes itself), `NesTest
coretest` (with `FMTOWNS_ROMS`: determinism, rewind, run-ahead, netplay, movies), `NesTest fmtownssweep` (boots every disc of a
folder for 60 s; no picture is written, the user's set holds adult titles). `NesTest fmtownsprobe` is the investigation tool:
it logs every CD command, every status byte the program reads, the DMA channel at each transfer start, interrupts and port
accesses with the CPU's position, faults, and can inject statuses or force 04C0h bits to try what a program waits for. Nothing
a game or ROM holds is printed (an undefined-opcode fault names its opcode bytes, as a CPU's own report would).

These gaps are also recorded in [errata.md](../site/errata.md) (FM Towns).
