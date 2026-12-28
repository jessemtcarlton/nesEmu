; BeamRacer's System Card: names of the hardware and of the RAM the BIOS shares with games.
; The zero-page argument registers, the copies of the VDC registers and the RAM variables at 2200h are the addresses the
; public development libraries name for the System Card (HuC's equ.inc and system.inc; docs/cleanroom/PCECD.md). The
; variables at 2280h-22FFh are this BIOS's own.

; ---- I/O page (MPR0 = FFh)
vdc_ctrl    = $0000             ; VDC register select / status
vdc_lo      = $0002
vdc_hi      = $0003
vce_ctrl    = $0400
vce_addr_lo = $0402
vce_addr_hi = $0403
vce_data_lo = $0404
vce_data_hi = $0405
psg_ch      = $0800
psg_main    = $0801
psg_ctrl    = $0804
timer_ctrl  = $0C01
joyport     = $1000
irq_disable = $1402
irq_status  = $1403
io_cdstat   = $1800             ; BSY REQ MSG C/D I/O in bits 7-3; a write selects the drive
io_cddata   = $1801
io_cdctrl   = $1802             ; bit 7 ACK; bits 2-6 interrupt enables
io_cdirq    = $1803             ; interrupt flags; a read locks the backup RAM
io_cdreset  = $1804
bram_unlock = $1807
io_autoack  = $1808             ; read: the drive's byte, acknowledged; write: ADPCM address low
ad_addr_lo  = $1808
ad_addr_hi  = $1809
ad_data     = $180A
ad_dma      = $180B
ad_status   = $180C
ad_ctrl     = $180D
ad_rate     = $180E
fader       = $180F
trace_port  = $18F0             ; BeamRacer's: the routine about to run (ignored by the hardware)

; drive phases as 1800h AND F8h reads them
PH_COMMAND  = $D0               ; BSY REQ C/D
PH_DATAIN   = $C8               ; BSY REQ I/O
PH_STATUS   = $D8               ; BSY REQ C/D I/O
PH_MESSAGE  = $F8               ; BSY REQ MSG C/D I/O

; ---- zero page (logical 2000h-20FFh)
_bp         = $20EC
_si         = $20EE
_di         = $20F0
vdc_crl     = $20F3
vdc_crh     = $20F4
irq_m       = $20F5
vdc_sr      = $20F6
vdc_reg     = $20F7
_ax         = $20F8
_al         = $20F8
_ah         = $20F9
_bx         = $20FA
_bl         = $20FA
_bh         = $20FB
_cx         = $20FC
_cl         = $20FC
_ch         = $20FD
_dx         = $20FE
_dl         = $20FE
_dh         = $20FF

; ---- RAM shared with games
irq2_jmp    = $2200
irq1_jmp    = $2202
timer_jmp   = $2204
nmi_jmp     = $2206
vsync_hook  = $2208
hsync_hook  = $220A
bg_x1       = $220C
bg_x2       = $220E
bg_y1       = $2210
bg_y2       = $2212
satb_addr   = $2214
sprptr      = $2216             ; EX_SPRPUT: the sprite number, then its Y, X, pattern and attribute words
spry        = $2217
sprx        = $2219
sprn        = $221B
spra        = $221D
color_cmd   = $221F             ; EX_COLORCMD: 1 read, 2 set the palettes (at the vertical blank); 0 when done
bgc_ptr     = $2220             ; 2: the background palettes' buffer
bgc_len     = $2222             ; how many background palettes of 16
sprc_ptr    = $2223             ; 2: the sprite palettes' buffer
sprc_len    = $2225
joyena      = $2227
joy         = $2228             ; five pads: held
joytrg      = $222D             ; newly pressed
joyold      = $2232             ; held a frame ago
irq_cnt     = $2241
vdc_mwr     = $2242
vdc_dcr     = $2243
rndseed     = $2249
tnomin      = $226A             ; the disc's first and last track (BCD) and the lead-out's minute, second, frame (BCD)
tnomax      = $226B
outmin      = $226C
outsec      = $226D
outfrm      = $226E

; ---- AD_CPLAY's streaming (BeamRacer's, in a part of the BIOS's RAM the manual's listing leaves unnamed)
cp_state    = $2250             ; 0 off, 1 playing, 2 a refill being read, 3 a refill waiting for the drive
cp_lba      = $2251             ; 3: the next record to read (high, middle, low)
cp_left     = $2254             ; 3: records still to read (high, middle, low)
cp_half     = $2257             ; the ADPCM half to fill next (high byte: 00h or 80h)
cp_tail     = $2258             ; after the last read: half flags still to come (2, 1), 0 while reading
cp_last     = $2259             ; the records in the last refill
cp_n        = $225A             ; the records in this refill
cp_cmd      = $225B             ; 6: its READ command

; ---- this BIOS's own RAM
recbase     = $2274             ; 3: recbase0, the data track's first sector (high, middle, low): record 0 of CD_READ
ipl_jmp     = $2280             ; 2: IPLJMP, kept (the program may load over the header)
ipl_mode    = $2282             ; OPENMODE, kept
recbase1    = $2277             ; 3: CD_BASE's second base (kept, not used)
cmd_buf     = $2283             ; 10: a drive command
cmd_len     = $228D
xfer_mode   = $228E             ; CD_READ's destination: 0 memory, 1-6 an MPR's bank, FEh / FFh VRAM
xfer_mpr    = $228F             ; MPR mask of the bank being filled
xfer_save   = $2290             ; that MPR's value before
xfer_left   = $2291             ; 2: bytes still to store
xfer_secs   = $2293             ; sectors to read
lba         = $2294             ; 3: high, middle, low
tmp         = $2297             ; 4: scratch
save_bp     = $229B             ; 2: the caller's _bp
save_si     = $229D             ; 2: the caller's _si
bm_mpr      = $229F             ; MPR4 before a backup RAM call
pads_tmp    = $22A0             ; 5: pad bytes being read
pads_fresh  = $22A5             ; the vertical blank has read the pads since the last EX_JOYSNS
xfer_bank   = $22A6             ; the bank being filled (CD_READ to an MPR)
xfer_win    = $22A7             ; 2: that MPR's window: first and past-the-end high bytes
ipl_left    = $22A9             ; IPL sectors still to load
ipl_n       = $22AA             ; IPL sectors in this read
trk         = $22AB             ; BCD track numbers while looking for the data track
trk_last    = $22AC
cnt         = $22AD             ; 2: a byte count
cnt2        = $22AF             ; 2: another one
dinfo_buf   = $22B0             ; 4: a CD_DINFO reply
bm_name     = $22B4             ; 2: backup RAM: the name's address
bm_entry    = $22B6             ; 2: the entry found
bm_end_     = $22B8             ; 2: the first byte after the used area (the terminator)
bm_tmp      = $22BA             ; 4
bm_namebuf  = $22C0             ; 12: the name looked for
vce_ctrl_copy = $22CC           ; what 0400h was set to (it cannot be read)
softreset_jmp = $22CD           ; 2: EX_SETVEC's vector 6 (RUN + SELECT)
play_mode   = $22CF             ; CD_PLAY's last mode (mode 4 keeps it)
vram_odd    = $22BE             ; CD_READ to VRAM by bytes: the next byte is the word's high one
ver_major   = 3
ver_minor   = 0
ipl         = $2800             ; the IPL header is read here at boot (sector 1 of the data track)
