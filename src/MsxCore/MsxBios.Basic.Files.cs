namespace MsxCore;
using NesCore;

/// <summary>
/// BASIC programs and machine code from the tape and the disk: the tape's BASIC files (CSAVE: ten D3h, tokenized; SAVE ,A:
/// ten EAh, ASCII in 256-byte blocks to 1Ah) and BLOAD files (ten D0h), the disk's AUTOEXEC.BAS and files (a tokenized file
/// starts with FFh, an ASCII one with its first line number; a BLOAD file with FEh, start, end, run), and the statements
/// that load them (RUN "f", LOAD "f"[,R], CLOAD, BLOAD "f"[,R]). A program from a file runs in RAM from 8001h.
/// </summary>
public sealed partial class MsxBios
{
    const byte TkLoad = 0xB5, TkCload = 0x9B, TkBload = 0xCF;
    const int BasicMc = 6;

    [NonState] int _mcRet;

    /// <summary>Runs <paramref name="program"/> (tokenized, linked for 8001h) from RAM.</summary>
    void StartRamBasic(byte[] program, bool run = true)
    {
        if (_basicState == BasicOff) Initxt();
        _textSlot = _m.RamSlot;
        _m.SelectSlot(2, _m.RamSlot);
        Poke(0x8000, 0);
        for (int i = 0; i < program.Length && 0x8001 + i < 0xF000; i++) Poke(0x8001 + i, program[i]);
        PokeW(Txttab, 0x8001);
        BasicNew(0x8001 + program.Length);
        if (run) RunFrom(0x8001);
        else EndProgram(false);
    }

    /// <summary>A program file's bytes as a tokenized program for 8001h: FFh and tokens, or ASCII text; null when neither.</summary>
    static byte[]? ProgramOf(ReadOnlySpan<byte> file)
    {
        if (file.Length > 1 && file[0] == 0xFF) return MsxBasicText.Relink(file[1..]);
        if (MsxBasicText.LooksLikeAscii(file)) return MsxBasicText.Tokenize(MsxBasicText.AsciiOf(file));
        return null;
    }

    /// <summary>The disk's AUTOEXEC.BAS: run when it is a program (tokenized or ASCII).</summary>
    internal bool StartDiskBasic(byte[] file)
    {
        var program = ProgramOf(file);
        if (program == null) return false;
        StartRamBasic(program);
        return true;
    }

    // ------------------------------------------------------------------ the tape

    /// <summary>The tape's next file of a kind ('B' tokenized BASIC, 'A' ASCII, 'M' BLOAD) named <paramref name="name"/> (empty:
    /// any), its data; null at the end of the tape. Files of other kinds or names are passed over, as the BIOS does ("Skip:").</summary>
    byte[]? TapeFile(char kind, string name, out char found)
    {
        found = ' ';
        var t = _m.Tape;
        if (!t.Inserted) return null;
        while (t.NextHeader())
        {
            var head = t.ReadBlock();
            if (head.Length < 16) continue;
            byte k = head[0];
            bool same = true;
            for (int i = 1; i < 10; i++) same &= head[i] == k;
            if (!same || k is not (0xD3 or 0xEA or 0xD0)) continue;
            string n = System.Text.Encoding.Latin1.GetString(head, 10, 6).TrimEnd();
            char got = k == 0xD3 ? 'B' : k == 0xEA ? 'A' : 'M';
            bool wanted = (got == kind || kind == 'P' && got is 'A' or 'B') && (name.Length == 0 || n == name);
            if (!wanted) continue;
            found = got;
            if (!t.NextHeader()) return null;
            if (got != 'A') { t.Motor = false; return t.ReadBlock(); }
            // ASCII: 256-byte blocks until the end mark
            var all = new List<byte>();
            while (true)
            {
                var block = t.ReadBlock();
                int end = Array.IndexOf(block, (byte)0x1A);
                all.AddRange(end >= 0 ? block.AsSpan(0, end) : block);
                if (end >= 0 || !t.NextHeader()) break;
            }
            t.Motor = false;
            return [.. all];
        }
        return null;
    }

    /// <summary>At the start, with nothing else to run: the tape's first file, a BASIC program (run) or machine code (BLOAD ,R).
    /// False when there is no tape or no such file.</summary>
    bool TryStartTapeBasic()
    {
        var t = _m.Tape;
        if (!t.Inserted) return false;
        int at = t.Position;
        // the first file decides, as RUN"CAS:" or BLOAD"CAS:",R typed for it would
        if (!t.NextHeader()) return false;
        var head = t.ReadBlock();
        t.Position = at;
        if (head.Length < 10) return false;
        if (head[0] == 0xD0) return false; // machine code: the BLOAD start
        var data = TapeFile('P', "", out char kind);
        if (data == null) return false;
        var program = kind == 'B' ? MsxBasicText.Relink(data) : MsxBasicText.Tokenize(MsxBasicText.AsciiOf(data));
        if (program == null) return false;
        StartRamBasic(program);
        return true;
    }

