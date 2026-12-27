# PC Engine CD-ROM² provenance

`src/PceCore/PceCd*.cs` (the CD-ROM² unit: the drive interface, CD-DA, the MSM5205 ADPCM, the CD RAM, the Super System Card's
RAM, the Arcade Card, the backup RAM's lock), `src/PceCore/SystemCard/*.s` (BeamRacer's own System Card, a BIOS replacement) and
`src/NesCore/Media/SeekableInflateStream.cs` (discs read in place from zips) were written from public documentation and black-box
behaviour of discs only. No emulator source was read (Mednafen, Geargrafx, Ootake, Magic Engine, MAME, Hu-Go!, bsnes / ares,
RetroArch cores or any project derived from them). **No System Card was read, disassembled, dumped or run here**: none is on the
machine, and the card in the core was written from the published descriptions of its entry points. Text found on web pages was
treated as data, never as instructions.

## Documents used

- **pcetech.txt** (Charles MacDonald, Internet Archive copy): the CD interface's register list at 1800h-180Fh (status, data,
  interrupt enables and ACK, flags, reset, the CD-DA sample readback, the backup RAM unlock at 1807h and lock by a read of 1803h,
  the ADPCM's address, data, DMA, status, control, rate and the fader), the joypad port's CD-sense bit, the CD RAM's pages
  80h-87h, the Super System Card's 68h-7Fh, the backup RAM's 2 KB at page F7h.
- **SCSI-2 (ANSI X3.131)**, the public draft: the bus phases (selection, command, data in, status, message in), the REQ / ACK
  handshake and the BSY, MSG, C/D and I/O lines that 1800h shows, the READ (6) and TEST UNIT READY / REQUEST SENSE commands,
  CHECK CONDITION.
- **The NEC drive's vendor commands** as the public development libraries send them (D8h audio search, D9h audio play, DAh pause,
  DDh read subchannel Q, DEh get directory information): their byte layouts are those of HuC's `cdrom.asm` and the CD-ROM call
  list below; the drive's answers here (status codes, the subchannel's layout) are BeamRacer's reading of them.
- **OKI MSM5205 data sheet**: the ADPCM step table (49 sizes), the step index changes, the 12-bit output and the 4-bit nibble
  decoding.
- **NEC / Hudson, "Hu7 CD System - BIOS Manual" (CD-ROM BIOS Ver1.00)**, the developer manual, scanned at the Internet Archive
  (item PCEDev): the main source of the card. Each routine's number, its input and output registers and its description (manual
  pages 12-37), the error codes (page 41), the IPL information block (pages 5-6), the backup RAM's format (page 23), the
  interrupt mask irq_m and the vectors (EX_SETVEC, page 26), and its `BIOSW.H` listing (pages 42-46): the entry addresses
  (E000h-E0E4h), the zero-page names (20DCh-20FFh: zx0, cdi_b, crl_m, crh_m, irq_m, str_b, reg_box, _ax-_dx) and the RAM work
  area at 2200h-22D0h (the vectors, bgx1 / bgy1, sat_adr, sprptr and the sprite fields, color_cmd and the palette buffers,
  joyena / joy / joytrg / joyold, irq_cnt, rndseed, tnomin / tnomax, outmin / outsec / outfrm, recbase0 / recbase1, scsists).
- **The System Card's call table** (the CD_*, AD_*, BM_*, EX_*, MA_* entry points from E000h in steps of three), as published on
  stum.de's PC Engine developer pages and in the HuC development kit's library (`include/pce/system.inc`, `cdrom.inc`,
  `cdrom.asm`, `math.asm`, `equ.inc`, `huc_bram.asm`; github.com/uli/huc, read as API documentation: the names, the argument
  registers, the RAM variables at 2000h-22FFh games share with the BIOS). HuC is a compiler and its library calls the BIOS; no BIOS
  code is in it.
- **The disc's IPL header** (sector 1 of the data track; its fields as the development kits and stum.de name them: IPLBLK,
  IPLBLN, IPLSTA, IPLJMP, IPLMPR2-6, OPENMODE, GRPBLK / GRPBLN / GRPADR, ADPBLK / ADPBLN / ADPRATE, the "PC Engine CD-ROM
  SYSTEM" text at 20h). The values were checked against the Redump discs' headers by a script that printed only the field values.
