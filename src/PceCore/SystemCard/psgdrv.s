; BeamRacer's System Card, bank 2: the PSG driver (PSG_BIOS's 21 functions and the sequencer the interrupts run), written from
; NEC / Hudson's "Hu7 CD System - PSG Driver" manual (its function calls, the track data's 42 commands, the wave, envelope,
; modulation, pitch envelope and percussion data) and the BIOS manual (the driver in bank 2 at C000h, MPR4 / MPR5 the sound data's
; banks while it runs, its RAM from 22D0h). No driver code was read. The 45 built-in waves and 16 built-in envelopes the manual
; mentions but does not list are BeamRacer's own (psgdata.s), as are the frequency table, the way an envelope's level and a
; track's volume make the channel's volume, and the speed of the changes the manual only names (docs/cleanroom/PCECD.md).
; Assembled by `NesTest pcecdtest build` with bank 0 (syscard.s) into src/PceCore/Resources/syscard.bin. MIT licence.

        .include "defs.s"
        .include "psgdefs.s"

        .org $C000
        jmp psg_call            ; C000h: PSG_BIOS, _dh the function (bank 0 maps this bank and MPR4 / MPR5 first)
        jmp psg_tick            ; C003h: one tick of the driver (the timer, the vertical blank or PSG_DRIVER)

; ============================================================================ the function calls

psg_call:
        stz psg_ret
        lda _dh
        cmp #21
        bcs @x
        asl a
        tax
        jmp (fn_table,x)
@x:     rts

fn_table:
        .word fn_on, fn_off, fn_init, fn_bank, fn_track, fn_wave, fn_env, fn_fm, fn_pe, fn_pc, fn_tempo, fn_play
        .word fn_mstat, fn_sstat, fn_mstop, fn_sstop, fn_astop, fn_mvoff, fn_cont, fn_fdout, fn_dcnt

; PSG_ON: _al 0 by the timer (started here), 1 by the vertical blank interrupt
fn_on:  lda _al
        and #1
        sta psg_mode
        lda #1
        sta psg_on
        stz psg_dctr
        lda psg_mode
        bne @x
        jsr set_timer
        lda irq_disable         ; the timer's interrupt on
        and #$FB
        sta irq_disable
@x:     rts

; PSG_OFF: the timer stops when it ran the driver
fn_off: stz psg_on
        lda psg_mode
        bne @x
        stz timer_ctrl
        lda irq_disable
        ora #$04
        sta irq_disable
@x:     rts

; PSG_INIT: _al the system number 0-5; the tracks cleared and the PSG silenced. PSG_ON's choice is kept (games call PSG_ON
; first: Record of Lodoss War II); a running timer takes the new system's rate
fn_init:
        stz psg_t
        tii psg_t, psg_t+1, psg_end-psg_t-1
        stz psg_dctr
        stz psg_pause
        stz psg_fade
        stz psg_facc
        stz psg_facc+1
        stz psg_fatt
        stz psg_atr
        stz psg_tempo
        lda _al
        cmp #6
        bcc @ok
        lda #2
@ok:    sta psg_sys
        tax
        lda sys_dcnt,x          ; the main tracks keep 1/60 s steps at the faster rates (the manual, PSG_INIT)
        sta psg_dcnt
        clx
@ch:    stx psg_ch
        stz psg_ctrl
        stz psg_ctrl+1
        stz psg_ctrl+3
        inx
        cpx #6
        bne @ch
        lda #$FF
        sta psg_main
        lda psg_on
        beq @x
        lda psg_mode
        bne @x
        jsr set_timer
@x:     rts

sys_dcnt:   .byte 0, 0, 0, 1, 3, 4
sys_timer:  .byte 115, 115, 115, 57, 28, 22     ; 6991 Hz / (n + 1): 60, 60, 60, 120, 240, 300 Hz

fn_bank:
        lda _al
        sta psg_bank0
        lda _ah
        sta psg_bank1
        rts

fn_track:
        ldx #psg_trk-psg_trk
        bra set_ax
fn_wave:
        ldx #psg_wav-psg_trk
        bra set_ax
fn_env: ldx #psg_envt-psg_trk
        bra set_ax
fn_fm:  ldx #psg_fmt-psg_trk
        bra set_ax
fn_pe:  ldx #psg_pet-psg_trk
        bra set_ax
fn_pc:  ldx #psg_pct-psg_trk
set_ax: lda _al
        sta psg_trk,x
        lda _ah
        sta psg_trk+1,x
        rts

; PSG_TEMPO: _al 35-255
fn_tempo:
        lda _al
        jsr set_tempo
        rts

set_tempo:
        cmp #35
        bcs @ok
        lda #35
@ok:    sta psg_tempo
        lda psg_on
        beq @x
        lda psg_mode
        bne @x
        jsr set_timer
@x:     rts

; the timer from the tempo (a quarter note of 48 steps, the main tracks every second tick: 1.6 x tempo Hz, n = 4369 / tempo - 1;
; BeamRacer's reading of the manual's "sound length = 192 / note length" and its delay counter of 1 for tempo data) or, with no
; tempo, from the system number
set_timer:
        lda psg_tempo
        bne @tempo
        ldx psg_sys
        lda sys_timer,x
        bra @set