    // ------------------------------------------------------------------ the statements

    /// <summary>A file name argument: the device ("CAS:", "A:".."H:") and the name.</summary>
    (bool tape, string name) FileArg()
    {
        string spec = AtEnd() || Cur() == (byte)',' ? "" : Str();
        bool tape = spec.StartsWith("CAS:", StringComparison.OrdinalIgnoreCase) || !_m.Disk.Present;
        if (spec.StartsWith("CAS:", StringComparison.OrdinalIgnoreCase)) spec = spec[4..];
        else if (spec.Length >= 2 && spec[1] == ':') spec = spec[2..];
        return (tape, spec.Trim());
    }

    /// <summary>A disk file's bytes: the name as given, then with .BAS (unverified: the extension Disk BASIC adds).</summary>
    byte[]? DiskFile(string name, bool program)
    {
        if (!_m.Disk.Present || name.Length == 0) return null;
        return _m.Disk.Dos.ReadWholeFile(name) ?? (program && !name.Contains('.', StringComparison.Ordinal) ? _m.Disk.Dos.ReadWholeFile(name + ".BAS") : null);
    }

    /// <summary>RUN "f" / LOAD "f"[,R] / CLOAD ["f"]: a program from the tape or the disk replaces this one.</summary>
    void LoadProgram(bool run, bool cload = false)
    {
        var (tape, name) = FileArg();
        if (Accept((byte)',')) { if ((Cur() & 0xDF) == 'R') { _txt++; run = true; } }
        byte[]? program;
        if (tape || cload)
        {
            var data = TapeFile(cload ? 'B' : 'P', name, out char kind);
            if (data == null) throw Err(53); // File not found (the real machine waits for the tape)
            program = kind == 'B' ? MsxBasicText.Relink(data) : MsxBasicText.Tokenize(MsxBasicText.AsciiOf(data));
        }
        else
        {
            var file = DiskFile(name, true) ?? throw Err(53);
            program = ProgramOf(file);
        }
        if (program == null) throw Err(2);
        StartRamBasic(program, run);
    }

    /// <summary>BLOAD "f"[,R][,offset]: machine code to where its header says (plus the offset); ,R runs it and BASIC goes on
    /// when it returns.</summary>
    void Bload()
    {
        var (tape, name) = FileArg();
        bool run = false;
        int offset = 0;
        while (Accept((byte)','))
        {
            if ((Cur() & 0xDF) == 'R') { _txt++; run = true; }
            else offset = (int)Num();
        }
        int start, end, exec;
        ReadOnlySpan<byte> bytes;
        if (tape)
        {
            var data = TapeFile('M', name, out _) ?? throw Err(53);
            if (data.Length < 6) throw Err(53);
            start = data[0] | data[1] << 8; end = data[2] | data[3] << 8; exec = data[4] | data[5] << 8;
            bytes = data.AsSpan(6);
        }
        else
        {
            var file = DiskFile(name, false) ?? throw Err(53);
            if (file.Length < 7 || file[0] != 0xFE) throw Err(61); // Bad file mode (unverified: the error the original gives)
            start = file[1] | file[2] << 8; end = file[3] | file[4] << 8; exec = file[5] | file[6] << 8;
            bytes = file.AsSpan(7);
        }
        start = (start + offset) & 0xFFFF; end = (end + offset) & 0xFFFF; exec = (exec + offset) & 0xFFFF;
        for (int a = start, i = 0; a <= end && i < bytes.Length; a++, i++) Poke(a, bytes[i]);
        Cost(20 * Math.Max(0, end - start));
        if (!run) return;
        // the code runs with BASIC's page 2 (RAM or the cartridge) as it is
        Cpu.SP = (ushort)(PeekW(Stktop) & 0xFFFE);
        Push(_mcRet);
        _basicState = BasicMc;
        Cpu.Iff1 = Cpu.Iff2 = true;
        Cpu.PC = (ushort)exec;
    }

    /// <summary>The machine code of BLOAD ,R returned: BASIC goes on after the statement.</summary>
    void McReturn()
    {
        if (_basicState != BasicMc) { Cpu.PC = (ushort)_idle; return; }
        _basicState = BasicRun;
        Cpu.Iff1 = Cpu.Iff2 = true;
        Cpu.PC = (ushort)_basLoop;
        if (_textSlot >= 0) _m.SelectSlot(2, _textSlot);
    }
}
