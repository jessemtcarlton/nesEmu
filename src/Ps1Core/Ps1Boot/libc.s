; The C library functions (psx-spx "BIOS Memory Fill/Copy/Compare", "BIOS String Functions", "BIOS Number/String/Character
; Conversion", "BIOS Misc Functions"), with the quirks those chapters list where a game could see them: the refusals of
; null pointers, memcmp's result from the byte after the mismatch, memmove's backward copy of len+1 bytes, strpbrk's result
; when nothing matches, strstr's restart at the mismatch, strtok's skipping of a one-character separator list, the octal
; zero of atoi. Byte loops, as the originals (the ROM's speed is not copied: these run from RAM).

; ---------------------------------------------------------------- memory

; A(2Ah) memcpy(dst, src, len): refused when dst = 0 or len < 0; returns dst
memcpy:
        beq a0, zero, @out
        move v0, a0
        bltz a2, @out
        nop
@copy:
        blez a2, @out
        nop
        lbu t0, 0(a1)
        addiu a1, a1, 1
        sb t0, 0(a0)
        addiu a2, a2, -1
        b @copy
        addiu a0, a0, 1
@out:
        jr ra
        nop

; A(27h) bcopy(src, dst, len): memcpy with the first two swapped; refused when src = 0; returns src
bcopy:
        beq a0, zero, @out
        move v0, a0
        bltz a2, @out
        nop
@copy:
        blez a2, @out
        nop
        lbu t0, 0(a0)
        addiu a0, a0, 1
        sb t0, 0(a1)
        addiu a2, a2, -1
        b @copy
        addiu a1, a1, 1
@out:
        jr ra
        nop

; A(28h) bzero(dst, len), A(2Bh) memset(dst, byte, len): refused when dst = 0 or len <= 0 (returning 0); returns dst
bzero:
        move a2, a1
        move a1, zero
memset:
        beq a0, zero, @zero
        nop
        blez a2, @zero
        move v0, a0
@fill:
        sb a1, 0(a0)
        addiu a2, a2, -1
        bgtz a2, @fill
        addiu a0, a0, 1
        jr ra
        nop
@zero:
        jr ra
        move v0, zero

; A(2Ch) memmove(dst, src, len): backwards, len+1 bytes, when src < dst and dst >= src+len; else as memcpy
memmove:
        beq a0, zero, @out
        move v0, a0
        bltz a2, @out
        sltu t0, a1, a0
        beq t0, zero, @forward
        addu t1, a1, a2
        sltu t0, a0, t1                 ; backward only when they overlap (dst < src + len): SCPH-1001 run as a black box;
        beq t0, zero, @forward          ; psx-spx says "only when dst>=src+len" (errata.md)
        nop
        addu a0, a0, a2
@back:
        lbu t0, 0(t1)
        addiu t1, t1, -1
        sb t0, 0(a0)
        addiu a0, a0, -1
        bgtz a2, @back                  ; len+1 bytes, [src+len..src] to [dst+len..dst]
        addiu a2, a2, -1
        jr ra
        nop
@forward:
        b memcpy
        nop
@out:
        jr ra
        nop

; A(2Dh) memcmp(a, b, len), A(29h) bcmp: 0 when a or b is 0; at a mismatch, the difference of the bytes after it
memcmp:
        beq a0, zero, @same
        nop
        beq a1, zero, @same
        nop
@next:
        blez a2, @same
        nop
        lbu t0, 0(a0)
        lbu t1, 0(a1)
        addiu a2, a2, -1
        addiu a0, a0, 1
        beq t0, t1, @next
        addiu a1, a1, 1
        lbu t0, 0(a0)
        lbu t1, 0(a1)
        jr ra
        subu v0, t0, t1
@same:
        jr ra
        move v0, zero

; A(2Eh) memchr(src, byte, len): the first place of byte, or 0
memchr:
        beq a0, zero, @none
        andi a1, a1, 0xFF
        bltz a2, @none
        nop
@next:
        blez a2, @none
        nop
        lbu t0, 0(a0)
        addiu a2, a2, -1
        beq t0, a1, @found
        nop
        b @next
        addiu a0, a0, 1
@found:
        jr ra
        move v0, a0
@none:
        jr ra
        move v0, zero

; ---------------------------------------------------------------- strings

; A(1Bh) strlen(src)
strlen:
        beq a0, zero, @out
        move v0, zero
@next:
        lbu t0, 0(a0)
        addiu a0, a0, 1
        bne t0, zero, @next
        addiu v0, v0, 1
        addiu v0, v0, -1
@out:
        jr ra
        nop

; A(19h) strcpy(dst, src): 0 when either is 0
strcpy:
        beq a0, zero, @zero
        nop
        beq a1, zero, @zero
        move v0, a0
@next:
        lbu t0, 0(a1)
        addiu a1, a1, 1
        sb t0, 0(a0)
        bne t0, zero, @next
        addiu a0, a0, 1
        jr ra
        nop
@zero:
        jr ra
        move v0, zero

; A(1Ah) strncpy(dst, src, n): at most n bytes; the rest padded with 0 when src is shorter (no 0 added when it is not)
strncpy:
        beq a0, zero, @zero
        nop
        beq a1, zero, @zero
        move v0, a0
@next:
        blez a2, @out
        nop
        lbu t0, 0(a1)
        addiu a2, a2, -1
        sb t0, 0(a0)
        addiu a0, a0, 1
        bne t0, zero, @next
        addiu a1, a1, 1
@pad:
        blez a2, @out
        nop
        sb zero, 0(a0)
        addiu a2, a2, -1
        b @pad
        addiu a0, a0, 1
@out:
        jr ra
        nop
@zero:
        jr ra
        move v0, zero

; A(15h) strcat(dst, src): 0 when either is 0
strcat:
        beq a0, zero, @zero
        nop
        beq a1, zero, @zero
        move v0, a0
@end:
        lbu t0, 0(a0)
        nop
        bne t0, zero, @end
        addiu a0, a0, 1
        addiu a0, a0, -1
@copy:
        lbu t0, 0(a1)
        addiu a1, a1, 1
        sb t0, 0(a0)
        bne t0, zero, @copy
        addiu a0, a0, 1
        jr ra
        nop
@zero:
        jr ra
        move v0, zero

; A(16h) strncat(dst, src, n): at most n bytes of src, then a 0 (a negative n copies none)
strncat:
        beq a0, zero, @zero
        nop
        beq a1, zero, @zero
        move v0, a0
@end:
        lbu t0, 0(a0)
        nop
        bne t0, zero, @end
        addiu a0, a0, 1
        addiu a0, a0, -1
@copy:
        blez a2, @stop
        nop
        lbu t0, 0(a1)
        addiu a1, a1, 1
        sb t0, 0(a0)
        addiu a2, a2, -1
        bne t0, zero, @copy
        addiu a0, a0, 1
        jr ra
        nop
@stop:
        jr ra
        sb zero, 0(a0)
@zero:
        jr ra
        move v0, zero

; A(17h) strcmp(a, b): the difference of the first different bytes, sign-extended; 0 both null, -1 a null, 1 b null
strcmp:
        lui a2, 0x7FFF
strcmp_n:
        bne a0, zero, @a
        nop
        beq a1, zero, @out
        move v0, zero
        jr ra
        addiu v0, zero, -1
@a:
        bne a1, zero, @next
        nop
        jr ra
        addiu v0, zero, 1
@next:
        blez a2, @equal
        nop
        lb t0, 0(a0)
        lb t1, 0(a1)
        addiu a2, a2, -1
        addiu a0, a0, 1
        bne t0, t1, @differ
        addiu a1, a1, 1
        bne t0, zero, @next
        nop
@equal:
        jr ra
        move v0, zero
@differ:
        subu v0, t0, t1
@out:
        jr ra
        nop

; A(18h) strncmp(a, b, n)
strncmp:
        b strcmp_n
        nop

; A(1Ch) index(src, c), A(1Eh) strchr: the first place of c (c = 0 finds the end), or 0
index:
        beq a0, zero, @none
        andi a1, a1, 0xFF
@next:
        lbu t0, 0(a0)
        nop
        beq t0, a1, @found
        nop
        bne t0, zero, @next
        addiu a0, a0, 1
@none:
        jr ra
        move v0, zero
@found:
        jr ra
        move v0, a0

; A(1Dh) rindex(src, c), A(1Fh) strrchr: the last place of c, or 0
rindex:
        move v0, zero
        beq a0, zero, @out
        andi a1, a1, 0xFF
@next:
        lbu t0, 0(a0)
        nop
        bne t0, a1, @not
        nop
        move v0, a0
@not:
        bne t0, zero, @next
        addiu a0, a0, 1
@out:
        jr ra
        nop

; t0 = 1 when the byte a3 is in the list a1 (a 0 never is); uses t1, t2
in_list:
        move t1, a1
        move t0, zero
@next:
        lbu t2, 0(t1)
        addiu t1, t1, 1
        beq t2, zero, @out
        nop
        bne t2, a3, @next
        nop
        addiu t0, zero, 1
@out:
        jr ra
        nop

; A(20h) strpbrk(src, list): the first byte that is in the list; when there is none, 0 if src is empty, else src
strpbrk:
        move t9, ra
        move v0, a0
@next:
        lbu a3, 0(v0)
        nop
        beq a3, zero, @none
        nop
        jal in_list
        nop
        beq t0, zero, @next
        addiu v0, v0, 1
        jr t9
        addiu v0, v0, -1
@none:
        lbu t0, 0(a0)
        nop
        beq t0, zero, @empty
        move v0, a0
        jr t9
        nop
@empty:
        jr t9
        move v0, zero

; A(21h) strspn(src, list): the length of the start of src that is made of bytes in the list
strspn:
        move t9, ra
        move v0, zero
@next:
        addu t3, a0, v0
        lbu a3, 0(t3)
        nop
        beq a3, zero, @out
        nop
        jal in_list
        nop
        bne t0, zero, @next
        addiu v0, v0, 1
        addiu v0, v0, -1
@out:
        jr t9
        nop

; A(22h) strcspn(src, list): the length of the start of src that is made of bytes not in the list
strcspn:
        move t9, ra
        move v0, zero
@next:
        addu t3, a0, v0
        lbu a3, 0(t3)
        nop
        beq a3, zero, @out
        nop
        jal in_list
        nop
        beq t0, zero, @next
        addiu v0, v0, 1
        addiu v0, v0, -1
@out:
        jr t9
        nop

; A(23h) strtok(src, list): a first call copies src (up to 255 bytes and the 0) to the kernel's buffer; each call returns
; the next piece, its separator turned into 0; with a list of one byte the separators after it are skipped, and the next
; call starts one byte past the first non-separator (as SCPH-1001 does)
strtok:
        move t9, ra
        la t4, strtok_ptr
        la t5, strtok_buf
        beq a0, zero, @go
        nop
        addiu t6, zero, 0xFF
@copy:
        lbu t0, 0(a0)
        addiu a0, a0, 1
        sb t0, 0(t5)
        beq t0, zero, @copied
        addiu t6, t6, -1
        bgtz t6, @copy
        addiu t5, t5, 1
        sb zero, 0(t5)
@copied:
        la t5, strtok_buf
        sw t5, 0(t4)
@go:
        lw v0, 0(t4)
        nop
        beq v0, zero, @end
        nop
        lbu t0, 0(v0)
        nop
        beq t0, zero, @end
        move t5, v0
@scan:
        lbu a3, 0(t5)
        nop
        beq a3, zero, @last
        nop
        jal in_list
        nop
        beq t0, zero, @scan
        addiu t5, t5, 1
        sb zero, -1(t5)
        lbu t1, 0(a1)                   ; a one-byte list: skip the separators that follow
        lbu t2, 1(a1)
        nop
        bne t2, zero, @keep
        nop
@skip:
        lbu t2, 0(t5)
        nop
        bne t2, t1, @skipped
        nop
        b @skip
        addiu t5, t5, 1
@skipped:
        beq t2, zero, @keep             ; the next call starts one byte past the first non-separator (SCPH-1001 run as a
        nop                             ; black box: ",,TEXT,,,END" gives "", "EXT", "ND"; psx-spx says "TEXT", "END")
        addiu t5, t5, 1
@keep:
        jr t9
        sw t5, 0(t4)
@last:
        jr t9
        sw t5, 0(t4)
@end:
        sw zero, 0(t4)
        jr t9
        move v0, zero

; A(24h) strstr(str, sub): after a partial match, the search goes on where the match failed (psx-spx "BUG")
strstr:
        beq a0, zero, @none
        nop
        beq a1, zero, @none
        nop
@try:
        lbu t0, 0(a0)
        nop
        beq t0, zero, @none
        move t1, a0
        move t2, a1
@match:
        lbu t3, 0(t2)
        lbu t4, 0(t1)
        beq t3, zero, @found
        nop
        bne t3, t4, @fail
        nop
        addiu t1, t1, 1
        b @match
        addiu t2, t2, 1
@fail:
        bne t1, a0, @try
        move a0, t1
        b @try
        addiu a0, a0, 1
@found:
        jr ra
        move v0, a0
@none:
        jr ra
        move v0, zero

; A(25h) toupper(c), A(26h) tolower(c)
toupper:
        andi v0, a0, 0xFF
        sltiu t0, v0, 'a'
        bne t0, zero, @out
        sltiu t0, v0, 'z' + 1
        beq t0, zero, @out
        nop
        addiu v0, v0, -0x20
@out:
        jr ra
        nop
tolower:
        andi v0, a0, 0xFF
        sltiu t0, v0, 'A'
        bne t0, zero, @out
        sltiu t0, v0, 'Z' + 1
        beq t0, zero, @out
        nop
        addiu v0, v0, 0x20
@out:
        jr ra
        nop

; ---------------------------------------------------------------- numbers

; A(0Ah) todigit(c): 0..9, 10..35 for letters, 9999999 for anything else
todigit:
        andi v0, a0, 0xFF
digit_of:
        addiu t0, v0, -'0'
        sltiu t1, t0, 10
        bne t1, zero, @digit
        ori t1, v0, 0x20                ; lower case
        addiu t0, t1, -'a'
        sltiu t1, t0, 26
        bne t1, zero, @letter
        nop
        lui v0, 0x0098
        jr ra
        ori v0, v0, 0x967F
@letter:
        jr ra
        addiu v0, t0, 10
@digit:
        jr ra
        move v0, t0

; A(0Eh) abs(val), A(0Fh) labs
abs:
        bgez a0, @out
        move v0, a0
        subu v0, zero, a0
@out:
        jr ra
        nop

; the conversion behind strtol, strtoul, atoi, atob: a0 the text, a1 where the end goes (or 0), a2 the base, a3 bit 0 a
; sign is allowed, bit 1 a leading 0 means octal (atoi)
convert:
        move t9, ra
        beq a0, zero, @zero
        nop
@blank:
        lbu t0, 0(a0)
        nop
        addiu t1, t0, -9
        sltiu t1, t1, 5
        bne t1, zero, @skip
        addiu t1, t0, -0x20
        bne t1, zero, @sign
        nop
@skip:
        b @blank
        addiu a0, a0, 1
@sign:
        move t6, zero                   ; 1 when negative
        andi t1, a3, 1
        beq t1, zero, @prefix
        addiu t1, t0, -'-'
        bne t1, zero, @prefix
        nop
        addiu t6, zero, 1
        addiu a0, a0, 1
@prefix:
        lbu t0, 0(a0)
        lbu t1, 1(a0)
        nop
        ori t1, t1, 0x20
        addiu t2, t0, -'0'
        bne t2, zero, @o
        addiu t2, t1, -'x'
        bne t2, zero, @b
        nop
        addiu a2, zero, 16
        b @base
        addiu a0, a0, 2
@b:
        addiu t2, t1, -'b'
        bne t2, zero, @oct
        nop
        addiu a2, zero, 2
        b @base
        addiu a0, a0, 2
@oct:
        andi t2, a3, 2
        beq t2, zero, @base
        nop
        addiu a2, zero, 8
        b @base
        addiu a0, a0, 1
@o:
        ori t2, t0, 0x20
        addiu t2, t2, -'o'
        bne t2, zero, @base
        nop
        addiu a2, zero, 8
        addiu a0, a0, 1
@base:
        addiu t1, a2, -2
        sltiu t1, t1, 35
        bne t1, zero, @digits
        move t7, zero                   ; the result
        addiu a2, zero, 10
@digits:
        lbu v0, 0(a0)
        jal digit_of
        nop
        sltu t1, v0, a2
        beq t1, zero, @done
        nop
        mult t7, a2
        mflo t7
        addu t7, t7, v0
        b @digits
        addiu a0, a0, 1
@done:
        beq a1, zero, @noend
        nop
        sw a0, 0(a1)
@noend:
        beq t6, zero, @pos
        move v0, t7
        subu v0, zero, t7
@pos:
        jr t9
        nop
@zero:
        jr t9
        move v0, zero

; A(0Dh) strtol(src, end, base), A(0Ch) strtoul(src, end, base)
strtol:
        b convert
        addiu a3, zero, 1
strtoul:
        b convert
        move a3, zero

; A(10h) atoi(src), A(11h) atol
atoi:
        move a1, zero
        addiu a2, zero, 10
        b convert
        addiu a3, zero, 3

; A(12h) atob(src, num_dst): strtol(src, end, 10); [num_dst] = the value, returns the end
atob:
        addiu sp, sp, -24
        sw ra, 20(sp)
        sw a1, 16(sp)
        addiu a1, sp, 12
        addiu a2, zero, 10
        jal convert
        addiu a3, zero, 1
        lw t0, 16(sp)
        lw ra, 20(sp)
        sw v0, 0(t0)
        lw v0, 12(sp)
        jr ra
        addiu sp, sp, 24

; ---------------------------------------------------------------- jumps

; A(13h) setjmp(buf): ra, sp, fp, s0..s7, gp; returns 0
setjmp:
        sw ra, 0x00(a0)
        sw sp, 0x04(a0)
        sw fp, 0x08(a0)
        sw s0, 0x0C(a0)
        sw s1, 0x10(a0)
        sw s2, 0x14(a0)
        sw s3, 0x18(a0)
        sw s4, 0x1C(a0)
        sw s5, 0x20(a0)
        sw s6, 0x24(a0)
        sw s7, 0x28(a0)
        sw gp, 0x2C(a0)
        jr ra
        move v0, zero

; A(14h) longjmp(buf, param): back to setjmp's caller with param (not made non-zero)
longjmp:
        lw ra, 0x00(a0)
        lw sp, 0x04(a0)
        lw fp, 0x08(a0)
        lw s0, 0x0C(a0)
        lw s1, 0x10(a0)
        lw s2, 0x14(a0)
        lw s3, 0x18(a0)
        lw s4, 0x1C(a0)
        lw s5, 0x20(a0)
        lw s6, 0x24(a0)
        lw s7, 0x28(a0)
        lw gp, 0x2C(a0)
        jr ra
        move v0, a1

; ---------------------------------------------------------------- random numbers, sorting, searching

; A(2Fh) rand(): x = x * 41C64E6Dh + 3039h, returns bits 16..30
rand:
        la t0, rand_seed
        lw t1, 0(t0)
        li t2, 0x41C64E6D
        multu t1, t2
        mflo t1
        addiu t1, t1, 0x3039
        sw t1, 0(t0)
        srl v0, t1, 16
        jr ra
        andi v0, v0, 0x7FFF

; A(30h) srand(seed)
srand:
        la t0, rand_seed
        jr ra
        sw a0, 0(t0)

; A(31h) qsort(base, n, width, compare): an insertion sort by swapping neighbours (BeamRacer's own; equal elements keep
; their order, which the original's quick sort need not do)
qsort:
        addiu sp, sp, -48
        sw ra, 44(sp)
        sw s0, 40(sp)
        sw s1, 36(sp)
        sw s2, 32(sp)
        sw s3, 28(sp)
        sw s4, 24(sp)
        sw s5, 20(sp)
        move s0, a0                     ; base
        move s1, a1                     ; n
        move s2, a2                     ; width
        move s3, a3                     ; compare
        addiu s4, zero, 1               ; i
@outer:
        slt t0, s4, s1
        beq t0, zero, @done
        nop
        mult s4, s2
        mflo s5
        addu s5, s5, s0                 ; element j (j = i at first)
@inner:
        beq s5, s0, @nexti
        nop
        subu a0, s5, s2
        jalr s3
        move a1, s5
        blez v0, @nexti
        nop
        subu t0, s5, s2                 ; swap element j-1 and j
        move t1, s5
        move t2, s2
@swap:
        lbu t3, 0(t0)
        lbu t4, 0(t1)
        nop
        sb t4, 0(t0)
        sb t3, 0(t1)
        addiu t0, t0, 1
        addiu t2, t2, -1
        bgtz t2, @swap
        addiu t1, t1, 1
        b @inner
        subu s5, s5, s2
@nexti:
        b @outer
        addiu s4, s4, 1
@done:
        lw ra, 44(sp)
        lw s0, 40(sp)
        lw s1, 36(sp)
        lw s2, 32(sp)
        lw s3, 28(sp)
        lw s4, 24(sp)
        lw s5, 20(sp)
        jr ra
        addiu sp, sp, 48

; A(35h) lsearch(key, base, n, width, compare): the first element the compare calls equal, or 0
lsearch:
        addiu sp, sp, -48
        sw ra, 44(sp)
        sw s0, 40(sp)
        sw s1, 36(sp)
        sw s2, 32(sp)
        sw s3, 28(sp)
        sw s4, 24(sp)
        lw s4, 48 + 16(sp)              ; the fifth argument
        move s0, a0
        move s1, a1
        move s2, a2
        move s3, a3
@next:
        blez s2, @none
        move a0, s0
        jalr s4
        move a1, s1
        beq v0, zero, @found
        move v0, s1
        addiu s2, s2, -1
        b @next
        addu s1, s1, s3
@none:
        move v0, zero
@found:
        lw ra, 44(sp)
        lw s0, 40(sp)
        lw s1, 36(sp)
        lw s2, 32(sp)
        lw s3, 28(sp)
        lw s4, 24(sp)
        jr ra
        addiu sp, sp, 48

; A(36h) bsearch(key, base, n, width, compare): a binary search of a sorted array, or 0
bsearch:
        addiu sp, sp, -48
        sw ra, 44(sp)
        sw s0, 40(sp)
        sw s1, 36(sp)
        sw s2, 32(sp)
        sw s3, 28(sp)
        sw s4, 24(sp)
        sw s5, 20(sp)
        sw s6, 16(sp)
        lw s4, 48 + 16(sp)
        move s0, a0                     ; key
        move s1, a1                     ; base
        move s5, zero                   ; lo
        addiu s6, a2, -1                ; hi
        move s3, a3                     ; width
@next:
        slt t0, s6, s5
        bne t0, zero, @none
        addu t0, s5, s6
        sra s2, t0, 1                   ; mid
        mult s2, s3
        mflo t0
        addu a1, s1, t0
        sw a1, 12(sp)
        jalr s4
        move a0, s0
        beq v0, zero, @found
        nop
        bltz v0, @lower
        nop
        b @next
        addiu s5, s2, 1
@lower:
        b @next
        addiu s6, s2, -1
@none:
        b @out
        move v0, zero
@found:
        lw v0, 12(sp)
@out:
        lw ra, 44(sp)
        lw s0, 40(sp)
        lw s1, 36(sp)
        lw s2, 32(sp)
        lw s3, 28(sp)
        lw s4, 24(sp)
        lw s5, 20(sp)
        lw s6, 16(sp)
        jr ra
        addiu sp, sp, 48