@tempo: sta psg_z0
        lda #<4369
        sta psg_tmp
        lda #>4369
        sta psg_tmp+1
        ldx #$FF                ; quotient - 1
@div:   inx
        sec
        lda psg_tmp
        sbc psg_z0
        sta psg_tmp
        lda psg_tmp+1
        sbc #0
        sta psg_tmp+1
        bcs @div
        dex
        txa
        cmp #$80
        bcc @set
        lda #$7F
@set:   sta $0C00               ; the timer's count
        lda #1
        sta timer_ctrl          ; started
        rts

; PSG_PLAY: _al the sound number, _ah the debug mode's wave
fn_play:
        lda _ah
        sta psg_dbgw
        lda _al
        and #$7F
        asl a
        tay
        lda psg_trk             ; the index's entry
        sta psg_q
        lda psg_trk+1
        sta psg_q+1
        lda (psg_q),y
        tax
        iny
        lda (psg_q),y
        sta psg_q+1
        stx psg_q
        lda (psg_q)             ; the switch: bits 0-5 the channels, 6 debug, 7 subtracks
        sta psg_z0
        sta psg_z1
        ldy #1
        clx                     ; the channel
@ch:    lsr psg_z0
        bcc @next
        lda (psg_q),y
        sta psg_tmp
        iny
        lda (psg_q),y
        sta psg_tmp+1
        iny
        phx
        phy
        bbr7 psg_z1, @main
        txa
        clc
        adc #6
        tax
@main:  jsr track_start
        ply
        plx
@next:  inx
        cpx #6
        bne @ch
        rts

; starts track X at psg_tmp
track_start:
        lda #$80
        sta t_flags,x
        lda psg_tmp
        sta t_ptrl,x
        sta t_segl,x
        lda psg_tmp+1
        sta t_ptrh,x
        sta t_segh,x
        lda #1
        sta t_waitl,x
        stz t_waith,x
        stz t_gatel,x
        stz t_gateh,x
        stz t_tbase,x
        lda #4
        sta t_oct,x
        lda #31
        sta t_vol,x
        stz t_volf,x
        stz t_volc,x
        lda #$FF
        sta t_pan,x
        stz t_panrf,x
        stz t_panlf,x
        stz t_panrc,x
        stz t_panlc,x
        lda #8
        sta t_ratio,x
        lda stack_of,x
        sta t_sp,x
        stz t_wave,x
        bbr6 psg_z1, @wave
        lda psg_dbgw
        sta t_wave,x
@wave:  lda t_flags,x
        ora #$04
        sta t_flags,x
        stz t_env,x
        stz t_elvl,x
        stz t_elvh,x
        stz t_etime,x
        stz t_edl,x
        stz t_edh,x
        lda #$FF
        sta t_fm,x
        sta t_pe,x
        stz t_fmdly,x
        stz t_fmcor,x
        stz t_pedly,x
        stz t_detune,x
        stz t_swp,x
        stz t_swpt,x
        stz t_trans,x
        stz t_mode,x
        stz t_fmal,x
        stz t_fmah,x
        stz t_peval,x
        stz t_swal,x
        stz t_swah,x
        cpx #6
        bcs @x
        stz psg_fade            ; a main track starts at full volume
        stz psg_facc
        stz psg_facc+1
        stz psg_fatt
@x:     rts

stack_of:   .byte 0, 12, 24, 36, 48, 60, 72, 81, 90, 99, 108, 117

; PSG_MSTAT / PSG_SSTAT: a bit for each playing track; 80h when that side is not in use
fn_mstat:
        lda psg_sys
        cmp #1
        beq not_used
        clx
        bra stat
fn_sstat:
        lda psg_sys
        beq not_used
        ldx #6
stat:   stz psg_z0
        ldy #1
@t:     lda t_flags,x
        bpl @n
        tya
        tsb psg_z0
@n:     tya
        asl a
        tay
        inx
        cpy #$40
        bne @t
        lda psg_z0
        sta psg_ret
        rts
not_used:
        lda #$80
        sta psg_ret
        rts

; PSG_MSTOP / PSG_SSTOP: _al bits 0-5 the tracks to stop; bit 7 pauses that side instead
fn_mstop:
        clx
        lda #1
        bra stop_some
fn_sstop:
        ldx #6
        lda #2
stop_some:
        bbr7 _al, @tracks
        tsb psg_pause
        jmp silence_side
@tracks:
        lda _al
        sta psg_z0
        ldy #6
@t:     lsr psg_z0
        bcc @n
        phy
        jsr track_stop
        ply
@n:     inx
        dey
        bne @t
        rts

fn_astop:
        ldx #11
@t:     phx
        jsr track_stop
        plx
        dex
        bpl @t
        stz psg_pause
        rts

; PSG_MVOFF: _al bits 0-5 the main tracks to quieten
fn_mvoff:
        lda _al
        sta psg_z0
        clx
@t:     lsr psg_z0
        bcc @n
        lda t_flags,x
        ora #$10
        sta t_flags,x
