; The System Card's entry points: a jump table at E000h, three bytes an entry, in the order of the public BIOS call lists
; (docs/cleanroom/PCECD.md). Each entry goes through a stub that names its routine to the core (a write of the routine's number
; to 18F0h, an address the CD interface ignores; BeamRacer's core counts the calls and logs those not implemented here) and then
; jumps to it with A, X, Y and the flags untouched. Generated once; edit by hand.

        .org $E000
        jmp stub_cd_boot          ; E000h 0
        jmp stub_cd_reset         ; E003h 1
        jmp stub_cd_base          ; E006h 2
        jmp stub_cd_read          ; E009h 3
        jmp stub_cd_seek          ; E00Ch 4
        jmp stub_cd_exec          ; E00Fh 5
        jmp stub_cd_play          ; E012h 6
        jmp stub_cd_search        ; E015h 7
        jmp stub_cd_pause         ; E018h 8
        jmp stub_cd_stat          ; E01Bh 9
        jmp stub_cd_subq          ; E01Eh 10
        jmp stub_cd_dinfo         ; E021h 11
        jmp stub_cd_contnts       ; E024h 12
        jmp stub_cd_subrd         ; E027h 13
        jmp stub_cd_pcmrd         ; E02Ah 14
        jmp stub_cd_fade          ; E02Dh 15
        jmp stub_ad_reset         ; E030h 16
        jmp stub_ad_trans         ; E033h 17
        jmp stub_ad_read          ; E036h 18
        jmp stub_ad_write         ; E039h 19
        jmp stub_ad_play          ; E03Ch 20
        jmp stub_ad_cplay         ; E03Fh 21
        jmp stub_ad_stop          ; E042h 22
        jmp stub_ad_stat          ; E045h 23
        jmp stub_bm_format        ; E048h 24
        jmp stub_bm_free          ; E04Bh 25
        jmp stub_bm_read          ; E04Eh 26
        jmp stub_bm_write         ; E051h 27
        jmp stub_bm_delete        ; E054h 28
        jmp stub_bm_files         ; E057h 29
        jmp stub_ex_getver        ; E05Ah 30
        jmp stub_ex_setvec        ; E05Dh 31
        jmp stub_ex_getfnt        ; E060h 32
        jmp stub_ex_joysns        ; E063h 33
        jmp stub_ex_joyrep        ; E066h 34
        jmp stub_ex_scrsiz        ; E069h 35
        jmp stub_ex_dotmod        ; E06Ch 36
        jmp stub_ex_scrmod        ; E06Fh 37
        jmp stub_ex_imode         ; E072h 38
        jmp stub_ex_vmode         ; E075h 39
        jmp stub_ex_hmode         ; E078h 40
        jmp stub_ex_vsync         ; E07Bh 41
        jmp stub_ex_rcron         ; E07Eh 42
        jmp stub_ex_rcroff        ; E081h 43
        jmp stub_ex_irqon         ; E084h 44
        jmp stub_ex_irqoff        ; E087h 45
        jmp stub_ex_bgon          ; E08Ah 46
        jmp stub_ex_bgoff         ; E08Dh 47
        jmp stub_ex_spron         ; E090h 48
        jmp stub_ex_sproff        ; E093h 49
        jmp stub_ex_dspon         ; E096h 50
        jmp stub_ex_dspoff        ; E099h 51
        jmp stub_ex_dmamod        ; E09Ch 52
        jmp stub_ex_sprdma        ; E09Fh 53
        jmp stub_ex_satclr        ; E0A2h 54
        jmp stub_ex_sprput        ; E0A5h 55
        jmp stub_ex_setrcr        ; E0A8h 56
        jmp stub_ex_setred        ; E0ABh 57
        jmp stub_ex_setwrt        ; E0AEh 58
        jmp stub_ex_setdma        ; E0B1h 59
        jmp stub_ex_binbcd        ; E0B4h 60
        jmp stub_ex_bcdbin        ; E0B7h 61
        jmp stub_ex_rnd           ; E0BAh 62
        jmp stub_ma_mul8u         ; E0BDh 63
        jmp stub_ma_mul8s         ; E0C0h 64
        jmp stub_ma_mul16u        ; E0C3h 65
        jmp stub_ma_div16s        ; E0C6h 66
        jmp stub_ma_div16u        ; E0C9h 67
        jmp stub_ma_sqrt          ; E0CCh 68
        jmp stub_ma_sin           ; E0CFh 69
        jmp stub_ma_cos           ; E0D2h 70
        jmp stub_ma_atni          ; E0D5h 71
        jmp stub_psg_bios         ; E0D8h 72
        jmp stub_grp_bios         ; E0DBh 73
        jmp stub_ex_memopen       ; E0DEh 74
        jmp stub_psg_driver       ; E0E1h 75
        jmp stub_ex_colorcmd      ; E0E4h 76
        jmp stub_ad_stream_start  ; E0E7h 77
        jmp stub_ad_stream_poll   ; E0EAh 78
        jmp stub_ma_mul16s        ; E0EDh 79
        jmp stub_ma_div8u         ; E0F0h 80

; the stubs: PHP / PHA, the number to 18F0h, PLA / PLP, then the routine
stub_cd_boot:
        php
        pha
        lda #0
        sta trace_port
        pla
        plp
        jmp cd_boot
stub_cd_reset:
        php
        pha
        lda #1
        sta trace_port
        pla
        plp
        jmp cd_reset
stub_cd_base:
        php
        pha
        lda #2
        sta trace_port
        pla
        plp
        jmp cd_base
stub_cd_read:
        php
        pha
        lda #3
        sta trace_port
        pla
        plp
        jmp cd_read
stub_cd_seek:
        php
        pha
        lda #4
        sta trace_port
        pla
        plp
        jmp cd_seek
stub_cd_exec:
        php
        pha
        lda #5
        sta trace_port
        pla
        plp
        jmp cd_exec
stub_cd_play:
        php
        pha
        lda #6
        sta trace_port
        pla
        plp
        jmp cd_play
stub_cd_search:
        php
        pha
        lda #7
        sta trace_port
        pla
        plp
        jmp cd_search
stub_cd_pause:
        php
        pha
        lda #8
        sta trace_port
        pla
        plp
        jmp cd_pause
stub_cd_stat:
        php
        pha
        lda #9
        sta trace_port
        pla
        plp
        jmp cd_stat
stub_cd_subq:
        php
        pha
        lda #10
        sta trace_port
        pla
        plp
        jmp cd_subq
stub_cd_dinfo:
        php
        pha
        lda #11
        sta trace_port
        pla
        plp
        jmp cd_dinfo
stub_cd_contnts:
        php
        pha
        lda #12
        sta trace_port
        pla
        plp
        jmp cd_contnts
stub_cd_subrd:
        php
        pha
        lda #13
        sta trace_port
        pla
        plp
        jmp cd_subrd
stub_cd_pcmrd:
        php
        pha
        lda #14
        sta trace_port
        pla
        plp
        jmp cd_pcmrd
stub_cd_fade:
        php
        pha
        lda #15
        sta trace_port
        pla
        plp
        jmp cd_fade
stub_ad_reset:
        php
        pha
        lda #16
        sta trace_port
        pla
        plp
        jmp ad_reset
stub_ad_trans:
        php
        pha
        lda #17
        sta trace_port
        pla
        plp
        jmp ad_trans
stub_ad_read:
        php
        pha
        lda #18
        sta trace_port
        pla
        plp
        jmp ad_read
stub_ad_write:
        php
        pha
        lda #19
        sta trace_port
        pla
        plp
        jmp ad_write
stub_ad_play:
        php
        pha
        lda #20
        sta trace_port
        pla
        plp
        jmp ad_play
stub_ad_cplay:
        php
        pha
        lda #21
        sta trace_port
        pla
        plp
        jmp ad_cplay
stub_ad_stop:
        php
        pha
        lda #22
        sta trace_port
        pla
        plp
        jmp ad_stop
stub_ad_stat:
        php
        pha
        lda #23
        sta trace_port
        pla
        plp
        jmp ad_stat
stub_bm_format:
        php
        pha
        lda #24
        sta trace_port
        pla
        plp
        jmp bm_format
stub_bm_free:
        php
        pha
        lda #25
        sta trace_port
        pla
        plp
        jmp bm_free
stub_bm_read:
        php
        pha
        lda #26
        sta trace_port
        pla
        plp
        jmp bm_read
stub_bm_write:
        php
        pha
        lda #27
        sta trace_port
        pla
        plp
        jmp bm_write
stub_bm_delete:
        php
        pha
        lda #28
        sta trace_port
        pla
        plp
        jmp bm_delete
stub_bm_files:
        php
        pha
        lda #29
        sta trace_port
        pla
        plp
        jmp bm_files
stub_ex_getver:
        php
        pha
        lda #30
        sta trace_port
        pla
        plp
        jmp ex_getver
stub_ex_setvec:
        php
        pha
        lda #31
        sta trace_port
        pla
        plp
        jmp ex_setvec
stub_ex_getfnt:
        php
        pha
        lda #32
        sta trace_port
        pla
        plp
        jmp ex_getfnt
stub_ex_joysns:
        php
        pha
        lda #33
        sta trace_port
        pla
        plp
        jmp ex_joysns
stub_ex_joyrep:
        php
        pha
        lda #34
        sta trace_port
        pla
        plp
        jmp ex_joyrep
stub_ex_scrsiz:
        php
        pha
        lda #35
        sta trace_port
        pla
        plp
        jmp ex_scrsiz
stub_ex_dotmod:
        php
        pha
        lda #36
        sta trace_port
        pla
        plp
        jmp ex_dotmod
stub_ex_scrmod:
        php
        pha
        lda #37
        sta trace_port
        pla
        plp
        jmp ex_scrmod
stub_ex_imode:
        php
        pha
        lda #38
        sta trace_port
        pla
        plp
        jmp ex_imode
stub_ex_vmode:
        php
        pha
        lda #39
        sta trace_port
        pla
        plp
        jmp ex_vmode
stub_ex_hmode:
        php
        pha
        lda #40
        sta trace_port
        pla
        plp
        jmp ex_hmode
stub_ex_vsync:
        php
        pha
        lda #41
        sta trace_port
        pla
        plp
        jmp ex_vsync
stub_ex_rcron:
        php
        pha
        lda #42
        sta trace_port
        pla
        plp
        jmp ex_rcron
stub_ex_rcroff:
        php
        pha
        lda #43
        sta trace_port
        pla
        plp
        jmp ex_rcroff
stub_ex_irqon:
        php
        pha
        lda #44
        sta trace_port
        pla
        plp
        jmp ex_irqon
stub_ex_irqoff:
        php
        pha
        lda #45
        sta trace_port
        pla
        plp
        jmp ex_irqoff
stub_ex_bgon:
        php
        pha
        lda #46
        sta trace_port
        pla
        plp
        jmp ex_bgon
stub_ex_bgoff:
        php
        pha
        lda #47
        sta trace_port
        pla
        plp
        jmp ex_bgoff
stub_ex_spron:
        php
        pha
        lda #48
        sta trace_port
        pla
        plp
        jmp ex_spron
stub_ex_sproff:
        php
        pha
        lda #49
        sta trace_port
        pla
        plp
        jmp ex_sproff
stub_ex_dspon:
        php
        pha
        lda #50
        sta trace_port
        pla
        plp
        jmp ex_dspon
stub_ex_dspoff:
        php
        pha
        lda #51
        sta trace_port
        pla
        plp
        jmp ex_dspoff
stub_ex_dmamod:
        php
        pha
        lda #52
        sta trace_port
        pla
        plp
        jmp ex_dmamod
stub_ex_sprdma:
        php
        pha
        lda #53
        sta trace_port
        pla
        plp
        jmp ex_sprdma
stub_ex_satclr:
        php
        pha
        lda #54
        sta trace_port
        pla
        plp
        jmp ex_satclr
stub_ex_sprput:
        php
        pha
        lda #55
        sta trace_port
        pla
        plp
        jmp ex_sprput
stub_ex_setrcr:
        php
        pha
        lda #56
        sta trace_port
        pla
        plp
        jmp ex_setrcr
stub_ex_setred:
        php
        pha
        lda #57
        sta trace_port
        pla
        plp
        jmp ex_setred
stub_ex_setwrt:
        php
        pha
        lda #58
        sta trace_port
        pla
        plp
        jmp ex_setwrt
stub_ex_setdma:
        php
        pha
        lda #59
        sta trace_port
        pla
        plp
        jmp ex_setdma
stub_ex_binbcd:
        php
        pha
        lda #60
        sta trace_port
        pla
        plp
        jmp ex_binbcd
stub_ex_bcdbin:
        php
        pha
        lda #61
        sta trace_port
        pla
        plp
        jmp ex_bcdbin
stub_ex_rnd:
        php
        pha
        lda #62
        sta trace_port
        pla
        plp
        jmp ex_rnd
stub_ma_mul8u:
        php
        pha
        lda #63
        sta trace_port
        pla
        plp
        jmp ma_mul8u
stub_ma_mul8s:
        php
        pha
        lda #64
        sta trace_port
        pla
        plp
        jmp ma_mul8s
stub_ma_mul16u:
        php
        pha
        lda #65
        sta trace_port
        pla
        plp
        jmp ma_mul16u
stub_ma_div16s:
        php
        pha
        lda #66
        sta trace_port
        pla
        plp
        jmp ma_div16s
stub_ma_div16u:
        php
        pha
        lda #67
        sta trace_port
        pla
        plp
        jmp ma_div16u
stub_ma_sqrt:
        php
        pha
        lda #68
        sta trace_port
        pla
        plp
        jmp ma_sqrt
stub_ma_sin:
        php
        pha
        lda #69
        sta trace_port
        pla
        plp
        jmp ma_sin
stub_ma_cos:
        php
        pha
        lda #70
        sta trace_port
        pla
        plp
        jmp ma_cos
stub_ma_atni:
        php
        pha
        lda #71
        sta trace_port
        pla
        plp
        jmp ma_atni
stub_psg_bios:
        php
        pha
        lda #72
        sta trace_port
        pla
        plp
        jmp psg_bios
stub_grp_bios:
        php
        pha
        lda #73
        sta trace_port
        pla
        plp
        jmp grp_bios
stub_ex_memopen:
        php
        pha
        lda #74
        sta trace_port
        pla
        plp
        jmp ex_memopen
stub_psg_driver:
        php
        pha
        lda #75
        sta trace_port
        pla
        plp
        jmp psg_driver
stub_ex_colorcmd:
        php
        pha
        lda #76
        sta trace_port
        pla
        plp
        jmp ex_colorcmd
stub_ad_stream_start:
        php
        pha
        lda #77
        sta trace_port
        pla
        plp
        jmp ad_stream_start
stub_ad_stream_poll:
        php
        pha
        lda #78
        sta trace_port
        pla
        plp
        jmp ad_stream_poll
stub_ma_mul16s:
        php
        pha
        lda #79
        sta trace_port
        pla
        plp
        jmp ma_mul16s
stub_ma_div8u:
        php
        pha
        lda #80
        sta trace_port
        pla
        plp
        jmp ma_div8u
