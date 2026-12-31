using System.Text;
using PceCore;

// The System Card booting a disc made here: the IPL header loads the test program, which calls the BIOS (arithmetic, BCD, the
// three kinds of CD_READ, the backup RAM, the ADPCM RAM, CD_PLAY, a vertical blank hook) and leaves its results in work RAM.
static partial class PceCdTest
{
    /// <summary>The program's results: work RAM from 2F00h.</summary>
    const int Results = 0x2F00;

    static string ProgramSource(string defs)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"        .include \"{defs.Replace('\\', '/')}\"");
        for (int i = 0; i < SystemCard.Routines.Length; i++) sb.AppendLine($"bios_{SystemCard.Routines[i]} = ${0xE000 + 3 * i:X4}");
        sb.AppendLine("""
                    .org $4000
            start:  lda #$A5
                    sta $2F00
                    lda #200            ; MA_MUL8U 200 * 100
                    sta _al
                    lda #100
                    sta _bl
                    jsr bios_ma_mul8u
                    lda _cl
                    sta $2F01
                    lda _ch
                    sta $2F02
                    lda #$D2            ; MA_MUL16U 1234 * 5678
                    sta _al
                    lda #$04
                    sta _ah
                    lda #$2E
                    sta _bl
                    lda #$16
                    sta _bh
                    jsr bios_ma_mul16u
                    tii _cx, $2F03, 4
                    lda #$50            ; MA_DIV16U 50000 / 7
                    sta _al
                    lda #$C3
                    sta _ah
                    lda #7
                    sta _bl
                    stz _bh
                    jsr bios_ma_div16u
                    tii _cx, $2F07, 3
                    lda #$FD            ; MA_MUL8S -3 * 7
                    sta _al
                    lda #7
                    sta _bl
                    jsr bios_ma_mul8s
                    tii _cx, $2F0A, 2
                    lda #$18            ; MA_DIV16S -1000 / 7
                    sta _al
                    lda #$FC
                    sta _ah
                    lda #7
                    sta _bl
                    stz _bh
                    jsr bios_ma_div16s
                    tii _cx, $2F0C, 4
                    lda #47
                    jsr bios_ex_binbcd
                    sta $2F10
                    lda #$59
                    jsr bios_ex_bcdbin
                    sta $2F11
                    jsr bios_ex_getver
                    stx $2F12

                    ; CD_READ to memory: record 10, 2048 bytes, to 6000h (MPR3: bank 81h)
                    stz _cl
                    stz _ch
                    lda #10
                    sta _dl
                    stz _dh
                    stz _al
                    lda #$08
                    sta _ah
                    stz _bl
                    lda #$60
                    sta _bh
                    jsr bios_cd_read
                    sta $2F13
                    ; 100 bytes of record 11 to 7000h
                    lda #11
                    sta _dl
                    lda #100
                    sta _al
                    stz _ah
                    stz _bl
                    lda #$70
                    sta _bh
                    jsr bios_cd_read
                    sta $2F14
                    ; to banks: records 12-15 through MPR4 into banks 86h-87h (4 sectors = 8 KB = bank 86h)
                    lda #12
                    sta _dl
                    lda #4
                    sta _dh
                    sta _al
                    lda #$86
                    sta _bl
                    jsr bios_cd_read
                    sta $2F15
                    tma #$10
                    sta $2F16
                    ; to VRAM: record 16, one sector, at word 1000h
                    lda #16
                    sta _dl
                    lda #$FF
                    sta _dh
                    lda #1
                    sta _al
                    stz _bl
                    lda #$10
                    sta _bh
                    jsr bios_cd_read
                    sta $2F17
                    ; CD_READ to memory by records (_dh = 1): record 17 to 6800h
                    lda #17
                    sta _dl
                    lda #1
                    sta _dh
                    sta _al
                    stz _bl
                    lda #$68
                    sta _bh
                    jsr bios_cd_read
                    sta $2F22

                    ; MA_SQRT 1000, MA_SIN 30, MA_COS 0 (256: carry), MA_ATNI 64
                    lda #$E8
                    sta _al
                    lda #$03
                    sta _ah
                    jsr bios_ma_sqrt
                    lda _cl
                    sta $2F23
                    lda #30
                    jsr bios_ma_sin
                    sta $2F24
                    cla
                    jsr bios_ma_cos
                    cla
                    rol a
                    sta $2F25
                    lda #64
                    jsr bios_ma_atni
                    sta $2F26

                    ; EX_SATCLR, EX_SPRPUT of sprite 0 into the table at 7F00h; EX_SETWRT 3000h; EX_IRQOFF
                    lda #$00
                    sta satb_addr
                    lda #$7F
                    sta satb_addr+1
                    jsr bios_ex_satclr
                    lda #$34
                    sta spry
                    lda #$12
                    sta spry+1
                    lda #$78
                    sta sprx
                    lda #$56
                    sta sprx+1
                    lda #$BC
                    sta sprn
                    lda #$9A
                    sta sprn+1
                    lda #$F0
                    sta spra
                    lda #$DE
                    sta spra+1
                    jsr bios_ex_sprput
                    lda sprptr
                    sta $2F27
                    lda #$00
                    ldx #$30
                    jsr bios_ex_setwrt
                    st1 #$EF
                    st2 #$BE
                    jsr bios_ex_irqoff
                    lda vdc_crl
                    sta $2F28

                    ; backup RAM: write "BEAMTEST" (4 bytes), read it back, list it, the free space
                    tii name, $2F80, 12
                    tii data, $2F40, 8
                    lda #$80
                    sta _al
                    lda #$2F
                    sta _ah
                    lda #$40
                    sta _bl
                    lda #$2F
                    sta _bh
                    lda #4
                    sta _cl
                    stz _ch
                    stz _dl
                    stz _dh
                    jsr bios_bm_write
                    sta $2F18
                    lda #$50
                    sta _bl
                    jsr bios_bm_read
                    sta $2F19
                    lda #1
                    sta _al
                    lda #$60
                    sta _bl
                    jsr bios_bm_files
                    sta $2F1A
                    jsr bios_bm_free
                    lda _cl
                    sta $2F1B
                    lda _ch
                    sta $2F1C

                    ; ADPCM RAM: 8 bytes to 0100h and back
                    lda #$40
                    sta _bl
                    lda #$2F
                    sta _bh
                    stz _cl
                    lda #$01
                    sta _ch
                    stz _dh
                    lda #8
                    sta _al
                    stz _ah
                    jsr bios_ad_write
                    lda #$70
                    sta _bl
                    jsr bios_ad_read
                    sta $2F1D

                    ; CD_PLAY: track 3 to the end, repeating
                    lda #$03
                    sta _al
                    stz _ah
                    stz _bl
                    lda #$80
                    sta _bh
                    stz _cl
                    stz _ch
                    stz _dl
                    lda #$C1
                    sta _dh
                    jsr bios_cd_play
                    sta $2F1E

                    ; a vertical blank hook, the picture on
                    lda #4
                    ldx #<hook
                    ldy #>hook
                    jsr bios_ex_setvec
                    smb4 irq_m
                    jsr bios_ex_dspon
                    ldx #$3C            ; EX_VSYNC keeps X and Y (games count frames in them)
                    ldy #$C3
                    jsr bios_ex_vsync
                    stx $2F29
                    sty $2F2A
                    lda #$5A
                    sta $2F1F
            @loop:  jsr bios_ex_vsync
                    inc $2F20
                    bra @loop

            hook:   inc $2F21
                    rts

            name:   .byte 0, 0, "BEAMTEST  "
            data:   .byte "ABCDEFGH"
            """);
        return sb.ToString();
    }

    static byte[] AssembleProgram()
    {
        string dir = Path.Combine(Path.GetTempPath(), "pcecdtest-ipl-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        try
        {
            string f = Path.Combine(dir, "prog.s");
            File.WriteAllText(f, ProgramSource(Path.Combine(RepoRoot(), "src", "PceCore", "SystemCard", "defs.s")));
            var asm = new Asm6502(huc6280: true);
            var image = asm.Assemble(f, 0x4000, 0x1000, 0);
            return image;
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>The ipl part's test disc (the cue sheet, two audio tracks and the data track with the program), for statecompat.</summary>
    internal static Dictionary<string, byte[]> TestDiscFiles() => DiscFiles(AssembleProgram());

    static int Ipl()
    {
        int failed = 0;
        var program = AssembleProgram();
        var disc = OpenDisc(DiscFiles(program));
        var pce = LoadDisc(disc);
        var cd = pce.Cd!;
        var logged = new List<string>();
        cd.Log = logged.Add;
        for (int f = 0; f < 240; f++) pce.RunFrame();
        byte R(int a) => pce.Peek(0x1F0000 + a - 0x2000);
        int W(int a) => R(a) | R(a + 1) << 8;

        failed += Check("ipl: the program was loaded and started", R(Results) == 0xA5, $"PC={pce.Cpu.PC:X4} MPR={string.Join(" ", pce.Cpu.Mpr.Select(m => m.ToString("X2")))}");
        failed += Check("ipl: it ran to its end", R(0x2F1F) == 0x5A, $"PC={pce.Cpu.PC:X4}");
        failed += Check("ipl: the IPL's banks (MPR2-6 = 80h-84h)", pce.Cpu.Mpr[2] == 0x80 && pce.Cpu.Mpr[6] == 0x84);
        failed += Check("bios: MA_MUL8U", W(0x2F01) == 20000, $"{W(0x2F01)}");
        long m16 = (uint)(R(0x2F03) | R(0x2F04) << 8 | R(0x2F05) << 16 | R(0x2F06) << 24);
        failed += Check("bios: MA_MUL16U", m16 == 1234L * 5678, $"{m16}");
        failed += Check("bios: MA_DIV16U", W(0x2F07) == 50000 / 7 && R(0x2F09) == 50000 % 7, $"{W(0x2F07)} r {R(0x2F09)}");
        failed += Check("bios: MA_MUL8S", (short)W(0x2F0A) == -21, $"{(short)W(0x2F0A)}");
        failed += Check("bios: MA_DIV16S", (short)W(0x2F0C) == -142 && (short)W(0x2F0E) == -6, $"{(short)W(0x2F0C)} r {(short)W(0x2F0E)}");
        failed += Check("bios: EX_BINBCD / EX_BCDBIN", R(0x2F10) == 0x47 && R(0x2F11) == 59);
        failed += Check("bios: EX_GETVER", R(0x2F12) == 3);

        bool same = R(0x2F13) == 0;
        for (int i = 0; i < 2048; i++) same &= cd.Ram[0x2000 + i] == Pattern(10, i);
        failed += Check("bios: CD_READ to memory", same, $"A={R(0x2F13):X2}");
        same = R(0x2F14) == 0;
        for (int i = 0; i < 100; i++) same &= cd.Ram[0x3000 + i] == Pattern(11, i);
        same &= cd.Ram[0x3000 + 100] == 0;
        failed += Check("bios: CD_READ of part of a sector", same, $"A={R(0x2F14):X2}");
        same = R(0x2F15) == 0;
        for (int i = 0; i < 8192; i++) same &= cd.Ram[0xC000 + i] == Pattern(12 + i / 2048, i % 2048);
        failed += Check("bios: CD_READ to banks through an MPR", same, $"A={R(0x2F15):X2}");
        failed += Check("bios: CD_READ puts the MPR back", R(0x2F16) == 0x82, $"{R(0x2F16):X2}");
        same = R(0x2F17) == 0;
        for (int i = 0; i < 1024; i++) same &= pce.Vdc1.Vram[0x1000 + i] == (Pattern(16, 2 * i) | Pattern(16, 2 * i + 1) << 8);
        failed += Check("bios: CD_READ to VRAM", same, $"A={R(0x2F17):X2}");
        same = R(0x2F22) == 0;
        for (int i = 0; i < 2048; i++) same &= cd.Ram[0x2800 + i] == Pattern(17, i);
        failed += Check("bios: CD_READ to memory by records (_dh = 1)", same, $"A={R(0x2F22):X2}");
        failed += Check("bios: MA_SQRT to _cl", R(0x2F23) == 31, $"{R(0x2F23)}");
        failed += Check("bios: MA_SIN / MA_COS in degrees", R(0x2F24) == 128 && R(0x2F25) == 1, $"{R(0x2F24)} {R(0x2F25)}");
        failed += Check("bios: MA_ATNI", R(0x2F26) == 45, $"{R(0x2F26)}");
        var v = pce.Vdc1.Vram;
        failed += Check("bios: EX_SPRPUT into the sprite table", v[0x7F00] == 0x1234 && v[0x7F01] == 0x5678 && v[0x7F02] == 0x9ABC && v[0x7F03] == 0xDEF0
            && v[0x7F04] == 0 && R(0x2F27) == 1, $"{v[0x7F00]:X4} {v[0x7F01]:X4} {v[0x7F02]:X4} {v[0x7F03]:X4} sprptr {R(0x2F27)}");
        failed += Check("bios: EX_SETWRT from A and X", v[0x3000] == 0xBEEF, $"{v[0x3000]:X4}");
        failed += Check("bios: EX_VSYNC keeps X and Y", R(0x2F29) == 0x3C && R(0x2F2A) == 0xC3, $"X={R(0x2F29):X2} Y={R(0x2F2A):X2}");
        failed += Check("bios: EX_IRQOFF turns the vertical blank interrupt off", (R(0x2F28) & 0x08) == 0, $"{R(0x2F28):X2}");

        failed += Check("bios: BM_WRITE / BM_READ", R(0x2F18) == 0 && R(0x2F19) == 0 && R(0x2F50) == 'A' && R(0x2F53) == 'D', $"{R(0x2F18)} {R(0x2F19)} {(char)R(0x2F50)}");
        failed += Check("bios: BM_FILES", R(0x2F1A) == 0 && R(0x2F62) == 'B' && R(0x2F69) == 'T');
        int free = W(0x2F1B);
        failed += Check("bios: BM_FREE", free == 0x8800 - 0x8024 - 0x12, $"{free}");
        var bram = pce.GetBatteryRam();
        failed += Check("bios: the backup RAM's layout", bram != null && Encoding.ASCII.GetString(bram, 0, 4) == "HUBM" && bram[0x10] == 20 && bram[0x11] == 0
            && Encoding.ASCII.GetString(bram, 0x16, 8) == "BEAMTEST" && Encoding.ASCII.GetString(bram, 0x20, 4) == "ABCD" && bram[0x24] == 0 && bram[0x25] == 0
            && (bram[0x06] | bram[0x07] << 8) == 0x8024 && (bram.Skip(0x14).Take(16).Sum(b => b) + (bram[0x12] | bram[0x13] << 8) & 0xFFFF) == 0,
            bram == null ? "unused" : string.Join(" ", bram.Take(0x28).Select(b => b.ToString("X2"))));
        same = R(0x2F1D) == 0;
        for (int i = 0; i < 8; i++) same &= cd.AdpcmRam[0x100 + i] == "ABCDEFGH"[i] && R(0x2F70 + i) == "ABCDEFGH"[i];
        failed += Check("bios: AD_WRITE / AD_READ", same);
        failed += Check("bios: CD_PLAY plays track 3", R(0x2F1E) == 0 && cd.Cdda == PceCd.CddaState.Playing && disc.TrackAt(cd.CddaLba)?.Number == 3,
            $"A={R(0x2F1E):X2} {cd.Cdda} at {cd.CddaLba}");
        int frames = R(0x2F20), hooks = R(0x2F21);
        failed += Check("bios: EX_VSYNC and the vertical blank hook", frames > 100 && Math.Abs(frames - hooks) <= 2, $"{frames} frames, {hooks} hooks");
        failed += Check("bios: no unimplemented routine was called", logged.Count == 0, string.Join("; ", logged));
        failed += Check("bios: the calls were counted", cd.BiosCalls[Array.IndexOf(SystemCard.Routines, "cd_read")] == 5 && cd.BiosCalls[Array.IndexOf(SystemCard.Routines, "ex_vsync")] > 100,
            cd.BiosUse());
        // a state saved while the CD-DA plays loads back the same
        var state = pce.SaveState();
        for (int f = 0; f < 30; f++) pce.RunFrame();
        var after = pce.SaveState();
        pce.LoadState(state);
        for (int f = 0; f < 30; f++) pce.RunFrame();
        failed += Check("ipl: a state loads back and runs the same", after.AsSpan().SequenceEqual(pce.SaveState()));
        pce.CloseCd();

        // a disc without the header's signature does not start
        var noSig = OpenDisc(DiscFiles(program, d => d[2048 + 0x20] = (byte)'X'));
        pce = LoadDisc(noSig);
        for (int f = 0; f < 60; f++) pce.RunFrame();
        failed += Check("ipl: no signature, no start", R(Results) == 0);
        pce.CloseCd();
        return failed;
    }

    static int Bios() => 0; // the BIOS calls are checked by the IPL's program
}