@n:     inx
        cpx #6
        bne @t
        rts

; PSG_CONT: _al 0 the main tracks, 1 the subtracks, 2 all: paused or quietened tracks go on
fn_cont:
        lda _al
        beq @main
        cmp #1
        beq @sub
        jsr @main
@sub:   lda #2
        trb psg_pause
        ldx #6
        bra @flags
@main:  lda #1
        trb psg_pause
        clx
@flags: ldy #6
@t:     lda t_flags,x
        and #$EF
        sta t_flags,x
        inx
        dey
        bne @t
        rts

fn_fdout:
        lda _al
        jsr set_fade
        rts

set_fade:
        bpl @pos                ; a negative speed is taken as positive (the manual)
        eor #$FF
        inc a
@pos:   sta psg_fade
        rts

fn_dcnt:
        lda _al
        and #7
        sta psg_dcnt
        rts

; X = 0 the main side, 6 the subtracks: the channels a paused side holds are silenced
silence_side:
        ldy #6
@c:     lda t_flags,x
        bpl @n
        phx
        phy
        jsr owner_of
        bne @skip
        jsr channel_off
@skip:  ply
        plx
@n:     inx
        dey
        bne @c
        rts

; ============================================================================ the tick

psg_tick:
        inc psg_ticks
        bne @t
        inc psg_ticks+1
@t:     lda psg_bank0
        tam #$10
        lda psg_bank1
        tam #$20
        lda psg_sys
        cmp #1
        beq @subs               ; system 1: subtracks only
        lda psg_pause
        and #1
        bne @subs
        lda psg_dctr
        beq @main
        dec psg_dctr
        bra @subs
@main:  lda psg_dcnt
        sta psg_dctr
        clx
@m:     phx
        jsr track_step
        plx
        inx
        cpx #6
        bne @m
        jsr fade_step
@subs:  lda psg_sys
        beq @out                ; system 0: main tracks only
        lda psg_pause
        and #2
        bne @out
        ldx #6
@s:     phx
        jsr track_step
        plx
        inx
        cpx #12
        bne @s
@out:   clx
@o:     phx
        jsr channel_out
        plx
        inx
        cpx #6
        bne @o
        rts

fade_step:
        lda psg_fade
        beq @x
        clc
        adc psg_facc
        sta psg_facc
        bcc @n
        inc psg_facc+1
@n:     lda psg_facc+1          ; a step every 64 / speed ticks: the sum shifted right by 6 (BeamRacer's speed)
        sta psg_z0
        lda psg_facc
        asl a
        rol psg_z0
        asl a
        rol psg_z0
        lda psg_z0
        cmp #31
        bcs @end
        sta psg_fatt
@x:     rts
@end:   clx                     ; faded out: the main tracks stop
@t:     phx
        jsr track_stop
        plx
        inx
        cpx #6
        bne @t
        stz psg_fade
        stz psg_facc
        stz psg_facc+1
        stz psg_fatt
        rts

; one tick of track X: the sounding note's effects, then the count to the next note (a new note starts at its own levels and
; changes from the next tick)
track_step:
        lda t_flags,x
        bpl @x
        jsr effects
        lda t_waitl,x
        bne @dec
        dec t_waith,x
@dec:   dec t_waitl,x
        lda t_waitl,x
        ora t_waith,x
        bne @gate
        jmp events
@gate:  lda t_gatel,x
        ora t_gateh,x
        beq @x
        lda t_gatel,x
        bne @gdec
        dec t_gateh,x
@gdec:  dec t_gatel,x
        lda t_gatel,x
        ora t_gateh,x
        bne @x
        jmp key_off
@x:     rts

; ============================================================================ reading the track data

getb:   lda (psg_p)
        inc psg_p
        bne @x
        inc psg_p+1
@x:     rts

; reads track X's commands up to its next note (or its end)
events: lda t_ptrl,x
        sta psg_p
        lda t_ptrh,x
        sta psg_p+1
@next:  lda t_flags,x
        bpl @x                  ; ended
        jsr getb
        cmp #$D0
        bcc @note
        sta psg_z1
        sec
        sbc #$D0
        asl a
        tay
        lda cmd_table,y
        sta psg_q
        lda cmd_table+1,y
        sta psg_q+1
        jsr @run
        bra @next
@run:   jmp (psg_q)
@note:  jsr note
        lda psg_p
        sta t_ptrl,x
        lda psg_p+1
        sta t_ptrh,x
@x:     rts

cmd_table:
        .word c_tbase, c_oct, c_oct, c_oct, c_oct, c_oct, c_oct, c_oct          ; D0-D7
        .word c_up, c_down, c_tie, c_tempo, c_vol, c_pan, c_ratio, c_relvol     ; D8-DF
        .word c_none, c_dalsegno, c_segno, c_rep, c_repend, c_wave, c_env, c_fm ; E0-E7
        .word c_fmdly, c_fmcor, c_pe, c_pedly, c_detune, c_sweep, c_swtime, c_jump ; E8-EF
        .word c_call, c_ret, c_trans, c_reltrans, c_abstrans, c_volchg, c_panr, c_panl ; F0-F7
        .word c_mode, c_none, c_none, c_none, c_none, c_none, c_fade, c_end    ; F8-FF

