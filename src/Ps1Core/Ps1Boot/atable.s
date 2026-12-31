; The A(00h..BFh) table at 200h, in the order of psx-spx "A-Functions". unk_a: an internal device function not written yet
; (logged, returns 0); ret0: "return 0" in the list; syserr: a SystemError function (hangs); 0: "jump to 00000000h".
a_table:
        .word f_open, f_lseek, f_read, f_write, f_close, f_ioctl, f_exit, f_isatty          ; 00
        .word f_getc, f_putc, todigit, syserr, strtoul, strtol, abs, abs                    ; 08 (0Bh atof needs a COP1)
        .word atoi, atoi, atob, setjmp, longjmp, strcat, strncat, strcmp                    ; 10
        .word strncmp, strcpy, strncpy, strlen, index, rindex, index, rindex                ; 18
        .word strpbrk, strspn, strcspn, strtok, strstr, toupper, tolower, bcopy             ; 20
        .word bzero, memcmp, memcpy, memset, memmove, memcmp, memchr, rand                  ; 28
        .word srand, qsort, syserr, malloc, free, lsearch, bsearch, calloc                  ; 30 (32h strtod needs a COP1)
        .word realloc, init_heap, sys_exit, f_getchar, f_putchar, f_gets, f_puts, printf    ; 38
        .word unresolved_exception, load_test, load, exec, flush_cache, init_vectors, gpu_dw, gpu_send_dma ; 40
        .word gpu_gp1, gpu_cw, gpu_cwp, gpu_send_list, gpu_abort_dma, gpu_status, gpu_sync, syserr ; 48
        .word syserr, load_exec, get_sys_sp, syserr, cd_init, bu_init, ret0, ret0           ; 50
        .word ret0, ret0, ret0, unk_a, unk_a, unk_a, unk_a, unk_a                           ; 58
        .word unk_a, unk_a, unk_a, unk_a, unk_a, unk_a, unk_a, unk_a                        ; 60
        .word unk_a, unk_a, unk_a, unk_a, unk_a, unk_a, unk_a, unk_a                        ; 68
        .word bu_init, cd_init, ret0, ret0, ret0, ret0, ret0, ret0                          ; 70
        .word unk_a, ret0, ret0, ret0, unk_a, ret0, unk_a, ret0                             ; 78
        .word ret0, unk_a, ret0, ret0, ret0, ret0, ret0, ret0                               ; 80
        .word ret0, ret0, ret0, ret0, ret0, ret0, ret0, ret0                                ; 88
        .word ret0, ret0, ret0, ret0, unk_a, ret0, ret0, ret0                               ; 90
        .word ret0, ret0, syserr, syserr, set_conf, get_conf, ret0, set_mem                 ; 98
        .word boot_disc, system_error, ret0, ret0, cd_get_lbn, cd_read_sector, cd_get_status, ret0 ; A0
        .word ret0, ret0, ret0, card_info, card_load, card_auto, ret0, card_write_test      ; A8
        .word ret0, ret0, ioabort_raw, ret0, get_system_info, 0, 0, 0                       ; B0
        .word 0, 0, 0, 0, 0, 0, 0, 0                                                        ; B8
        .assert * == K0 + A_TABLE + 0xC0 * 4, "the A table has C0h entries"
