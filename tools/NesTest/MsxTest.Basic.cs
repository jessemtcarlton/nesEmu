using MsxCore;

/// <summary>
/// The built-in BIOS's MSX-BASIC: small programs in a page-2 BASIC cartridge (the header's TEXT at 8010h, INIT 0), run from
/// the tokenized form <see cref="MsxBasicText"/> makes, checked on the screen, in VRAM, in the PSG and in RAM.
/// </summary>
static partial class MsxTest
{
    /// <summary>A 16 KB BASIC cartridge at 8000h with <paramref name="source"/> as its program; a STATEMENT handler (CALL) at
    /// 8008h writes 5Ah to D800h and returns with carry clear.</summary>
    static byte[] BasicCartridge(string source, bool withCall = false)
    {
        var r = new byte[0x4000];
        r[0] = (byte)'A'; r[1] = (byte)'B';
        r[8] = 0x10; r[9] = 0x80; // TEXT 8010h
        if (withCall)
        {
            r[4] = 0x20; r[5] = 0x80; // STATEMENT 8020h
            byte[] handler = [0x3E, 0x5A, 0x32, 0x00, 0xD8, 0xB7, 0xC9]; // LD A,5Ah / LD (D800h),A / OR A / RET
            handler.CopyTo(r, 0x20);
        }
        // TEXT points at the 0 before the first line's link
        int text = 0x40;
        r[8] = (byte)(0x8000 + text); r[9] = (byte)((0x8000 + text) >> 8);
        var program = MsxBasicText.Tokenize(source, 0x8000 + text + 1);
        program.CopyTo(r, text + 1);
        return r;
    }