c_none: rts
c_tbase:
        jsr getb
        and #$0F
        sta t_tbase,x
        rts
c_oct:  lda psg_z1
        and #$07
        sta t_oct,x
        rts
c_up:   lda t_oct,x
        cmp #7
        bcs @x
        inc t_oct,x
@x:     rts
c_down: lda t_oct,x
        cmp #2
        bcc @x
        dec t_oct,x
@x:     rts
c_tie:  lda t_flags,x
        ora #$08
        sta t_flags,x
        rts
c_tempo:
        jsr getb
        cpx #6
        bcs @x                  ; the subtracks have no tempo command
        jsr set_tempo
@x:     rts
c_vol:  jsr getb
        and #$1F
        sta t_vol,x
        stz t_volf,x
        stz t_volc,x
        rts
c_pan:  jsr getb
        sta t_pan,x
        stz t_panrc,x
        stz t_panlc,x
        rts
c_ratio:
        jsr getb
        cmp #1
        bcs @lo
        lda #1
@lo:    cmp #9
        bcc @ok
        lda #8
@ok:    sta t_ratio,x
        rts
c_relvol:
        jsr getb
        clc
        adc t_vol,x
        bit #$80                ; (the sum of 0-31 and -31..31: negative means below 0)
        beq @hi
        cla
@hi:    cmp #32
        bcc @ok
        lda #31
@ok:    sta t_vol,x
        rts
c_dalsegno:
        lda t_segl,x
        sta psg_p
        lda t_segh,x
        sta psg_p+1
        rts
c_segno:
        lda psg_p
        sta t_segl,x
        lda psg_p+1
        sta t_segh,x
        rts
c_rep:  jsr getb
        bne @n
        lda #2                  ; 0 is taken as 2 (the manual)
@n:     ldy t_sp,x
        sta psg_stack,y
        lda psg_p
        sta psg_stack+1,y
        lda psg_p+1
        sta psg_stack+2,y
        tya
        clc
        adc #3
        sta t_sp,x
        rts
c_repend:
        lda t_sp,x
        cmp stack_of,x
        beq @x                  ; no repeat open
        sec
        sbc #3
        tay
        lda psg_stack,y
        dec a
        sta psg_stack,y
        beq @done
        lda psg_stack+1,y
        sta psg_p
        lda psg_stack+2,y
        sta psg_p+1
        rts
@done:  tya
        sta t_sp,x
@x:     rts
c_wave: jsr getb
        sta t_wave,x
        lda t_flags,x
        ora #$04
        sta t_flags,x
        rts
c_env:  jsr getb
        sta t_env,x
        rts
c_fm:   jsr getb
        sta t_fm,x
        rts
c_fmdly:
        jsr getb
        sta t_fmdly,x
        rts
c_fmcor:
        jsr getb
        and #$07
        sta t_fmcor,x
        rts
c_pe:   jsr getb
        sta t_pe,x
        rts
c_pedly:
        jsr getb
        sta t_pedly,x
        rts
c_detune:
        jsr getb
        sta t_detune,x
        rts
c_sweep:
        jsr getb
        sta t_swp,x
        rts
c_swtime:
        jsr getb
        sta t_swpt,x
        rts
c_jump: jsr getb
        pha
        jsr getb
        sta psg_p+1
        pla
        sta psg_p
        rts
c_call: jsr getb
        sta psg_tmp
        jsr getb
        sta psg_tmp+1
        ldy t_sp,x
        lda psg_p
        sta psg_stack,y
        lda psg_p+1
        sta psg_stack+1,y
        iny
        iny
        tya
        sta t_sp,x
        lda psg_tmp
        sta psg_p
        lda psg_tmp+1
        sta psg_p+1
        rts
c_ret:  lda t_sp,x
        cmp stack_of,x
        beq @x
        dec a
        dec a
        sta t_sp,x
        tay
        lda psg_stack,y
        sta psg_p
        lda psg_stack+1,y
        sta psg_p+1
@x:     rts
c_trans:
        jsr getb
        sta t_trans,x
        rts
c_reltrans:
        jsr getb
        clc
        adc t_trans,x
        sta t_trans,x
        rts
c_abstrans:
        jsr getb
        sta psg_atr
        rts
c_volchg:
        jsr getb
        sta t_volc,x
        rts
c_panr: jsr getb
        sta t_panrc,x
        rts
c_panl: jsr getb
        sta t_panlc,x
        rts
c_mode: jsr getb
        and #$03
        sta t_mode,x
        rts
c_fade: jsr getb
        jmp set_fade
c_end:  jmp track_stop

; ============================================================================ notes

; A = a note's byte (interval code in the high nibble)
note:   sta psg_z1
        lda t_tbase,x
        bne @tb
        jsr getb                ; direct length: the next byte
        sta t_waitl,x
        stz t_waith,x
        bne @len
        inc t_waith,x           ; (0 taken as 256)
        bra @len
@tb:    sta psg_z0              ; time base x (the low nibble + 1)
        lda psg_z1
        and #$0F
        tay
        lda psg_z0