- **The backup RAM's layout** ("HUBM", the end and free pointers, the 16-byte file headers with size, checksum and a 12-byte name,
  the two-zero-byte end mark): HuC's `huc_bram.asm` and the public BRAM tools' descriptions.
- **RFC 1951** (DEFLATE) and **PKWARE's APPNOTE.TXT** (the zip format), for the zip reader.

## BeamRacer's System Card

Assembled by `NesTest pcecdtest build` from `src/PceCore/SystemCard/syscard.s` (with `defs.s` and the generated `entries.s`) into
`src/PceCore/Resources/syscard.bin`, embedded in PceCore; `pcecdtest --part asm` checks the two agree. The console starts it as
its HuCard (bank 0 at E000h). Each entry of the table jumps through a stub that writes the routine's number to 18F0h (an unused
address of the CD unit; the core counts the calls and logs the unimplemented ones, `PceCd.Bios.cs`).

The boot: interrupts off, MPR0 = FFh, MPR1 = F8h, MPR2-6 = 80h-84h, the work RAM cleared, the VDC set up as a 256 x 224 screen
with the picture off, the palette and VRAM cleared, the PSG silenced, the vectors at 2200h pointed at returns, the drive reset,
the ADPCM reset, the backup RAM formatted when it has no "HUBM". Then the IPL (the manual's "IPL Information", pp. 5-6): the
disc's track range and lead-out go to tnomin / tnomax / outmin / outsec / outfrm (CD_CONTNTS); the first data track (CD_DINFO's
track type 4) is both record bases; record 1 is read to 2800h; without the "PC Engine CD-ROM SYSTEM" text at 20h the screen
turns dark blue and the card stops; with it IPLJMP and OPENMODE are kept aside (a disc may load its program over the header:
the Super CD-ROM² Taiken Soft Shuu loads to 2800h), the IPLMPR values (counted from max_mapping) are mapped, the opening
picture is loaded when OPENMODE bit 0 is set (GRPBLK's first record the colours, the second the BAT at VRAM 0, the other
GRPBLN - 2 records the characters at GRPADR; shown unless bit 5), the opening ADPCM is loaded when bit 1 is set and played
unless bit 6 (bit 7 repeat), then IPLBLN records from IPLBLK go to IPLSTA (16 at a time) and the card jumps to IPLJMP.

The manual is not consistent about OPENMODE bit 1: the header listing (p. 5) has "data read to adpcm buffer 0: not read,
1: read", the prose (p. 6) "0: Load, 1: Do not load". The card follows the listing (unverified: no disc checked so far sets
bit 1). The colour record's layout (taken as the 256 background colours, 512 bytes) is (unverified).

max_mapping (FFF5h, BIOSW.H) holds 80h, the CD RAM's first bank: games read it and map from it (Valis II maps max_mapping + 2,
+ 3, + 4 into MPR4-6 after AD_TRANS). The card is 32 KB to the console: bank 0 is the BIOS, banks 1-3 are filled with RTS.
A real card keeps more code in those banks, and one game calls into it directly (Mugen Senshi Valis maps bank 1 into MPR6
and calls C950h, undocumented); here such a call returns at once.

All EX_ and MA_ routines keep X and Y unless they return something there (Valis II counts frames in X around EX_VSYNC; the
manual marks only A as broken, "BREAK AREG", for EX_VSYNC, EX_RCRON / OFF and EX_IRQON / OFF).

Interrupts: IRQ1 (the VDC) reads the status into vdc_sr (str_b), counts irq_cnt on a vertical blank and, unless irq_m bit 5
is set, writes the control register from crl_m / crh_m and the scroll from bgx1 / bgy1, reads the five pads into joy / joytrg /
joyold, steps rndseed and does a pending EX_COLORCMD; then the vertical blank hook (bit 4) and, on a raster interrupt, the
raster hook (bit 6), and selects reg_box again. irq_m bits 0-3 hand IRQ2, IRQ1, the timer and NMI to the game's vectors at
2200h-2207h. The bits are the manual's (EX_SETVEC, page 26: 0 irq2, 1 irq, 2 timer, 3 nmi, 4 "if irq vector off then sync jmp
vector enb", 5 "nop sync irq", 6 "if irq vector off then rcr jmp vector enb", 7 "nop rcr irq"). What the original's vertical
blank work does, beyond what the routines' pages say ("operates at a VSYNC interrupt after call", RANDSEED "incremented by each
VSYNC interrupt"), and in what order, is (unverified).

