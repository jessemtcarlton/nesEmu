using System.Text;
using PceCore;

// The System Card's PSG driver (PSG_BIOS, bank 2), checked by what it writes to the PSG: a test disc's program registers its
// sound data, plays songs at set frames, and the checks read the PSG's channels after every frame against what the PSG driver
// manual's commands ask for (the notes' frequency numbers, the volumes, the waves, the envelope, a subtrack over a main track,
// noise, percussion, the timer's rate, the fade out) and the console's sound output.
static partial class PceCdTest
{
    static string PsgProgramSource(string defs)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"        .include \"{defs.Replace('\\', '/')}\"");
        for (int i = 0; i < SystemCard.Routines.Length; i++) sb.AppendLine($"bios_{SystemCard.Routines[i]} = ${0xE000 + 3 * i:X4}");
        sb.AppendLine("""
            frame   = $2F10             ; frames since the start (2)
                    .org $4000
            start:  lda #2              ; PSG_INIT: system 2 (main and subtracks, 1/60 s)
                    sta _al
                    lda #2
                    jsr psg
                    lda #$82            ; PSG_BANK
                    sta _al
                    lda #$83
                    sta _ah
                    lda #3
                    jsr psg
                    lda #<index         ; PSG_TRACK
                    ldx #>index
                    ldy #4
                    jsr psg_ax
                    lda #<uwave         ; PSG_WAVE
                    ldx #>uwave
                    ldy #5
                    jsr psg_ax
                    lda #<uenv          ; PSG_ENV
                    ldx #>uenv
                    ldy #6
                    jsr psg_ax
                    lda #<upc           ; PSG_PC
                    ldx #>upc
                    ldy #9
                    jsr psg_ax
                    lda #1              ; PSG_ON by the vertical blank
                    sta _al
                    lda #0
                    jsr psg
                    lda #0
                    jsr play
                    lda #$5A
                    sta $2F00
            @loop:  jsr bios_ex_vsync
                    inc frame
                    bne @f
                    inc frame+1
            @f:     lda #12             ; PSG_MSTAT, PSG_SSTAT
                    jsr psg
                    sta $2F01
                    lda #13
                    jsr psg
                    sta $2F02
                    lda frame+1
                    bne @loop
                    lda frame
                    cmp #10
                    bne @n1
                    lda #1              ; the subtrack over channel 1
                    jsr play
            @n1:    lda frame
                    cmp #100
                    bne @n2
                    lda #2              ; noise and percussion
                    jsr play
                    lda #3
                    jsr play
            @n2:    lda frame
                    cmp #140
                    bne @n3
                    stz _al             ; PSG_ON by the timer, then PSG_INIT system 3 (120 Hz; INIT keeps ON and sets the
                    lda #0              ; running timer's rate, as Record of Lodoss War II calls them), a long note
                    jsr psg
                    lda #3
                    sta _al
                    lda #2
                    jsr psg
                    lda #4
                    jsr play
                    lda $22F0
                    sta $2F03
                    lda $22F1
                    sta $2F04
            @n3:    lda frame
                    cmp #200
                    bne @n4
                    lda $22F0           ; the driver's ticks over 60 frames
                    sta $2F05
                    lda $22F1
                    sta $2F06
                    lda #64             ; PSG_FDOUT
                    sta _al
                    lda #19
                    jsr psg
            @n4:    jmp @loop

            psg:    sta _dh
                    jmp bios_psg_bios
            psg_ax: sta _al
                    stx _ah
                    tya
                    bra psg
            play:   sta _al
                    stz _ah
                    lda #11
                    bra psg

            index:  .word song0, song1, song2, song3, song4
            song0:  .byte %00000011
                    .word part_a, part_b
            song1:  .byte %10000001
                    .word part_s
            song2:  .byte %00010000
                    .word part_n
            song3:  .byte %00100000
                    .word part_p
            song4:  .byte %00000001
                    .word part_l

            ; channel 1: A4 for 30, a rest of 10 (the release), C5 for 30, the end
            part_a: .byte $DC, 31, $DD, $FF, $E5, 8, $E6, 0, $D4, $A0, 30, $00, 10, $D8, $10, 30, $FF
            ; channel 2: time base 4, E3 x 16 ticks three times (a repeat), the user's wave and envelope
            part_b: .byte $D0, 4, $DC, 20, $DD, $F0, $E5, 45, $E6, 16, $D3, $E3, 3, $53, $E4, $FF
            ; the subtrack on channel 1: C6 for 8 with wave 0
            part_s: .byte $DC, 31, $DD, $FF, $E5, 0, $E6, 0, $D6, $10, 8, $FF
            ; channel 5: noise mode, noise number 2 for 10
            part_n: .byte $F8, 2, $DD, $FF, $E6, 0, $30, 10, $FF
            ; channel 6: percussion mode, the first entry (C) for 6
            part_p: .byte $F8, 1, $DD, $FF, $10, 6, $FF
            ; channel 1: A4 for 250 (the timer's tick count, the fade out)
            part_l: .byte $DC, 31, $DD, $FF, $E5, 8, $E6, 0, $D4, $A0, 70, $B0, 250, $B0, 250, $FF

            uwave:  .byte 0, 2, 4, 6, 8, 10, 12, 14, 16, 18, 20, 22, 24, 26, 28, 30, 31, 29, 27, 25, 23, 21, 19, 17, 15, 13, 11, 9, 7, 5, 3, 1
            uenv:   .word env16
            env16:  .byte $FB, $00, $F0, $FC, $00, $7C, 10, $00, $FC, $FF   ; release, level 31, 10 ticks of -1 level, held
            upc:    .word perc0
            perc0:  .byte $C0, 13, $E0, 0, $B1, $00, $05, $F0              ; envelope 13, wave 0, tone 100h, noise 5, end
            """);
        return sb.ToString();
    }

    static byte[] AssemblePsgProgram()
    {
        string dir = Path.Combine(Path.GetTempPath(), "pcecdtest-psg-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        try
        {
            string f = Path.Combine(dir, "prog.s");
            File.WriteAllText(f, PsgProgramSource(Path.Combine(RepoRoot(), "src", "PceCore", "SystemCard", "defs.s")));
            return new Asm6502(huc6280: true).Assemble(f, 0x4000, 0x1000, 0);
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>A frame's PSG channels as the checks read them.</summary>
    sealed record PsgFrame(int Frame, int[] Freq, int[] Ctrl, int[] Pan, int[] Noise, byte[][] Wave, int MStat, int SStat);

    static int PsgDriver()
    {
        int failed = 0;
        var disc = OpenDisc(DiscFiles(AssemblePsgProgram()));
        var pce = LoadDisc(disc);
        pce.DiscardOutput = false;
        var cd = pce.Cd!;
        var logged = new List<string>();
        cd.Log = logged.Add;
        byte R(int a) => pce.Peek(0x1F0000 + a - 0x2000);
        var frames = new List<PsgFrame>();
        var buf = new float[8192];
        double peakSong = 0, peakQuiet = 0;
        ulong hash = 14695981039346656037;
        int start = -1;
        // a picture of the channels as each tick of the driver begins (what the tick before wrote): the vertical blank's tick can
        // fall either side of the end of a frame, so the frames do not see every tick
        void Snap()
        {
            var ch = pce.Psg.Channels;
            frames.Add(new PsgFrame(R(0x2F10) | R(0x2F11) << 8, [.. ch.Select(c => (int)c.Frequency)], [.. ch.Select(c => (int)c.Control)],
                [.. ch.Select(c => (int)c.Balance)], [.. ch.Select(c => (int)c.Noise)], [.. ch.Select(c => c.Wave.ToArray())], R(0x2F01), R(0x2F02)));
        }
        pce.Cpu.Tracer = cpu => { if (cpu.PC == 0xC003 && cpu.Mpr[6] == 0x02) Snap(); };
        for (int f = 0; f < 420; f++)
        {
            pce.RunFrame();
            if (start < 0 && R(0x2F00) == 0x5A) start = f;
            int prog = R(0x2F10) | R(0x2F11) << 8;
            int n;
            while ((n = pce.ReadSamples(buf)) > 0)
                for (int i = 0; i < n; i++)
                {
                    float s = buf[i];
                    if (prog is > 2 and < 60) peakSong = Math.Max(peakSong, Math.Abs(s));
                    if (prog is > 125 and < 138) peakQuiet = Math.Max(peakQuiet, Math.Abs(s));
                    if (prog is > 0 and <= 140) hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(s)) * 1099511628211;
                }
        }
        static int Vol(int ctrl) => (ctrl & 0x80) != 0 ? ctrl & 0x1F : 0;
        failed += Check("psg: the program ran", start >= 0 && R(0x2F00) == 0x5A, $"PC={pce.Cpu.PC:X4}");
        var song = frames.Where(p => p.Frame is >= 1 and < 100).ToList();

        // channel 1: A4 (frequency number 254: 3 579 545 / 32 / 440), at volume 31 with the sine wave, until the subtrack
        int a4 = song.Count(p => p.Freq[0] == 254 && Vol(p.Ctrl[0]) == 31);
        failed += Check("psg: a main track's note (A4, frequency 254, volume 31)", a4 is >= 20 and <= 23, $"{a4} frames");
        bool sineWave = song.Any(p => p.Freq[0] == 254 && p.Wave[0][0] == 16 && p.Wave[0][8] == 31 && p.Wave[0][24] == 0);
        failed += Check("psg: the built-in wave 8 (sine) in channel 1's RAM", sineWave, string.Join(" ", (song.FirstOrDefault(p => p.Freq[0] == 254)?.Wave[0] ?? []).Select(b => b.ToString("X2"))));
        // the subtrack (C6: 3420 >> 5 = 106, wave 0 the 16/32 pulse) holds channel 1 for its 8 ticks, then the main track's wave
        int sub = song.Count(p => p.Freq[0] == 106 && Vol(p.Ctrl[0]) == 31 && p.Wave[0][0] == 31 && p.Wave[0][16] == 0);
        failed += Check("psg: a subtrack takes the channel over (C6, frequency 106, wave 0)", sub is >= 7 and <= 9, $"{sub} frames");
        int after = song.FindIndex(p => p.Freq[0] == 106);
        var back = after >= 0 ? song.Skip(after).FirstOrDefault(p => p.Freq[0] == 254) : null;
        failed += Check("psg: the main track sounds again with its own wave after the subtrack", back != null && back.Wave[0][8] == 31 && back.Wave[0][24] == 0 && Vol(back.Ctrl[0]) == 31);
        failed += Check("psg: PSG_SSTAT while the subtrack plays", song.Any(p => p.SStat == 1) && song.Last().SStat == 0, string.Join(",", song.Select(p => p.SStat).Distinct()));
        // the rest: envelope 0's release (-1000h a tick: four volume steps a tick) brings the volume down to 0
        int relStart = song.FindLastIndex(p => p.Freq[0] == 254 && Vol(p.Ctrl[0]) == 31);
        var rel = relStart >= 0 ? song.Skip(relStart + 1).TakeWhile(p => p.Freq[0] == 254).Select(p => Vol(p.Ctrl[0])).ToList() : [];
        bool released = rel.Count is >= 8 and <= 10 && rel[0] is > 0 and < 31 && rel.Zip(rel.Skip(1)).All(z => z.Second <= z.First) && rel[^1] == 0;
        failed += Check("psg: a rest releases the note by its envelope", released, string.Join(" ", rel));
        // C5 after the octave up: 3420 >> 4 = 213 for 30 ticks, then the end silences the channel
        int c5 = song.Count(p => p.Freq[0] == 213 && Vol(p.Ctrl[0]) == 31);
        failed += Check("psg: octave up, C5 (frequency 213)", c5 is >= 29 and <= 31, $"{c5} frames");
        var end = song.Where(p => p.Frame is > 80 and < 100).ToList();
        failed += Check("psg: the data end silences the channel", end.All(p => Vol(p.Ctrl[0]) == 0), string.Join(" ", end.Select(p => p.Ctrl[0].ToString("X2"))));
        // channel 2: E3 (2715 >> 2 = 678) with the user's wave 45; the user envelope's ten decay steps from 20 to 10; three notes
        bool ch2 = song.Any(p => p.Freq[1] == 678 && p.Wave[1][1] == 2 && p.Wave[1][16] == 31 && p.Pan[1] == 0xF0);
        failed += Check("psg: time base, octave 3 (E3, 678), the user's wave and pan", ch2);
        var v2 = song.Select(p => Vol(p.Ctrl[1])).ToList();
        int attacks = v2.Zip(v2.Skip(1)).Count(z => z.Second > z.First + 3);
        failed += Check("psg: the user's envelope (20 down to 10) and the repeat (three notes)", v2.Max() == 20 && v2.Where(v => v > 0).Min() == 10 && attacks == 2,
            $"max {v2.Max()} min {v2.Where(v => v > 0).DefaultIfEmpty().Min()} attacks {attacks + 1}");
        failed += Check("psg: PSG_MSTAT", song.Any(p => p.MStat == 3) && song.Any(p => p.MStat == 1) && song.Last().MStat == 0,
            string.Join(",", song.Select(p => p.MStat).Distinct()));

        // noise mode on channel 5: interval code 30h is noise number 2
        var fx = frames.Where(p => p.Frame is >= 100 and < 120).ToList();
        failed += Check("psg: noise mode (noise number 2 on channel 5)", fx.Count(p => p.Noise[4] == 0x82 && Vol(p.Ctrl[4]) == 31) is >= 9 and <= 11,
            $"{fx.Count(p => p.Noise[4] == 0x82)} frames");
        // percussion on channel 6: envelope 13, a tone step (frequency 100h), a noise step (5), then the end cuts it
        bool tone = fx.Any(p => p.Freq[5] == 0x100 && Vol(p.Ctrl[5]) == 31 && p.Noise[5] == 0);
        bool noise = fx.Any(p => p.Noise[5] == 0x85 && Vol(p.Ctrl[5]) > 0);
        failed += Check("psg: percussion data (a tone step, a noise step, the end)", tone && noise && fx.Last().Ctrl[5] is 0 or 0x80,
            $"tone {tone} noise {noise} last {fx.Last().Ctrl[5]:X2}; " + string.Join(" ", fx.Take(10).Select(p => $"{p.Freq[5]:X3}/{p.Ctrl[5]:X2}/{p.Noise[5]:X2}")));

        // the timer at system 3: 120 ticks a second (the main tracks still a step every 1/60 s; two pictures a frame from here)
        int t0 = R(0x2F03) | R(0x2F04) << 8, t1 = R(0x2F05) | R(0x2F06) << 8;
        failed += Check("psg: PSG_ON by the timer, then PSG_INIT system 3 (120 Hz)", t1 - t0 is >= 115 and <= 125, $"{t1 - t0} ticks in 60 frames");
        var timed = frames.Where(p => p.Frame is >= 150 and < 200).ToList();
        // A4 for 70 steps from frame 140, then B4: at 1/60 s a step A4 lasts past frame 200 (at 1/120 s it would end by 176)
        failed += Check("psg: the main track keeps its speed by the delay counter", timed.All(p => p.Freq[0] == 254 && Vol(p.Ctrl[0]) == 31),
            $"frames {timed.Count(p => p.Freq[0] == 254)} of {timed.Count} at A4");
        // the fade out (speed 64: a volume step a tick) ends the main tracks
        var fade = frames.Where(p => p.Frame is >= 200).Select(p => Vol(p.Ctrl[0])).ToList();
        bool faded = fade.Zip(fade.Skip(1)).All(z => z.Second <= z.First) && fade.Count(v => v is > 0 and < 31) >= 20 && fade[^1] == 0
            && frames[^1].MStat == 0 && R(0x2F01) == 0;
        failed += Check("psg: PSG_FDOUT fades the main track out and stops it", faded, string.Join(" ", fade.Take(40)));

        failed += Check("psg: the PSG plays (sample peak)", peakSong > 0.05, $"{peakSong:F3}");
        failed += Check("psg: silence when every track has ended", peakQuiet < 0.01, $"{peakQuiet:F4}");
        if (_verbose) Console.WriteLine($"  psg: output hash {hash:X16}");
        failed += Check("psg: no unimplemented routine was called", logged.Count == 0, string.Join("; ", logged));
        pce.CloseCd();
        return failed;
    }
}