@mul:   dey
        bmi @mdone
        clc
        adc psg_z0
        bra @mul
@mdone: sta t_waitl,x
        stz t_waith,x
@len:   jsr set_gate
        lda psg_z1
        and #$F0
        bne @sound
        lda t_flags,x           ; a rest: the key off
        and #$F6
        sta t_flags,x
        jmp key_off
@sound: lsr a
        lsr a
        lsr a
        lsr a
        dec a                   ; 0-11
        sta psg_z0
        lda t_mode,x
        and #$03
        cmp #1
        beq @perc
        cmp #2
        beq @noise
        jsr note_freq
        bra @on
@noise: lda psg_z0              ; the noise number: the interval code's place plus the transpose (the manual, MODE)
        clc
        adc t_trans,x
        and #$1F
        sta t_frql,x
        stz t_frqh,x
        bra @on
@perc:  lda psg_z0              ; percussion: the index's entry for this interval code
        asl a
        tay
        lda psg_pct
        sta psg_q
        lda psg_pct+1
        sta psg_q+1
        lda (psg_q),y
        sta t_pcpl,x
        iny
        lda (psg_q),y
        sta t_pcph,x
        lda t_flags,x
        and #$F7
        ora #$01
        sta t_flags,x
        jsr key_on
        jmp perc_step
@on:    lda t_flags,x
        bit #$08
        beq @key
        and #$F7                ; tied: the sound goes on without a new key on
        ora #$40
        sta t_flags,x
        rts
@key:   jmp key_on

; the key off's time: the length x ratio / 8; none at ratio 8 or before a tie
set_gate:
        stz t_gatel,x
        stz t_gateh,x
        lda (psg_p)
        cmp #$DA
        beq @x
        lda t_ratio,x
        cmp #8
        bcs @x
        tay
        stz psg_tmp
        stz psg_tmp+1
@add:   clc
        lda psg_tmp
        adc t_waitl,x
        sta psg_tmp
        lda psg_tmp+1
        adc t_waith,x
        sta psg_tmp+1
        dey
        bne @add
        lsr psg_tmp+1
        ror psg_tmp
        lsr psg_tmp+1
        ror psg_tmp
        lsr psg_tmp+1
        ror psg_tmp
        lda psg_tmp
        ora psg_tmp+1
        bne @set
        inc psg_tmp
@set:   lda psg_tmp
        sta t_gatel,x
        lda psg_tmp+1
        sta t_gateh,x
@x:     rts

; psg_z0 = 0-11 (C ... B): the frequency number from the octave and the transposes
note_freq:
        lda t_oct,x
        dec a
        sta psg_tmp             ; 12 x (octave - 1) + the note
        asl a
        clc
        adc psg_tmp
        asl a
        asl a
        clc
        adc psg_z0
        sta psg_tmp
        stz psg_tmp+1
        lda t_trans,x
        jsr add_s8
        lda psg_atr
        jsr add_s8
        lda psg_tmp+1
        bpl @pos
        stz psg_tmp             ; below the range: the lowest note
        bra @ok
@pos:   bne @top
        lda psg_tmp
        cmp #96
        bcc @ok
@top:   lda #95
        sta psg_tmp
@ok:    lda psg_tmp
        ldy #0                  ; the octave: semitones / 12
@oct:   cmp #12
        bcc @note
        sbc #12
        iny
        bra @oct
@note:  asl a
        phx
        tax
        lda freq_table,x
        sta psg_tmp
        lda freq_table+1,x
        sta psg_tmp+1
        plx
@shift: dey
        bmi @done
        lsr psg_tmp+1
        ror psg_tmp
        bra @shift
@done:  lda psg_tmp
        sta t_frql,x
        lda psg_tmp+1
        sta t_frqh,x
        rts

; ============================================================================ keys and envelopes

; the address of envelope t_env,x in psg_q
env_addr:
        lda t_env,x
        cmp #16
        bcs @user
        asl a
        tay
        lda env_index,y
        sta psg_q
        lda env_index+1,y
        sta psg_q+1
        rts
@user:  sec
        sbc #16
        ldy #psg_envt-psg_trk
        jmp index_addr

key_on: lda t_flags,x
        and #$DD                ; not releasing; the sweep starts again
        ora #$40
        sta t_flags,x
        stz t_elvl,x
        stz t_elvh,x
        jsr env_addr
        lda (psg_q)
        cmp #$FB                ; the release rate is read at the key off
        bne @first
        lda psg_q
        clc
        adc #3
        sta psg_q
        bcc @first
        inc psg_q+1
@first: jsr env_entry
        lda t_fmdly,x
        sta t_fmcnt,x
        stz t_fmal,x
        stz t_fmah,x
        lda t_fm,x
        cmp #$FF
        beq @pe
        jsr fm_addr
        lda psg_q
        sta t_fmpl,x
        lda psg_q+1
        sta t_fmph,x
@pe:    lda t_pedly,x
        sta t_pecnt,x
        stz t_peval,x
        lda t_pe,x
        cmp #$FF
        beq @sw
        jsr pe_addr
        lda psg_q
        sta t_pepl,x
        lda psg_q+1
        sta t_peph,x