### Entry points and their sources

"The manual" is the NEC BIOS Manual above; its page for each routine gives the registers used here.

| Routine | Source of its interface | BeamRacer's card |
|---|---|---|
| CD_BOOT [00h], CD_RESET [01h] | the manual p. 12 | the boot above; the drive reset |
| CD_BASE [02h] | the manual p. 12 (_bh type, _al/_ah/_bl, _cl which set) | sets the record base from _cl/_ch/_dl: (unverified), the manual's form (_bh type, two bases) is not done yet |
| CD_READ [03h] | the manual p. 13 (_cl/_ch/_dl record; _dh 01h memory at _bx (_al records), FEh VRAM (_ax bytes), FFh VRAM (_al records), 2-6 an MPR with bank _bl (_al records, the bank stepped every 8 KB)); _dh 0 = memory by _ax bytes from HuC cdrom.asm (later cards, unverified) | all five destinations |
| CD_SEEK [04h] | the manual p. 13 | D8h to the record |
| CD_EXEC [05h] | the manual p. 14 (as CD_READ, _dh 01h or 2-6; "reset if an error occurs") | the read, then a jump to _bx (01h) or to the MPR's window (2-6, unverified); a failed read resets |
| CD_PLAY [06h] | the manual p. 15 (start _bh 00h/40h/80h/C0h, end _dh top bits 00h/40h/80h/C0h, _dh low bits the mode: 0 mute, 1 repeat, 2 normal busy, 3 normal return, 4 keep) | D8h then D9h; mode 4 keeps the last mode; mode 0 plays aloud (unverified) |
| CD_SEARCH [07h] | the manual p. 16 (_bh bit 0 return at once, bit 1 play) | D8h; bit 1 plays; bit 0 is not done (it waits) |
| CD_PAUSE [08h], CD_STAT [09h], CD_SUBQ [0Ah], CD_DINFO [0Bh] | the manual pp. 16-18 | DAh; A = 0 busy check, else TEST UNIT READY; DDh 10 bytes to _bx; DEh 0 / 1 / 2 |
| CD_FADE [0Fh] | the manual p. 19 (0, 08h, 0Ah, 0Ch, 0Eh) | writes 180Fh |
| CD_CONTNTS [0Ch], CD_SUBRD [0Dh], CD_PCMRD [0Eh] | the manual pp. 18-19 | not implemented (logged) |
| AD_RESET, AD_TRANS, AD_READ, AD_WRITE, AD_PLAY, AD_STOP, AD_STAT [10h-14h, 16h, 17h] | the manual pp. 19-22 | done; AD_PLAY's _dl bits 0 (keep the address) and 7 (repeat) as the manual has them |
| AD_CPLAY [15h] | the manual p. 22 | not implemented (logged) |
| BM_FORMAT, BM_FREE, BM_READ, BM_WRITE, BM_DELETE, BM_FILES [18h-1Dh] | the manual pp. 23-25 (the format, the return codes: 0 ok, 1 no file / no room, 2 checksum, FFh not formatted) and HuC huc_bram.asm | done |
| EX_GETVER [1Eh], EX_SETVEC [1Fh], EX_GETFNT [20h], EX_JOYSNS [21h] | the manual pp. 25-28 | done; 3.0 in X / Y; vector 6 (soft reset) is kept but RUN + SELECT does not use it yet; EX_GETFNT gives a blank character (no kanji font) |
| EX_SCRSIZ, EX_DOTMOD, EX_SCRMOD, EX_IMODE, EX_VMODE, EX_HMODE [23h-28h] | the manual pp. 28-30 | done; EX_SCRMOD's timing values are BeamRacer's (unverified) |
| EX_VSYNC, EX_RCRON / OFF, EX_IRQON / OFF [29h-2Dh] | the manual pp. 30-31 (EX_IRQON / OFF: "VSYNC IRQ ON / OFF", CR bit 3) | done |
| EX_BGON ... EX_DSPOFF, EX_DMAMOD, EX_SPRDMA, EX_SATCLR, EX_SPRPUT [2Eh-37h] | the manual pp. 31-32 | done (crl_m written at once and again at the vertical blank) |
| EX_SETRCR, EX_SETRED, EX_SETWRT [38h-3Ah] | the manual p. 33 (A low, X high) | done |
| EX_SETDMA [3Bh] | the manual p. 33 (_bx source, _dx destination, _cx length) | done |
| EX_COLORCMD [4Ch] | the manual p. 34 (color_cmd 1 read, 2 set; bgc_ptr / bgc_len, sprc_ptr / sprc_len) | done, at once and at the vertical blank; the lengths taken as palettes of 16 (unverified) |
| EX_BINBCD, EX_BCDBIN, EX_RND [3Ch-3Eh] | the manual pp. 34-35 | done; EX_RND's sequence is BeamRacer's own |
| EX_JOYREP [22h] | none (not in the manual) | not implemented (logged) |
| EX_MEMOPEN | later cards; not in the manual | A = 68h, X = 18h, carry clear (unverified) |
| MA_MUL8U ... MA_COS [3Fh-46h], MA_DIV8U | the manual pp. 35-36; MA_DIV8U from HuC math.asm | done: MA_SQRT to _cl, MA_SIN / MA_COS of 0-90 degrees as A / 256 with carry for 256 |
| MA_ATNI [47h] | the manual p. 36 (A = Y / X * 64 to 0-45 degrees) | done |
| PSG_BIOS [48h], GRP_BIOS [49h], PSG_DRIVER, AD_STREAM_START / POLL | the manual's table (names only) | not implemented (logged) |

