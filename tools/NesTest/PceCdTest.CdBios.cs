using System.Text;
using PceCore;

// More of the System Card, by a test disc's program: EX_GETFNT (the kanji font, both sizes, both windows, a code outside JIS
// level 1), CD_SUBRD, AD_CPLAY streaming 60 records through the 64 KB of ADPCM RAM (the refills of each half, the stop after
// the last records), EX_SATCLR / EX_SPRPUT beside a game's own control register, and CD_PCMRD's channels during CD-DA play.
static partial class PceCdTest
{
    const int CplayFirst = 4, CplayRecords = 60, CplaySectors = CplayFirst + CplayRecords;

    static string CdBiosProgramSource(string defs)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"        .include \"{defs.Replace('\\', '/')}\"");
        for (int i = 0; i < SystemCard.Routines.Length; i++) sb.AppendLine($"bios_{SystemCard.Routines[i]} = ${0xE000 + 3 * i:X4}");
        sb.AppendLine($"cp_first = {CplayFirst}");
        sb.AppendLine($"cp_count = {CplayRecords}");
        sb.AppendLine("""
                    .org $4000
            start:  lda #$88            ; EX_GETFNT 889Fh (JIS 3021h, the first level 1 kanji), 16 x 16 to 2F80h
                    sta _ah
                    lda #$9F
                    sta _al
                    lda #$80
                    sta _bl
                    lda #$2F
                    sta _bh
                    stz _dh
                    ldx #$5A            ; (X and Y kept)
                    ldy #$A5
                    jsr bios_ex_getfnt
                    sta $2F00
                    stx $2F01
                    sty $2F02
                    lda #$00            ; the same, 12 x 12, to C100h (the window moves to 6000h)
                    sta _bl
                    lda #$C1
                    sta _bh
                    lda #1
                    sta _dh
                    jsr bios_ex_getfnt
                    sta $2F03
                    lda #$82            ; 829Fh (JIS 2421h, a kana), 16 x 16 to 2FC0h
                    sta _ah
                    lda #$9F
                    sta _al
                    lda #$C0
                    sta _bl
                    lda #$2F
                    sta _bh
                    stz _dh
                    jsr bios_ex_getfnt
                    sta $2F04
                    lda #$E0            ; E040h (JIS 5F21h, level 2): an error
                    sta _ah
                    lda #$40
                    sta _al
                    jsr bios_ex_getfnt
                    sta $2F05
                    tma #$40            ; MPR6 back as it was
                    sta $2F06
                    jsr bios_cd_subrd   ; CD_SUBRD: carry set, nothing played
                    sta $2F07
                    lda #0
                    rol a
                    sta $2F08
                    ; AD_CPLAY: cp_count records from record cp_first at 32 kHz
                    stz _cl
                    stz _ch
                    lda #cp_first
                    sta _dl
                    lda #cp_count
                    sta _al
                    stz _ah
                    stz _bl
                    lda #15
                    sta _dh
                    jsr bios_ad_cplay
                    sta $2F09
                    ; a game that drives the control register itself (R-Type Complete CD): EX_SATCLR and EX_SPRPUT leave it
                    lda #$00            ; the sprite table at VRAM 7F00h, a word there to clear
                    sta satb_addr
                    lda #$7F
                    sta satb_addr+1
                    st0 #$00
                    st1 #$10
                    st2 #$7F
                    st0 #$02
                    st1 #$34
                    st2 #$12
                    lda #$20            ; irq_m bit 5: the game does the vertical blank's work (and the control register) itself
                    tsb irq_m
                    st0 #$05            ; the control register: the picture on, a step of 32 (bits 11-12 = 1)
                    st1 #$CC
                    st2 #$08
                    jsr bios_ex_satclr
                    lda #2              ; sprite 2's four words
                    sta sprptr
                    ldx #7
            @spr:   lda spr_words,x
                    sta spry,x
                    dex
                    bpl @spr
                    jsr bios_ex_sprput
                    lda #$5A
                    sta $2F0F
            @loop:  bra @loop           ; (no EX_VSYNC: it would write the control register from the card's copy)
            spr_words: .word $0111, $0222, $0333, $0444
            """);
        return sb.ToString();
    }

    // CD_PCMRD: track 3 played (left a sine of 12000 with noise, right one of 8000); 64 readings of each channel, one a frame
    static string PcmrdProgramSource(string defs)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"        .include \"{defs.Replace('\\', '/')}\"");
        for (int i = 0; i < SystemCard.Routines.Length; i++) sb.AppendLine($"bios_{SystemCard.Routines[i]} = ${0xE000 + 3 * i:X4}");
        sb.AppendLine("""
                    .org $4000
            start:  lda #$03            ; CD_PLAY: track 3 to the end, repeating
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
                    ldx #60
            @wait:  jsr bios_ex_vsync
                    dex
                    bne @wait
            @read:  jsr bios_ex_vsync
                    lda #0              ; the right channel
                    jsr bios_cd_pcmrd
                    txa
                    ldx $2F00
                    sta $3000,x
                    tya
                    sta $3001,x
                    lda #1              ; the left
                    jsr bios_cd_pcmrd
                    txa
                    ldx $2F00
                    sta $3100,x
                    tya
                    sta $3101,x
                    inx
                    inx
                    stx $2F00
                    cpx #128
                    bne @read
                    lda #$5A
                    sta $2F0F
            @loop:  bra @loop
            """);
        return sb.ToString();
    }

    static int Pcmrd()
    {
        string dir = Path.Combine(Path.GetTempPath(), "pcecdtest-pcmrd-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        byte[] program;
        try
        {
            string f = Path.Combine(dir, "prog.s");
            File.WriteAllText(f, PcmrdProgramSource(Path.Combine(RepoRoot(), "src", "PceCore", "SystemCard", "defs.s")));
            program = new Asm6502(huc6280: true).Assemble(f, 0x4000, 0x1000, 0);
        }
        finally { Directory.Delete(dir, true); }
        var pce = LoadDisc(OpenDisc(DiscFiles(program)));
        byte R(int a) => pce.Peek(0x1F0000 + a - 0x2000);
        for (int f = 0; f < 300 && R(0x2F0F) != 0x5A; f++) pce.RunFrame();
        short S(int a) => (short)(R(a) | R(a + 1) << 8);
        var right = Enumerable.Range(0, 64).Select(i => (int)S(0x3000 + 2 * i)).ToArray();
        var left = Enumerable.Range(0, 64).Select(i => (int)S(0x3100 + 2 * i)).ToArray();
        pce.CloseCd();
        // the right channel is a sine of 8000 with a period of 25 samples, and every reading is one of its 25 values; the left
        // (12000 and noise) passes 8000; a stream of zeros would pass neither test
        var sine = Enumerable.Range(0, 25).Select(i => (int)(short)(Math.Sin(2 * Math.PI * i / 25) * 8000)).ToArray();
        return Check("cdbios: CD_PCMRD gives the channel asked for", R(0x2F0F) == 0x5A && right.All(v => sine.Any(w => Math.Abs(v - w) <= 1))
            && right.Count(v => Math.Abs(v) > 2000) > 16 && left.Count(v => Math.Abs(v) > 8200) > 4,
            $"right max {right.Max(Math.Abs)}, left over 8200: {left.Count(v => Math.Abs(v) > 8200)}");
    }

    static int CdBios()
    {
        int failed = 0;
        string dir = Path.Combine(Path.GetTempPath(), "pcecdtest-cdbios-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        byte[] program;
        try
        {
            string f = Path.Combine(dir, "prog.s");
            File.WriteAllText(f, CdBiosProgramSource(Path.Combine(RepoRoot(), "src", "PceCore", "SystemCard", "defs.s")));
            program = new Asm6502(huc6280: true).Assemble(f, 0x4000, 0x1000, 0);
        }
        finally { Directory.Delete(dir, true); }
        var pce = LoadDisc(OpenDisc(DiscFiles(program, null, CplaySectors)));
        var cd = pce.Cd!;
        var logged = new List<string>();
        cd.Log = logged.Add;
        byte R(int a) => pce.Peek(0x1F0000 + a - 0x2000);
        bool Records(int at, int first, int count)
        {
            for (int s = 0; s < count; s++)
                for (int i = 0; i < 2048; i += 61)
                    if (cd.AdpcmRam[(at + s * 2048 + i) & 0xFFFF] != Pattern(first + s, i)) return false;
            return true;
        }
        int crAfter = -1;
        bool satClear = false, sprite = false;
        bool started = false, firstFill = false, refillA = false, refillB = false, playedLate = false;
        int stoppedAt = -1;
        for (int f = 0; f < 560; f++)
        {
            pce.RunFrame();
            if (!started && R(0x2F0F) == 0x5A)
            {
                started = true;
                crAfter = pce.Vdc1.Regs[5];
                var v = pce.Vdc1.Vram;
                satClear = v[0x7F10] == 0 && Enumerable.Range(0x7F00, 256).Where(a => a is < 0x7F08 or >= 0x7F0C).All(a => v[a] == 0);
                sprite = v[0x7F08] == 0x0111 && v[0x7F09] == 0x0222 && v[0x7F0A] == 0x0333 && v[0x7F0B] == 0x0444;
            }
            if (f == 60) firstFill = Records(0, CplayFirst, 32) && cd.AdpcmPlaying;
            if (f == 230) refillA = Records(0, CplayFirst + 32, 16);
            if (f == 350) refillB = Records(0x8000, CplayFirst + 48, 12);
            if (f == 420) playedLate = cd.AdpcmPlaying;
            if (stoppedAt < 0 && f > 60 && !cd.AdpcmPlaying) stoppedAt = f;
        }
        var font = SystemCard.Kanji();
        const int kanji = 8 * 94, kana = 3 * 94; // JIS 3021h and 2421h in the font's order
        bool Same(int at, byte[] src, int from, int n) => Enumerable.Range(0, n).All(i => pce.Peek(0x1F0000 + at - 0x2000 + i) == src[from + i]);
        failed += Check("cdbios: the program ran", started, $"PC={pce.Cpu.PC:X4}");
        failed += Check("cdbios: EX_GETFNT 16 x 16 (889Fh, the font's first level 1 kanji)", R(0x2F00) == 0 && Same(0x2F80, font, kanji * 32, 32)
            && font.Skip(kanji * 32).Take(32).Any(b => b != 0), $"A={R(0x2F00):X2}");
        failed += Check("cdbios: EX_GETFNT keeps X and Y", R(0x2F01) == 0x5A && R(0x2F02) == 0xA5);
        bool f12 = R(0x2F03) == 0;
        for (int i = 0; i < 24; i++) f12 &= cd.Ram[4 * 0x2000 + 0x100 + i] == font[SystemCard.KanjiCount * 32 + kanji * 24 + i];
        failed += Check("cdbios: EX_GETFNT 12 x 12 to C000h-DFFFh (through 6000h)", f12 && cd.Ram[4 * 0x2000 + 0x100 + 24] == 0,
            $"A={R(0x2F03):X2} got {Convert.ToHexString(cd.Ram, 4 * 0x2000 + 0x100, 25)} want {Convert.ToHexString(font, SystemCard.KanjiCount * 32 + kanji * 24, 24)}");
        failed += Check("cdbios: EX_GETFNT of a kana (829Fh)", R(0x2F04) == 0 && Same(0x2FC0, font, kana * 32, 32));
        failed += Check("cdbios: EX_GETFNT outside JIS level 1 is an error", R(0x2F05) == 1, $"A={R(0x2F05):X2}");
        failed += Check("cdbios: EX_GETFNT puts the banks back", R(0x2F06) == 0x84, $"MPR6={R(0x2F06):X2}");
        // EX_SATCLR / EX_SPRPUT set the step of 1 for the vertical blank to write ("use IRQ routine in BIOS"); written at once, they
        // put the card's control register over the game's own and R-Type Complete CD's picture stayed off
        failed += Check("cdbios: EX_SATCLR and EX_SPRPUT leave the game's control register", crAfter == 0x08CC, $"CR={crAfter:X4}");
        failed += Check("cdbios: EX_SATCLR clears the sprite table whatever the step", satClear);
        failed += Check("cdbios: EX_SPRPUT writes sprite 2's words whatever the step", sprite);
        failed += Check("cdbios: CD_SUBRD answers \"not played\"", R(0x2F07) == 0 && R(0x2F08) == 1);
        failed += Check("cdbios: AD_CPLAY's first 32 records fill the ADPCM RAM and play", R(0x2F09) == 0 && firstFill, $"A={R(0x2F09):X2}");
        failed += Check("cdbios: AD_CPLAY refills the first half after it has played", refillA);
        failed += Check("cdbios: AD_CPLAY refills the second half with the last 12 records", refillB);
        // 120 KB at 16 KB a second (32 kHz, 2 samples a byte) after the first fill: the stop about 8 s in
        failed += Check("cdbios: AD_CPLAY stops after the last records", playedLate && stoppedAt is > 470 and < 540, $"stopped at frame {stoppedAt}");
        failed += Check("cdbios: no unimplemented routine was called", logged.Count == 0, string.Join("; ", logged));
        pce.CloseCd();
        return failed + Pcmrd();
    }
}