@sw:    stz t_swal,x
        stz t_swah,x
        lda t_swpt,x
        sta t_swpc,x
        rts

; the envelope's entries from psg_q: level settings (FCh), then a decay entry (time, change) or the end (FFh, the level held)
env_entry:
@next:  lda (psg_q)
        cmp #$FF
        beq @hold
        ldy #1
        cmp #$FC
        bne @decay
        lda (psg_q),y
        sta t_elvl,x
        iny
        lda (psg_q),y
        sta t_elvh,x
        jsr @skip3
        bra @next
@decay: sta t_etime,x
        lda (psg_q),y
        sta t_edl,x
        iny
        lda (psg_q),y
        sta t_edh,x
        jsr @skip3
        lda psg_q
        sta t_eptl,x
        lda psg_q+1
        sta t_epth,x
        rts
@hold:  stz t_etime,x
        stz t_edl,x
        stz t_edh,x
        rts
@skip3: lda psg_q
        clc
        adc #3
        sta psg_q
        bcc @s
        inc psg_q+1
@s:     rts

key_off:
        lda t_flags,x
        bit #$40
        beq @x
        and #$BF
        ora #$20
        sta t_flags,x
        stz t_etime,x
        stz t_edl,x
        stz t_edh,x
        bit #$01
        bne @cut                ; percussion: no release (the manual)
        jsr env_addr
        lda (psg_q)
        cmp #$FB
        bne @cut                ; no release rate: the sound stops (BeamRacer's reading)
        ldy #1
        lda (psg_q),y
        sta t_edl,x
        iny
        lda (psg_q),y
        sta t_edh,x
        ora t_edl,x
        bne @x
@cut:   stz t_elvl,x
        stz t_elvh,x
        lda t_flags,x
        and #$DF
        sta t_flags,x
@x:     rts

; ============================================================================ the effects (each tick)

effects:
        lda t_flags,x
        and #$60
        bne @env
        rts
@env:   lda t_edl,x             ; the level's change
        ora t_edh,x
        beq @time
        clc
        lda t_elvl,x
        adc t_edl,x
        sta t_elvl,x
        lda t_elvh,x
        adc t_edh,x
        sta t_elvh,x
        bvs @over               ; (both under 7C00h: overflow only past 7FFFh going up)
        bmi @zero
        cmp #$7C
        bcc @time
@max:   lda #$7C
        sta t_elvh,x
        stz t_elvl,x
        bra @time
@over:  lda t_edh,x
        bpl @max
@zero:  stz t_elvl,x
        stz t_elvh,x
        lda t_flags,x
        bit #$40
        bne @time
        and #$DF                ; released to nothing
        sta t_flags,x
@time:  lda t_flags,x
        bit #$40
        beq @vol
        lda t_etime,x
        beq @vol
        dec t_etime,x
        bne @vol
        lda t_eptl,x            ; the next entry
        sta psg_q
        lda t_epth,x
        sta psg_q+1
        jsr env_entry
@vol:   lda t_volc,x            ; volume change: 1/32 step per unit per tick (BeamRacer's)
        beq @panr
        jsr ramp
        lda t_volf,x
        clc
        adc psg_tmp
        sta t_volf,x
        lda t_vol,x
        adc psg_tmp+1
        bmi @v0
        cmp #32
        bcc @vset
        lda #31
        bra @vset
@v0:    cla
        stz t_volf,x
@vset:  sta t_vol,x
@panr:  lda t_panrc,x
        beq @panl
        jsr ramp
        lda t_panrf,x
        clc
        adc psg_tmp
        sta t_panrf,x
        lda t_pan,x
        and #$0F
        adc psg_tmp+1
        jsr nibble
        sta psg_z0
        lda t_pan,x
        and #$F0
        ora psg_z0
        sta t_pan,x
@panl:  lda t_panlc,x
        beq @fm
        jsr ramp
        lda t_pan,x
        lsr a
        lsr a
        lsr a
        lsr a
        sta psg_z0
        lda t_panlf,x
        clc
        adc psg_tmp
        sta t_panlf,x
        lda psg_z0
        adc psg_tmp+1
        jsr nibble
        asl a
        asl a
        asl a
        asl a
        sta psg_z0
        lda t_pan,x
        and #$0F
        ora psg_z0
        sta t_pan,x
@fm:    lda t_flags,x
        bit #$40
        beq @sweep
        lda t_fm,x
        cmp #$FF
        beq @pe
        lda t_fmcnt,x
        beq @fmrun
        dec t_fmcnt,x
        bra @pe
@fmrun: lda t_fmpl,x
        sta psg_q
        lda t_fmph,x
        sta psg_q+1
        lda (psg_q)
        cmp #$80
        bne @fmadd
        jsr fm_addr             ; the end: round again
        lda (psg_q)
        cmp #$80
        beq @pe
@fmadd: ldy #0
        bit #$80
        beq @fmpos
        dey
@fmpos: clc
        adc t_fmal,x
        sta t_fmal,x
        tya
        adc t_fmah,x
        sta t_fmah,x
        inc psg_q
        bne @fmst
        inc psg_q+1
@fmst:  lda psg_q
        sta t_fmpl,x
        lda psg_q+1
        sta t_fmph,x
@pe:    lda t_pe,x
        cmp #$FF
        beq @sweep
        lda t_pecnt,x
        beq @perun
        dec t_pecnt,x
        bra @sweep
@perun: lda t_pepl,x
        sta psg_q
        lda t_peph,x
        sta psg_q+1
        lda (psg_q)
        cmp #$80
        beq @sweep              ; the end: the last value held
        sta t_peval,x
        inc t_pepl,x
        bne @sweep
        inc t_peph,x
@sweep: lda t_swp,x
        beq @perc
        lda t_flags,x
        bit #$02
        bne @perc
        lda t_swp,x
        ldy #0
        bit #$80
        beq @swpos
        dey
@swpos: clc
        adc t_swal,x
        sta t_swal,x
        tya
        adc t_swah,x
        sta t_swah,x
        lda t_swpt,x
        beq @perc
        dec t_swpc,x
        bne @perc
        lda t_flags,x
        ora #$02
        sta t_flags,x
@perc:  lda t_flags,x
        and #$41
        cmp #$41
        bne @x
        jmp perc_step
@x:     rts

; A (signed) x 8 into psg_tmp (16 bits, signed)
ramp:   stz psg_tmp+1
        bit #$80
        beq @p
        dec psg_tmp+1
@p:     asl a
        rol psg_tmp+1
        asl a
        rol psg_tmp+1
        asl a
        rol psg_tmp+1
        sta psg_tmp
        rts

; A clamped to 0-15 (a negative byte is 0)
nibble: bit #$80
        beq @p
        cla
        rts
@p:     cmp #16
        bcc @x
        lda #15
@x:     rts

; the address of modulation t_fm,x / pitch envelope t_pe,x in psg_q (from the registered index)
fm_addr:
        lda t_fm,x
        ldy #psg_fmt-psg_trk
        bra index_addr
pe_addr:
        lda t_pe,x
        ldy #psg_pet-psg_trk
index_addr:
        asl a
        clc
        adc psg_trk,y
        sta psg_q
        lda psg_trk+1,y
        adc #0
        sta psg_q+1
        lda (psg_q)
        pha
        ldy #1
        lda (psg_q),y
        sta psg_q+1
        pla
        sta psg_q
        rts

; one step of the percussion data: envelope (C0h n), pan (D0h n) and wave (E0h n) settings, then a noise number (00h-1Fh) or a
; frequency number (B0h + high, low) sounding for one tick, or the end (F0h)
perc_step:
        lda psg_p               ; (the track's own place is kept)
        pha
        lda psg_p+1
        pha
        lda t_pcpl,x
        sta psg_p
        lda t_pcph,x
        sta psg_p+1
@next:  jsr getb
        cmp #$20
        bcc @noise
        cmp #$B0
        bcc @end
        cmp #$C0
        bcc @tone
        beq @env
        cmp #$D0
        beq @pan
        cmp #$E0
        beq @wave
@end:   lda t_flags,x
        and #$FE
        sta t_flags,x
        jsr key_off
        bra @back
@env:   jsr getb
        sta t_env,x
        jsr key_on
        bra @next
@pan:   jsr getb
        sta t_pan,x
        bra @next
@wave:  jsr getb
        sta t_wave,x
        lda t_flags,x
        ora #$04
        sta t_flags,x
        bra @next
@noise: sta t_frql,x
        stz t_frqh,x
        lda t_mode,x
        ora #$80
        bra @step
@tone:  and #$0F
        sta t_frqh,x
        jsr getb
        sta t_frql,x
        lda t_mode,x
        and #$7F
@step:  sta t_mode,x
        lda psg_p
        sta t_pcpl,x
        lda psg_p+1
        sta t_pcph,x
@back:  pla
        sta psg_p+1
        pla
        sta psg_p
        rts

; ============================================================================ the channels

; channel X's owner: Y = the track that sounds there (a subtrack before the main track); Z set when that is track X
owner_of:
        txa
        cmp #6
        bcc @c
        sbc #6
@c:     tay
        lda t_flags+6,y
        bpl @main
        tya
        clc
        adc #6
        tay
        bra @cmp
@main:  lda t_flags,y
        bmi @cmp
        ldy #$FF
@cmp:   stx psg_z0
        cpy psg_z0
        rts

; channel A (0-5) silenced
channel_off:
        txa
        cmp #6
        bcc @c
        sbc #6
@c:     sta psg_ch
        stz psg_ctrl
        cmp #4
        bcc @x
        stz psg_ctrl+3
@x:     rts

; stops track X: its channel goes quiet unless the other side's track sounds there
track_stop:
        lda t_flags,x
        bpl @x
        stz t_flags,x
        txa
        cmp #6
        bcc @main
        sbc #6
        tay
        lda t_flags,y
        bpl @off
        ora #$04                ; the main track writes its wave again
        sta t_flags,y
        sec                     ; (the caller reads no more of this track)
        rts
@main:  lda t_flags+6,x
        bmi @x
@off:   jsr channel_off
@x:     sec
        rts

; channel X's registers from the track that owns it
channel_out:
        stx psg_ch
        txa
        tay
        lda t_flags+6,x
        bmi @sub
        lda t_flags,x
        bmi @have
        rts
@sub:   txa
        clc
        adc #6
        tax
@have:  sty psg_z0              ; psg_z0 = the channel, X = the track
        lda t_flags,x
        bit #$04
        beq @vol
        and #$FB
        sta t_flags,x
        jsr write_wave
@vol:   jsr out_volume
        sta psg_z1
        lda t_mode,x
        bmi @pnoise
        and #$03
        cmp #2
        beq @noise
        lda #0
        jsr out_noise
        jsr out_freq
        bra @ctl
@pnoise:
@noise: lda t_frql,x
        and #$1F
        ora #$80
        jsr out_noise
@ctl:   lda psg_z1
        ora #$80
        sta psg_ctrl
        lda t_pan,x
        sta psg_ctrl+1
        ldx psg_z0
        rts

out_noise:
        ldy psg_z0
        cpy #4
        bcc @x
        sta psg_ctrl+3
@x:     rts

; the channel's volume: the envelope's level (0-31) and the track's volume as attenuations (each step of the PSG's volume
; is 1.5 dB), less the fade out for a main track; 0 when quiet, paused or quietened (BeamRacer's)
out_volume:
        lda t_flags,x
        bit #$60
        beq @zero
        bit #$10
        bne @zero
        lda psg_pause
        cpx #6
        bcs @sub
        and #1
        bra @p
@sub:   and #2
@p:     bne @zero
        lda t_elvh,x
        lsr a
        lsr a
        clc
        adc t_vol,x
        sec
        sbc #31
        bmi @zero
        cpx #6
        bcs @x
        sec
        sbc psg_fatt
        bmi @zero
@x:     rts
@zero:  cla
        rts

; the frequency number with the modulation, pitch envelope, detune and sweep (corrected for the octave by FM correction)
out_freq:
        lda t_fmal,x
        sta psg_tmp
        lda t_fmah,x
        sta psg_tmp+1
        lda t_peval,x
        jsr add_s8
        lda t_detune,x
        jsr add_s8
        clc
        lda psg_tmp
        adc t_swal,x
        sta psg_tmp
        lda psg_tmp+1
        adc t_swah,x
        sta psg_tmp+1
        lda t_fmcor,x           ; the correction: halved for each octave above the standard one, doubled below
        beq @add
        sta psg_tmp+2
        lda t_oct,x
        sec
        sbc psg_tmp+2
        beq @add
        bmi @left
        tay
@right: lda psg_tmp+1           ; (an arithmetic shift)
        cmp #$80
        ror psg_tmp+1
        ror psg_tmp
        dey
        bne @right
        bra @add
@left:  eor #$FF
        inc a
        tay
@l:     asl psg_tmp
        rol psg_tmp+1
        dey
        bne @l
@add:   clc
        lda t_frql,x
        adc psg_tmp
        sta psg_tmp
        lda t_frqh,x
        adc psg_tmp+1
        bmi @low
        cmp #$10
        bcc @ok
        lda #$0F
        ldy #$FF
        sty psg_tmp
        bra @ok
@low:   lda #0
        ldy #1
        sty psg_tmp
@ok:    sta psg_ctrl-1          ; 0803h
        ora psg_tmp
        bne @w
        inc psg_tmp
@w:     lda psg_tmp
        sta psg_ctrl-2          ; 0802h
        rts

; psg_tmp += A (signed 8 bits)
add_s8: ldy #0
        bit #$80
        beq @p
        dey
@p:     clc
        adc psg_tmp
        sta psg_tmp
        tya
        adc psg_tmp+1
        sta psg_tmp+1
        rts

; the wave of track X into channel psg_z0's RAM (the index reset by the D/A bit, then 32 samples)
write_wave:
        lda #$40
        sta psg_ctrl
        stz psg_ctrl
        lda t_wave,x
        cmp #45
        bcs @user
        stz psg_q+1             ; the built-in waves: wave x 32
        asl a
        rol psg_q+1
        asl a
        rol psg_q+1
        asl a
        rol psg_q+1
        asl a
        rol psg_q+1
        asl a
        rol psg_q+1
        clc
        adc #<waves
        sta psg_q
        lda psg_q+1
        adc #>waves
        sta psg_q+1
        bra @copy
@user:  sec
        sbc #45
        stz psg_q+1
        asl a
        rol psg_q+1
        asl a
        rol psg_q+1
        asl a
        rol psg_q+1
        asl a
        rol psg_q+1
        asl a
        rol psg_q+1
        clc
        adc psg_wav
        sta psg_q
        lda psg_q+1
        adc psg_wav+1
        sta psg_q+1
@copy:  cly
@b:     lda (psg_q),y
        sta psg_ctrl+2          ; 0806h
        iny
        cpy #32
        bne @b
        rts

        .include "psgdata.s"

psg_code_end:
        .assert (($2616 - psg_end) >> 16) + 1, "the PSG driver's RAM runs into the graphic driver's (2616h)"