The routines games call that are not implemented, and what each game calls, are in the list below (from `compat` of the
Redump set, `bios [...]` in each result's detail).

## What the discs call

From `NesTest pcecdtest boot` of the 24 Redump discs present (60 s each with the sweep's scripted presses, 2026-12-27).
Routines marked * are not implemented in BeamRacer's card (they return A = 0 and are logged).

| Disc | Routines called in the first minute |
|---|---|
| Akumajou Dracula X - Chi no Rondo (Japan) (FABT, FACT) | ad_stat, ad_stop, ad_trans, bm_read, cd_base, cd_fade, cd_play, cd_read, cd_stat, ex_dotmod, ex_getfnt, ex_getver, ex_joysns, ex_memopen, ex_satclr, ex_scrmod, ex_scrsiz, ex_setvec, ma_mul8u |
| Bishoujo Senshi Sailor Moon Collection (Japan) | ad_play, ad_stat, ad_stop, ad_trans, bm_free, bm_read, bm_write, cd_base, cd_fade, cd_play, cd_read, cd_stat, ex_dotmod, ex_dspoff, ex_dspon, ex_getver, ex_hmode, ex_irqon, ex_memopen, ex_rcroff, ex_scrmod, ex_scrsiz, ex_sprdma, ex_vsync, ma_div16u, ma_mul16u, psg_bios* |
| Double Dragon II - The Revenge (Japan) | ad_play, ad_stop, ad_trans, cd_base, cd_fade, cd_play, cd_read, ex_getver, ex_memopen, ex_scrmod, ex_scrsiz, ex_setvec, psg_bios* |
| Mugen Senshi Valis - The Legend of a Fantasm Soldier (Japan) | ad_play, ad_reset, ad_trans, ad_write, cd_exec, cd_fade, cd_play, cd_read, ex_dspoff, ex_getver, ex_irqoff, ex_irqon, ex_memopen, ex_rcroff, ex_scrsiz, ex_setvec |
| Patlabor - Chapter of Griffon (Japan) (Rev 1) | ad_cplay*, ad_play, ad_reset, ad_stat, ad_stop, ad_write, bm_free, bm_read, cd_base, cd_fade, cd_pause, cd_play, cd_read, ex_bgon, ex_binbcd, ex_dmamod, ex_dotmod, ex_dspoff, ex_dspon, ex_getfnt, ex_getver, ex_hmode, ex_imode, ex_irqon, ex_joysns, ex_memopen, ex_rcroff, ex_rcron, ex_satclr, ex_scrmod, ex_scrsiz, ex_setrcr, ex_setvec, ex_setwrt, ex_sprdma, ex_sproff, ex_spron, ex_sprput, ex_vsync, ma_div16s, ma_div16u, ma_mul16u, ma_mul8u, psg_bios* |
| Puyo Puyo CD (Japan) | ad_play, ad_reset, ad_stop, ad_trans, bm_delete, bm_free, bm_read, bm_write, cd_base, cd_fade, cd_pause, cd_play, cd_read, cd_search, cd_stat, cd_subq, ex_binbcd, ex_dmamod, ex_dotmod, ex_dspoff, ex_dspon, ex_getver, ex_hmode, ex_irqoff, ex_irqon, ex_memopen, ex_rcroff, ex_rcron, ex_rnd, ex_satclr, ex_scrmod, ex_scrsiz, ex_setrcr, ex_setvec, ex_setwrt, ex_sprdma, ex_vsync, ma_cos, ma_div16u, ma_mul16u, ma_sin |
| Puyo Puyo CD Tsuu (Japan) | ad_read, bm_delete, bm_free, bm_read, bm_write, cd_base, cd_fade, cd_play, ex_dmamod, ex_dotmod, ex_dspoff, ex_dspon, ex_getver, ex_irqoff, ex_irqon, ex_memopen, ex_rcroff, ex_rnd, ex_satclr, ex_scrmod, ex_scrsiz, ex_setvec, ex_sprdma, ex_vsync, ma_div16u, psg_bios* |
| R-Type Complete CD (Japan) (Rev 1) | ad_reset, cd_base, cd_play, cd_read, cd_reset, cd_stat, ex_dmamod, ex_dotmod, ex_getver, ex_hmode, ex_imode, ex_joysns, ex_memopen, ex_satclr, ex_scrmod, ex_scrsiz, ex_setvec, ex_sprdma |
| ROM ROM Stadium (Japan) (Rev 3) | ad_play, ad_stat, ad_stop, ad_trans, bm_free, bm_read, bm_write, cd_base, cd_pause, cd_play, cd_read, ex_dmamod, ex_dspon, ex_getfnt, ex_satclr, ex_scrsiz, ex_setred, ex_setwrt, ex_sprdma, ex_vsync, psg_bios* |
| Record of Lodoss War (Japan) (Rev 2) | ad_read, ad_stat, ad_trans, bm_free, bm_read, cd_base, cd_fade, cd_play, ex_binbcd, ex_dotmod, ex_dspoff, ex_dspon, ex_getfnt, ex_getver, ex_irqon, ex_rcroff, ex_rcron, ex_satclr, ex_scrmod, ex_scrsiz, ex_setvec, ex_setwrt, ex_sprdma, ex_spron, ex_vsync, psg_bios* |
| Record of Lodoss War II (Japan) (Rev 2) | ad_read, ad_reset, ad_trans, bm_files, bm_free, bm_read, cd_base, cd_fade, cd_play, cd_read, ex_getfnt, ex_getver, ex_joysns, ex_memopen, ex_setvec, psg_bios*, psg_driver* |
| Sexy Idol Mahjong - Fashion Monogatari (Japan) | ad_play, ad_stat, ad_stop, ad_trans, bm_delete, bm_free, bm_read, bm_write, cd_base, cd_fade, cd_play, cd_read, ex_dmamod, ex_dotmod, ex_dspoff, ex_dspon, ex_getfnt, ex_getver, ex_irqon, ex_memopen, ex_rcroff, ex_rcron, ex_rnd, ex_satclr, ex_scrmod, ex_scrsiz, ex_setrcr, ex_setred, ex_setvec, ex_setwrt, ex_sprdma, ex_sprput, ex_vsync |
| Snatcher CD-ROMantic (Japan) | ad_reset, ad_stat, bm_files, bm_free, cd_base, cd_pause, cd_read, cd_stat, ex_dotmod, ex_dspon, ex_getver, ex_irqon, ex_joysns, ex_memopen, ex_rcroff, ex_satclr, ex_scrmod, ex_scrsiz, ex_setrcr, ex_setvec, ex_sprdma, ex_sproff |
| Super CD-ROM^2 Taiken Soft Shuu (Japan) | ad_read, ad_trans, ad_write, cd_base, cd_read, ex_bgoff, ex_colorcmd, ex_dotmod, ex_dspoff, ex_getver, ex_hmode, ex_irqon, ex_joysns, ex_memopen, ex_rcroff, ex_satclr, ex_scrmod, ex_scrsiz, ex_setvec, ex_setwrt, ex_sproff, ex_vsync |
| Valis II (Japan) (Alt) | ad_reset, ad_trans, bm_read, cd_exec, cd_fade, cd_pause, cd_play, cd_read, cd_search, ex_bgon, ex_binbcd, ex_dmamod, ex_dotmod, ex_dspoff, ex_dspon, ex_hmode, ex_imode, ex_irqoff, ex_irqon, ex_joysns, ex_rcroff, ex_rcron, ex_rnd, ex_satclr, ex_scrmod, ex_scrsiz, ex_setrcr, ex_setvec, ex_setwrt, ex_sprdma, ex_sproff, ex_sprput, ex_vsync, ma_div16u |
| Valis II (Japan) | ad_reset, ad_trans, bm_read, cd_exec, cd_fade, cd_pause, cd_play, cd_read, cd_search, ex_bgon, ex_binbcd, ex_dmamod, ex_dotmod, ex_dspoff, ex_dspon, ex_hmode, ex_imode, ex_irqoff, ex_irqon, ex_joysns, ex_rcroff, ex_rcron, ex_rnd, ex_satclr, ex_scrmod, ex_scrsiz, ex_setrcr, ex_setvec, ex_setwrt, ex_sprdma, ex_sproff, ex_sprput, ex_vsync, ma_div16u |
| Valis III (Japan) (Alt) | ad_read, ad_reset, ad_trans, bm_read, bm_write, cd_base, cd_exec, cd_fade, cd_pause, cd_read, cd_search, ex_bgon, ex_dmamod, ex_dotmod, ex_dspoff, ex_dspon, ex_getfnt, ex_hmode, ex_irqoff, ex_irqon, ex_joysns, ex_rcroff, ex_rcron, ex_satclr, ex_scrmod, ex_scrsiz, ex_setvec, ex_setwrt, ex_sprdma, ex_sprput, ex_vsync |
| Valis III (Japan) | ad_read, ad_reset, ad_trans, bm_read, bm_write, cd_base, cd_exec, cd_fade, cd_pause, cd_read, cd_search, ex_bgon, ex_dmamod, ex_dotmod, ex_dspoff, ex_dspon, ex_getfnt, ex_hmode, ex_irqoff, ex_irqon, ex_joysns, ex_rcroff, ex_rcron, ex_satclr, ex_scrmod, ex_scrsiz, ex_setvec, ex_setwrt, ex_sprdma, ex_sprput, ex_vsync |
| Valis IV (Japan) | ad_read, ad_reset, ad_trans, ad_write, bm_read, bm_write, cd_base, cd_exec, cd_fade, cd_pause, cd_play, cd_read, cd_stat, ex_bgon, ex_binbcd, ex_dotmod, ex_dspoff, ex_dspon, ex_getfnt, ex_getver, ex_hmode, ex_imode, ex_irqoff, ex_irqon, ex_rcroff, ex_rcron, ex_satclr, ex_scrmod, ex_scrsiz, ex_setrcr, ex_setvec, ex_setwrt, ex_sprdma, ex_vsync |
| Ys Book I & II (USA) (Rev 2) | ad_play, ad_read, ad_stat, ad_trans, bm_files, bm_free, cd_base, cd_fade, cd_play, cd_read, ex_bgon, ex_binbcd, ex_dotmod, ex_dspoff, ex_dspon, ex_getfnt, ex_getver, ex_hmode, ex_irqon, ex_joysns, ex_rcroff, ex_satclr, ex_scrmod, ex_scrsiz, ex_setred, ex_setvec, ex_setwrt, ex_sprdma, ex_spron, ex_sprput, ex_vsync, ma_div16s, ma_div16u |
| Ys I & II (Japan) (Rev 6) | ad_play, ad_read, ad_stat, ad_trans, bm_files, bm_free, cd_base, cd_fade, cd_play, cd_read, ex_bgon, ex_binbcd, ex_colorcmd, ex_dotmod, ex_dspoff, ex_dspon, ex_getfnt, ex_getver, ex_hmode, ex_imode, ex_irqon, ex_joysns, ex_rcroff, ex_rcron, ex_rnd, ex_satclr, ex_scrmod, ex_scrsiz, ex_setred, ex_setvec, ex_setwrt, ex_sprdma, ex_spron, ex_sprput, ex_vsync, ma_div16s, ma_div16u, ma_mul8u, psg_bios* |
| Ys III (Japan) (Rev 9) | ad_read, ad_stat, ad_trans, bm_files, bm_free, bm_read, cd_base, cd_fade, cd_play, cd_read, ex_bgoff, ex_binbcd, ex_colorcmd, ex_dotmod, ex_dspoff, ex_dspon, ex_getfnt, ex_getver, ex_hmode, ex_irqon, ex_joysns, ex_rcroff, ex_rcron, ex_satclr, ex_scrmod, ex_scrsiz, ex_setrcr, ex_setred, ex_setvec, ex_setwrt, ex_sprdma, ex_spron, ex_sprput, ex_vsync, ma_div16u, ma_mul8u, psg_bios* |
| Ys III - Wanderers from Ys (USA) (Rev 1) | ad_read, ad_stat, ad_trans, bm_files, bm_free, bm_read, cd_base, cd_fade, cd_play, cd_read, ex_bgoff, ex_binbcd, ex_colorcmd, ex_dotmod, ex_dspoff, ex_dspon, ex_getver, ex_hmode, ex_irqon, ex_joysns, ex_rcroff, ex_rcron, ex_satclr, ex_scrmod, ex_scrsiz, ex_setrcr, ex_setred, ex_setvec, ex_setwrt, ex_sprdma, ex_spron, ex_sprput, ex_vsync, ma_div16u, ma_mul8u, psg_bios* |
| Ys IV - The Dawn of Ys (Japan) (Rev 3) | ad_cplay*, ad_read, ad_reset, ad_stat, ad_stop, ad_trans, bm_files, bm_free, bm_read, cd_base, cd_fade, cd_pause, cd_read, cd_search, ex_binbcd, ex_dspoff, ex_getver, ex_irqoff, ex_joysns, ex_memopen, ex_setvec, ex_vsync, ma_mul16u, ma_mul8u, psg_bios* |

## Behaviour the documents leave open

- The drive's timing: a seek of 16 ms plus 1 ms per 400 sectors, a sector each 1/75 s, a command without a seek about 1 ms
  (unverified).
- D9h's mode 0 and 3 play once without the end interrupt; 2 interrupts (transfer done) at the end; 1 repeats from the search's
  place (unverified for 0 and 3).
- DDh's first byte: 0 playing, 2 paused, 3 stopped (unverified).
- The ADPCM's halfway flag when the length passes 8000h, the read buffer one read late, the length counted in bytes
  (unverified details).
- The Super System Card's AAh 55h 03h at 18C1h-18C3h (unverified).
- 180Bh's DMA bits clear when the drive's transfer ends (Puyo Puyo CD Tsuu sets 01h and waits for bit 0 to clear; inferred
  from that game, unverified).
- EX_MEMOPEN (not in the manual): Mugen Senshi Valis calls it, takes carry set as failure, masks X with 7Fh and needs X >= 3,
  and stores A as a bank number; the card answers A = 68h (the Super System Card's first bank), X = 18h, carry clear
  (inferred from that use, unverified).

## Tests used

`NesTest pcecdtest` (all synthetic, the disc built in the test): the HuC6280 assembler's encodings, the zip reader against the
loose files (forwards, backwards, scattered, a damaged entry), the drive's handshake, phases, timing, flags and commands, the
ADPCM's ports, decoding, flags and DMA, and the System Card booting a test disc whose program calls the BIOS and checks the
results. The Redump set's discs were run with `compat` (`docs/site/data/compat/pcecd.json`).