    /// <summary>The text screen's characters (SCREEN 0's name table at 0000h, 40 or 80 columns).</summary>
    static string ScreenText(Msx m)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < 960; i++) { byte b = m.Vdp.Vram[i]; sb.Append(b is >= 32 and < 127 ? (char)b : ' '); }
        return sb.ToString();
    }

    static Msx RunBasic(string source, int frames = 120, bool withCall = false)
    {
        var m = Machine(MsxModel.Msx1, BasicCartridge(source, withCall), "basic.rom");
        Frames(m, frames);
        return m;
    }

    static void Basic()
    {
        // the tokenizer: keywords inside names (FORI=1TO10), line numbers after GOTO, small integers as 11h-1Ah
        var t = MsxBasicText.TokenizeLine("FORI=1TO10:GOTO 100");
        Check(t.AsSpan().SequenceEqual(new byte[] { 0x82, 0x49, 0xEF, 0x12, 0xD9, 0x0F, 0x0A, 0x3A, 0x89, 0x20, 0x0E, 0x64, 0x00 }),
            "basic: FORI=1TO10:GOTO 100 tokenizes to FOR I = 1 TO 0Fh 10 : GOTO 0Eh 100");
        var p = MsxBasicText.Tokenize("20 END\n10 PRINT 1", 0x8001);
        Check(p.Length == 8 + 6 + 2 && p[2] == 10 && p[4] == 0x91 && p[10] == 20 && p[^1] == 0 && p[^2] == 0
              && (p[0] | p[1] << 8) == 0x8001 + 8 && (p[8] | p[9] << 8) == 0x8001 + 14, "basic: lines are put in number order and linked");
        var moved = MsxBasicText.Relink(MsxBasicText.Tokenize("10 A=&H1C00:REM \"\n20 DATA 1,\":\",2", 0x9001), 0x8001);
        Check(moved != null && moved.AsSpan().SequenceEqual(MsxBasicText.Tokenize("10 A=&H1C00:REM \"\n20 DATA 1,\":\",2", 0x8001)),
            "basic: a program saved at 9001h is relinked for 8001h by its bytes (a constant with a 0 byte, REM and DATA text)");
        Check(MsxBasicText.Bcd(1.5, 3).AsSpan().SequenceEqual(new byte[] { 0x41, 0x15, 0x00, 0x00 }), "basic: 1.5 is 41h 15 00 00 in BCD");

        var m = RunBasic("10 PRINT \"HELLO\";2+3*4\n20 S=0:FOR I=1 TO 10:S=S+I:NEXT:PRINT S\n30 GOSUB 100:PRINT A$;LEN(A$)\n" +
                         "40 READ X,Y$:PRINT X*2;Y$\n50 DIM B(5):B(3)=9:PRINT B(3)+B(2)\n60 STOP ON:PRINT \"GO\"\n70 END\n" +
                         "100 A$=\"AB\"+CHR$(67):RETURN\n110 DATA 7,\"Q\"");
        string s = ScreenText(m);
        Check(s.Contains("HELLO 14", StringComparison.Ordinal), "basic: PRINT of a string and 2+3*4 shows HELLO 14");
        Check(s.Contains(" 55 ", StringComparison.Ordinal), "basic: FOR I=1 TO 10 sums to 55");
        Check(s.Contains("ABC 3", StringComparison.Ordinal), "basic: GOSUB / RETURN and string concatenation give ABC, LEN 3");
        Check(s.Contains(" 14 Q", StringComparison.Ordinal), "basic: READ takes 7 and \"Q\" from DATA");
        Check(s.Contains(" 9 ", StringComparison.Ordinal), "basic: an array element is stored, the others are 0");
        Check(s.Contains("GO", StringComparison.Ordinal) && !s.Contains("Break", StringComparison.Ordinal), "basic: STOP ON switches the trap and does not stop");
        Check(s.Contains("Ok", StringComparison.Ordinal) && !s.Contains("error", StringComparison.Ordinal), $"basic: the program ends with Ok and no error ({s.Trim()[..Math.Min(60, s.Trim().Length)]})");

        // string constants are not copied into the string space: with none (CLEAR 0) the assignment still works
        m = RunBasic("10 CLEAR 0\n20 A$=\"LITERAL\":READ B$:PRINT A$;B$\n30 DATA XY");
        s = ScreenText(m);
        Check(s.Contains("LITERALXY", StringComparison.Ordinal) && !s.Contains("string space", StringComparison.Ordinal),
            "basic: A$=\"...\" and READ B$ point into the program, needing no string space");

        // SCREEN 2 PSET: point (10,10) is pattern byte 266, bit 5, colour 15 in the top nibble
        m = RunBasic("10 SCREEN 2:PSET(10,10),15\n20 GOTO 20");
        Check((m.Vdp.Vram[266] & 0x20) != 0 && m.Vdp.Vram[0x2000 + 266] >> 4 == 15,
            $"basic: SCREEN 2 PSET(10,10),15 sets pattern bit 5 of byte 266 with colour 15 ({m.Vdp.Vram[266]:X2} {m.Vdp.Vram[0x2000 + 266]:X2})");

        // PLAY "O4A" plays 440 Hz on channel A: tone period 3579545 / 32 / 440 = 254
        m = RunBasic("10 PLAY \"T120L1O4A\"\n20 GOTO 20", 30);
        int period = m.Psg.Regs[0] | (m.Psg.Regs[1] & 0x0F) << 8;
        Check(Math.Abs(period - 254) <= 1 && (m.Psg.Regs[8] & 0x0F) > 0, $"basic: PLAY \"O4A\" sets channel A to period 254 with a volume (period {period}, volume {m.Psg.Regs[8]})");

        // CALL name: the cartridge's STATEMENT handler runs with the name in PROCNM and BASIC goes on after it
        m = RunBasic("10 CALL HELLO:PRINT PEEK(&HD800)\n20 _HI:PRINT \"AFTER\"", 120, withCall: true);
        s = ScreenText(m);
        Check(m.Peek(0xD800) == 0x5A && s.Contains(" 90 ", StringComparison.Ordinal) && s.Contains("AFTER", StringComparison.Ordinal),
            $"basic: CALL HELLO and _HI run the cartridge's STATEMENT handler and go on ({m.Peek(0xD800):X2})");
        Check(m.Peek(0xFD89) == (byte)'H' && m.Peek(0xFD8A) == (byte)'I' && m.Peek(0xFD8B) == 0, "basic: the last CALL's name is in PROCNM");

        // a 32 KB cartridge with its only header in the second half: at 8000h when it points into page 2, else page 0 / 1
        var half = new byte[0x8000];
        half[0x4000] = (byte)'A'; half[0x4001] = (byte)'B'; half[0x4008] = 0x10; half[0x4009] = 0x80;
        half[0x4010] = 0x00;
        MsxBasicText.Tokenize("10 PRINT \"HALF\"", 0x8011).CopyTo(half, 0x4011);
        m = Machine(MsxModel.Msx1, half, "half.rom");
        Frames(m, 60);
        Check(m.ReadSlot(4, 0x8000) == (byte)'A' && ScreenText(m).Contains("HALF", StringComparison.Ordinal),
            "basic: a 32 KB BASIC cartridge with its header at the second half's start sits at 4000h-BFFFh and runs");
        half[0x4008] = 0; half[0x4009] = 0; half[0x4002] = 0x10; half[0x4003] = 0x40;
        m = Machine(MsxModel.Msx1, half, "half.rom");
        Check(m.ReadSlot(4, 0x4000) == (byte)'A', "basic: a 32 KB cartridge whose second-half header starts at 4010h sits at 0000h-7FFFh");

        // a cartridge whose INIT hooks H.STKE and returns, with a program too (Harryfox Yki no Maoh): the hook runs, returns, and
        // the program runs after it
        var stke = BasicCartridge("10 PRINT \"STKE\";PEEK(&HD801)");
        stke[2] = 0x30; stke[3] = 0x80; // INIT 8030h
        // the hook at 8020h (LD A,77h / LD (D801h),A, then H.ISFL's RET), copied to H.STKE by INIT (LD HL,8020h / LD DE,FEDAh /
        // LD BC,5 / LDIR / RET)
        new byte[] { 0x3E, 0x77, 0x32, 0x01, 0xD8 }.CopyTo(stke, 0x20);
        new byte[] { 0x21, 0x20, 0x80, 0x11, 0xDA, 0xFE, 0x01, 0x05, 0x00, 0xED, 0xB0, 0xC9 }.CopyTo(stke, 0x30);
        m = Machine(MsxModel.Msx1, stke, "stke.rom");
        Frames(m, 90);
        Check(ScreenText(m).Contains("STKE 119", StringComparison.Ordinal),
            $"basic: a cartridge's program runs after its INIT and its H.STKE hook return ({ScreenText(m).Trim()[..Math.Min(40, ScreenText(m).Trim().Length)]})");

        // ON ERROR GOTO a line that is not there: the error stops the program (Undefined line number), nothing escapes
        m = RunBasic("10 ON ERROR GOTO 900\n20 ERROR 5");
        Check(ScreenText(m).Contains("Undefined line number in 20", StringComparison.Ordinal),
            $"basic: ON ERROR GOTO a missing line stops with Undefined line number in 20 ({ScreenText(m).Trim()[..Math.Min(40, ScreenText(m).Trim().Length)]})");

        // a CALL nobody answers is a syntax error
        m = RunBasic("10 CALL NOBODY");
        Check(ScreenText(m).Contains("Syntax error in 10", StringComparison.Ordinal), "basic: CALL with no STATEMENT handler is Syntax error in 10");

        // the state of a running program survives a save and load
        const string counting = "10 I=I+1:IF I<2000 THEN 10\n20 PRINT \"DONE\";I";
        m = Machine(MsxModel.Msx1, BasicCartridge(counting), "basic.rom");
        Frames(m, 20);
        var state = m.SaveState();
        var n = Machine(MsxModel.Msx1, BasicCartridge(counting), "basic.rom");
        n.LoadState(state);
        Frames(n, 900);
        Check(!ScreenText(m).Contains("DONE", StringComparison.Ordinal) && ScreenText(n).Contains("DONE 2000", StringComparison.Ordinal),
            $"basic: a program saved while running finishes after the state is loaded ({ScreenText(n).Trim()[..Math.Min(40, ScreenText(n).Trim().Length)]})");

        BasicFiles();
    }

    static readonly byte[] CasMark = [0x1F, 0xA6, 0xDE, 0xBA, 0xCC, 0x13, 0x7D, 0x74];

    static void CasFile(List<byte> cas, byte kind, string name, IEnumerable<byte> data)
    {
        cas.AddRange(CasMark);
        for (int i = 0; i < 10; i++) cas.Add(kind);
        cas.AddRange(System.Text.Encoding.ASCII.GetBytes(name.PadRight(6)));
        cas.AddRange(CasMark);
        cas.AddRange(data);
    }

    /// <summary>A 720 KB FAT12 disk (2 sectors a cluster, 112 root entries, 3 sectors a FAT) with the files, one cluster each.</summary>
    static byte[] FatDisk(params (string name, byte[] data)[] files)
    {
        var d = new byte[1440 * 512];
        d[0] = 0xEB; d[1] = 0xFE; d[2] = 0x90;
        d[0x0B] = 0x00; d[0x0C] = 0x02; d[0x0D] = 2; d[0x0E] = 1; d[0x10] = 2; d[0x11] = 112;
        d[0x13] = 1440 & 0xFF; d[0x14] = 1440 >> 8; d[0x15] = 0xF9; d[0x16] = 3; d[0x18] = 9; d[0x1A] = 2;
        for (int f = 0; f < 2; f++) { int fat = (1 + 3 * f) * 512; d[fat] = 0xF9; d[fat + 1] = 0xFF; d[fat + 2] = 0xFF; }
        for (int i = 0; i < files.Length; i++)
        {
            int cluster = 2 + i;
            for (int f = 0; f < 2; f++)
            {
                int fat = (1 + 3 * f) * 512, o = fat + cluster * 3 / 2;
                if ((cluster & 1) == 0) { d[o] = 0xFF; d[o + 1] |= 0x0F; } else { d[o] |= 0xF0; d[o + 1] = 0xFF; }
            }
            int e = 7 * 512 + 32 * i;
            string n = Path.GetFileNameWithoutExtension(files[i].name).PadRight(8), x = Path.GetExtension(files[i].name).TrimStart('.').PadRight(3);
            System.Text.Encoding.ASCII.GetBytes(n + x).CopyTo(d, e);
            d[e + 26] = (byte)cluster;
            int len = files[i].data.Length;
            d[e + 28] = (byte)len; d[e + 29] = (byte)(len >> 8);
            files[i].data.CopyTo(d, (14 + (cluster - 2) * 2) * 512);
        }
        return d;
    }

    static void BasicFiles()
    {
        byte[] code = [0x3E, 0x77, 0x32, 0x00, 0xD1, 0xC9]; // LD A,77h / LD (D100h),A / RET

        // a CSAVE tape: ten D3h, the tokenized program, its links as saved from elsewhere (relinked on loading)
        var cas = new List<byte>();
        CasFile(cas, 0xD3, "PROG", MsxBasicText.Tokenize("10 PRINT \"TAPE\";6*7\n20 END", 0x9001).Concat(new byte[7]));
        var m = new Msx(MsxModel.Msx1, MsxRegion.Europe, false) { SampleRate = 44100 };
        m.Load("prog.cas", [.. cas]);
        Frames(m, 120);
        Check(ScreenText(m).Contains("TAPE 42", StringComparison.Ordinal), "basic: a CSAVE program on the tape runs from RAM (relinked)");

        // an ASCII tape (ten EAh, 256-byte blocks to 1Ah) whose program BLOADs the next file and runs it
        cas.Clear();
        var text = System.Text.Encoding.ASCII.GetBytes("10 PRINT \"ASCII\"\r\n20 BLOAD \"CAS:\",R\r\n30 PRINT PEEK(&HD100)\r\n").ToList();
        while (text.Count < 256) text.Add(0x1A);
        CasFile(cas, 0xEA, "LOADER", text);
        CasFile(cas, 0xD0, "CODE", new byte[] { 0x00, 0xD0, 0x05, 0xD0, 0x00, 0xD0 }.Concat(code));
        m = new Msx(MsxModel.Msx1, MsxRegion.Europe, false) { SampleRate = 44100 };
        m.Load("loader.cas", [.. cas]);
        Frames(m, 120);
        string s = ScreenText(m);
        Check(s.Contains("ASCII", StringComparison.Ordinal) && s.Contains(" 119 ", StringComparison.Ordinal) && m.Peek(0xD100) == 0x77,
            $"basic: an ASCII tape program runs, BLOAD\"CAS:\",R runs the next file and BASIC goes on after it ({m.Peek(0xD100):X2})");

        // a disk: AUTOEXEC.BAS (ASCII) BLOADs CODE.BIN (FEh, start, end, run) and RUNs a tokenized NEXT.BAS
        byte[] bin = [0xFE, 0x00, 0xD0, 0x05, 0xD0, 0x00, 0xD0, .. code];
        byte[] next = [0xFF, .. MsxBasicText.Tokenize("10 PRINT \"NEXT\";PEEK(&HD100)", 0x8001)];
        var disk = FatDisk(("AUTOEXEC.BAS", System.Text.Encoding.ASCII.GetBytes("10 BLOAD \"CODE.BIN\",R\r\n20 RUN \"NEXT.BAS\"\r\n\x1A")),
            ("CODE.BIN", bin), ("NEXT.BAS", next));
        m = new Msx(MsxModel.Msx1, MsxRegion.Europe, false) { SampleRate = 44100 };
        m.Load("basic.dsk", disk);
        Frames(m, 300);
        s = ScreenText(m);
        Check(s.Contains("NEXT 119", StringComparison.Ordinal), $"basic: the disk's AUTOEXEC.BAS runs, BLOAD ,R and RUN \"NEXT.BAS\" load from the disk ({s.Trim()[..Math.Min(50, s.Trim().Length)]})");
    }
}
