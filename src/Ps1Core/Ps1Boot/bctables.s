; The C(00h..7Fh) and B(00h..FFh) tables (psx-spx "C-Functions", "B-Functions"); the names as in atable.s.
c_table:
        .word enqueue_timer_irqs, enqueue_syscall, sys_enq_int_rp, sys_deq_int_rp, get_free_evcb, get_free_tcb, exc_handler, install_exc_handlers ; 00
        .word sys_init_memory, ret0, change_clear_rcnt, syserr, init_def_int, set_irq_auto_ack, ret0, ret0           ; 08
        .word ret0, ret0, install_devices, ret0, ret0, unk_c, unk_c, unk_c                                           ; 10
        .word unk_c, ioabort, set_card_find_mode, ret0, adjust_a0_table, get_card_find_mode, unk_c, unk_c                    ; 18
        .fill 0x60, unk_c                                                                                                ; 20..7F
        .assert * == c_table + 0x80 * 4, "the C table has 80h entries"
b_table:
        .word alloc_kernel_memory, free_kernel_memory, init_timer, get_timer, enable_timer_irq, disable_timer_irq, restart_timer, deliver_event ; 00
        .word open_event, close_event, wait_event, test_event, enable_event, disable_event, open_th, close_th        ; 08
        .word change_th, unk_b, init_pad2, start_pad2, stop_pad2, pad_init2, pad_dr, return_from_exception               ; 10
        .word reset_entry_int, hook_entry_int, syserr, syserr, syserr, syserr, syserr, syserr                        ; 18
        .word undeliver_event, syserr, syserr, syserr, unk_b, unk_b, unk_b, unk_b                                                    ; 20
        .word unk_b, unk_b, syserr, syserr, unk_b, unk_b, unk_b, unk_b                                                                       ; 28
        .word unk_b, unk_b, f_open, f_lseek, f_read, f_write, f_close, f_ioctl                                               ; 30
        .word f_exit, f_isatty, f_getc, f_putc, f_getchar, f_putchar, f_gets, f_puts                                 ; 38
        .word f_cd, f_format, f_firstfile, f_nextfile, f_rename, f_erase, f_undelete, ret0                           ; 40
        .word ret0, ret0, init_card2, start_card2, stop_card2, card_info_sub, card_write, card_read                      ; 48
        .word new_card, krom2raw, syserr, krom2offset, f_errno, f_get_error, get_c0_table, get_b0_table              ; 50
        .word card_chan, f_testdevice, syserr, change_clear_pad, card_status, card_wait, unk_b, unk_b                        ; 58
        .fill 0xA0, unk_b                                                                                                ; 60..FF
        .assert * == b_table + 0x100 * 4, "the B table has 100h entries"
