using System.Text;
using NesCore;

namespace MsxCore;

/// <summary>
/// BeamRacer DOS: the MSX-DOS system calls (MSX2 Technical Handbook chapter 3, "System calls": the CP/M-style FCB file
/// functions, console I/O, the logical sector calls) in C# at F37Dh (DISK-BASIC's entry) and, when a program is started from
/// the disk, at 0005h with all four pages RAM, FAT12 on the disk image (the boot sector's layout), and a start-up that runs the
/// disk's program without MSXDOS.SYS and COMMAND.COM: the first command of AUTOEXEC.BAT, else the disk's only .COM file. The
/// inter-slot entries of page 0 (RDSLT 000Ch, WRSLT 0014h, CALSLT 001Ch, ENASLT 0024h, CALLF 0030h) go to the BIOS's
/// routines; the interrupt at 0038h goes to the BIOS's handler through a page 3 stub. BASIC disks (AUTOEXEC.BAS) need BASIC,
/// which BeamRacer does not have: their screen says so.
/// </summary>
public sealed class MsxDos
{
    [NonState] readonly Msx _m;
    [NonState] readonly MsxDiskInterface _disk;
    /// <summary>A program runs under DOS (page 0 is RAM with the DOS entries).</summary>
    public bool DosMode;
    int _dma = 0x80;
    int _searchIndex;
    byte[] _searchFcb = new byte[12];
    int _defaultDrive;
    bool _verify;

    public const int Entry = 0xF37D;
    /// <summary>The page 3 stubs above the programs' memory (0006h): the system call's jump, the interrupt handler's (0038h in
    /// DOS), the console wait loop and the end of a program.</summary>
    const int TpaTop = 0xF2E0, IntStub = 0xF2F0, WaitStub = 0xF308, ExitStub = 0xF310;

    public MsxDos(Msx machine, MsxDiskInterface disk) { _m = machine; _disk = disk; }

    public void PowerOn() { DosMode = false; _dma = 0x80; _searchIndex = 0; _defaultDrive = 0; _verify = false; }
    public void DiskChanged() => _searchIndex = 0;

    Z80Core.Z80 Cpu => _m.Cpu;
    byte Peek(int a) => _m.Read((ushort)a);
    void Poke(int a, byte v) => _m.Write((ushort)a, v);
    int PeekW(int a) => Peek(a) | Peek(a + 1) << 8;
    void PokeW(int a, int v) { Poke(a, (byte)v); Poke(a + 1, (byte)(v >> 8)); }
    ushort Pop() { ushort v = (ushort)PeekW(Cpu.SP); Cpu.SP += 2; return v; }
    void Push(int v) { Cpu.SP -= 2; PokeW(Cpu.SP, v); }

    /// <summary>F37Dh holds a RET (the call runs in C# when the CPU gets there).</summary>
    public void InstallEntry()
    {
        Poke(Entry, 0xC9);
        // the wait loop: EI, HALT, back to the entry with the registers as they were
        byte[] wait = [0xFB, 0x76, 0xC3, Entry & 0xFF, Entry >> 8];
        for (int i = 0; i < wait.Length; i++) Poke(WaitStub + i, wait[i]);
        byte[] exit = [0xF3, 0x76, 0x18, 0xFD];
        for (int i = 0; i < exit.Length; i++) Poke(ExitStub + i, exit[i]);
    }

    /// <summary>The CPU is about to execute <paramref name="pc"/>: runs a DOS routine there; false when there is none.</summary>
    public bool Trap(ushort pc)
    {
        if (pc == Entry) { if (Call()) Cpu.PC = Pop(); return true; }
        if (!DosMode || pc >= 0x40 || _m.SlotOfPage(0) != _m.RamSlot) return false;
        switch (pc)
        {
            case 0x0000: Exit(); return true;
            case 0x0005: if (Call()) Cpu.PC = Pop(); return true;
            case 0x000C: case 0x0014: case 0x001C: case 0x0024: case 0x0030:
                _m.Bios.DosSlotCall(pc);
                return true;
        }
        return false;
    }

    void Exit()
    {
        DosMode = false;
        Cpu.PC = ExitStub;
    }

    // ------------------------------------------------------------------ the disk's layout

    public readonly record struct DiskLayout(int Media, int SecPerCluster, int Reserved, int Fats, int DirEntries, int SecPerFat,
        int TotalSectors, int DirStart, int DataStart, int Clusters);

    public DiskLayout Layout()
    {
        Span<byte> b = stackalloc byte[512];
        int spc = 2, res = 1, fats = 2, dir = 112, spf = 3, total = 1440, media = 0xF9;
        if (_disk.ReadSector(0, b) && b[0] is 0xEB or 0xE9 && (b[0x0B] | b[0x0C] << 8) == 512 && b[0x0D] is 1 or 2 or 4 or 8)
        {
            spc = b[0x0D]; res = Math.Max(1, b[0x0E] | b[0x0F] << 8); fats = Math.Clamp((int)b[0x10], 1, 2);
            dir = Math.Clamp(b[0x11] | b[0x12] << 8, 16, 512); total = b[0x13] | b[0x14] << 8; media = b[0x15];
            spf = Math.Clamp(b[0x16] | b[0x17] << 8, 1, 12);
        }
        else if (_disk.ReadSector(1, b))
        {
            // no boot sector: the FAT's ID byte says the format (Table 3.1)
            media = b[0];
            (spf, total) = media switch { 0xF8 => (2, 720), 0xFA => (1, 640), 0xFB => (2, 1280), _ => (3, 1440) };
            if (media == 0xF8 || media == 0xFA) { dir = 112; }
        }
        int dirStart = res + fats * spf;
        int dataStart = dirStart + (dir * 32 + 511) / 512;
        int clusters = Math.Max(0, (total - dataStart) / spc);
        return new(media, spc, res, fats, dir, spf, total, dirStart, dataStart, clusters);
    }

    byte[] ReadFat(in DiskLayout g)
    {
        var fat = new byte[g.SecPerFat * 512];
        for (int i = 0; i < g.SecPerFat; i++) _disk.ReadSector(g.Reserved + i, fat.AsSpan(i * 512, 512));
        return fat;
    }

    void WriteFat(in DiskLayout g, byte[] fat)
    {
        for (int f = 0; f < g.Fats; f++)
            for (int i = 0; i < g.SecPerFat; i++) _disk.WriteSector(g.Reserved + f * g.SecPerFat + i, fat.AsSpan(i * 512, 512));
    }

    static int FatEntry(byte[] fat, int n)
    {
        int o = n * 3 / 2;
        if (o + 1 >= fat.Length) return 0xFFF;
        int v = fat[o] | fat[o + 1] << 8;
        return (n & 1) != 0 ? v >> 4 : v & 0xFFF;
    }

    static void SetFatEntry(byte[] fat, int n, int v)
    {
        int o = n * 3 / 2;
        if (o + 1 >= fat.Length) return;
        if ((n & 1) != 0) { fat[o] = (byte)((fat[o] & 0x0F) | (v << 4)); fat[o + 1] = (byte)(v >> 4); }
        else { fat[o] = (byte)v; fat[o + 1] = (byte)((fat[o + 1] & 0xF0) | ((v >> 8) & 0x0F)); }
    }

    /// <summary>The directory's entries (index, 32 bytes).</summary>
    IEnumerable<(int index, byte[] entry)> Directory(DiskLayout g)
    {
        var s = new byte[512];
        for (int i = 0; i < g.DirEntries; i++)
        {
            if (i % 16 == 0 && !_disk.ReadSector(g.DirStart + i / 16, s)) yield break;
            var e = s.AsSpan((i % 16) * 32, 32).ToArray();
            if (e[0] == 0) yield break;
            if (e[0] == 0xE5 || (e[11] & 0x08) != 0) continue;
            yield return (i, e);
        }
    }

    void WriteDirEntry(DiskLayout g, int index, ReadOnlySpan<byte> e)
    {
        var s = new byte[512];
        int sec = g.DirStart + index / 16;
        if (!_disk.ReadSector(sec, s)) return;
        e[..32].CopyTo(s.AsSpan((index % 16) * 32));
        _disk.WriteSector(sec, s);
    }

    static bool NameMatches(ReadOnlySpan<byte> pattern, ReadOnlySpan<byte> name)
    {
        for (int i = 0; i < 11; i++)
        {
            byte p = pattern[i];
            if (p == '?') continue;
            if (char.ToUpperInvariant((char)p) != char.ToUpperInvariant((char)name[i])) return false;
        }
        return true;
    }

    (int index, byte[] entry)? Find(ReadOnlySpan<byte> name11)
    {
        var g = Layout();
        var copy = name11.ToArray();
        foreach (var d in Directory(g))
            if ((d.entry[11] & 0x10) == 0 && NameMatches(copy, d.entry)) return d;
        return null;
    }

    /// <summary>Reads <paramref name="dst"/>.Length bytes of a file starting at byte <paramref name="offset"/>.</summary>
    int ReadFile(int firstCluster, int size, int offset, Span<byte> dst)
    {
        var g = Layout();
        var fat = ReadFat(g);
        int clusterBytes = g.SecPerCluster * 512;
        int n = Math.Max(0, Math.Min(dst.Length, size - offset));
        int done = 0;
        int c = firstCluster;
        for (int skip = offset / clusterBytes; skip > 0 && c is >= 2 and < 0xFF0; skip--) c = FatEntry(fat, c);
        int inCluster = offset % clusterBytes;
        var sec = new byte[512];
        int guard = 4096;
        while (done < n && c is >= 2 and < 0xFF0 && guard-- > 0)
        {
            int first = g.DataStart + (c - 2) * g.SecPerCluster;
            while (inCluster < clusterBytes && done < n)
            {
                if (!_disk.ReadSector(first + inCluster / 512, sec)) return done;
                int o = inCluster % 512, k = Math.Min(512 - o, n - done);
                sec.AsSpan(o, k).CopyTo(dst[done..]);
                done += k; inCluster += k;
            }
            inCluster = 0;
            c = FatEntry(fat, c);
        }
        return done;
    }

    /// <summary>Writes bytes into a file at <paramref name="offset"/>, growing its cluster chain; returns the (new) first cluster
    /// or -1 when the disk is full or protected.</summary>
    int WriteFile(int firstCluster, int offset, ReadOnlySpan<byte> src)
    {
        var g = Layout();
        var fat = ReadFat(g);
        int clusterBytes = g.SecPerCluster * 512;
        int Allocate(int after)
        {
            for (int k = 2; k < g.Clusters + 2; k++)
                if (FatEntry(fat, k) == 0)
                {
                    SetFatEntry(fat, k, 0xFFF);
                    if (after >= 2) SetFatEntry(fat, after, k);
                    return k;
                }
            return -1;
        }
        if (firstCluster < 2) { firstCluster = Allocate(-1); if (firstCluster < 0) return -1; }
        int c = firstCluster;
        for (int skip = offset / clusterBytes; skip > 0; skip--)
        {
            int next = FatEntry(fat, c);
            if (next is < 2 or >= 0xFF0) { next = Allocate(c); if (next < 0) return -1; }
            c = next;
        }
        int inCluster = offset % clusterBytes, done = 0;
        var sec = new byte[512];
        while (done < src.Length)
        {
            int first = g.DataStart + (c - 2) * g.SecPerCluster;
            while (inCluster < clusterBytes && done < src.Length)
            {
                int sn = first + inCluster / 512;
                _disk.ReadSector(sn, sec);
                int o = inCluster % 512, k = Math.Min(512 - o, src.Length - done);
                src.Slice(done, k).CopyTo(sec.AsSpan(o));
                if (!_disk.WriteSector(sn, sec)) return -1;
                done += k; inCluster += k;
            }
            inCluster = 0;
            if (done < src.Length)
            {
                int next = FatEntry(fat, c);
                if (next is < 2 or >= 0xFF0) { next = Allocate(c); if (next < 0) return -1; }
                c = next;
            }
        }
        WriteFat(g, fat);
        return firstCluster;
    }

    /// <summary>A whole file of the disk by its name ("NAME.EXT"); null when it is not there.</summary>
    public byte[]? ReadWholeFile(string name)
    {
        if (Find(Name11(name)) is not { } f) return null;
        int size = f.entry[28] | f.entry[29] << 8 | f.entry[30] << 16;
        int cluster = f.entry[26] | f.entry[27] << 8;
        var data = new byte[Math.Min(size, 0x10000)];
        int got = ReadFile(cluster, data.Length, 0, data);
        return got == data.Length ? data : data[..got];
    }

    // ------------------------------------------------------------------ the start

    /// <summary>After the boot: the disk's program under DOS, or the screen that says what the disk needs.</summary>
    public void Start()
    {
        string? program = AutoexecProgram() ?? OnlyCom();
        var bios = _m.Bios;
        if (program == null)
        {
            // AUTOEXEC.BAS runs in the built-in BASIC
            if (ReadWholeFile("AUTOEXEC.BAS") is { } auto && bios.StartDiskBasic(auto)) return;
            bios.DiskScreen(HasBas() ? "This disk has BASIC programs and no\r\nAUTOEXEC.BAS to start one." : "There is no program to start on\r\nthis disk.");
            return;
        }
        var f = Find(Name11(program));
        if (f is not { } file) { bios.DiskScreen($"{program} is not on the disk."); return; }
        int size = file.entry[28] | file.entry[29] << 8 | file.entry[30] << 16;
        int cluster = file.entry[26] | file.entry[27] << 8;
        size = Math.Min(size, TpaTop - 0x100 - 0x200);
        var code = new byte[size];
        int got = ReadFile(cluster, size, 0, code);
        // all four pages RAM; page 0 with the DOS entries
        for (int p = 0; p < 4; p++) _m.SelectSlot(p, _m.RamSlot);
        bios.SyncSlots();
        for (int i = 0; i < 0x100; i++) Poke(i, 0);
        Poke(0x0000, 0xC9);
        Poke(0x0005, 0xC3); PokeW(0x0006, TpaTop);
        Poke(TpaTop, 0xC3); PokeW(TpaTop + 1, Entry);
        foreach (int at in new[] { 0x000C, 0x0014, 0x001C, 0x0024, 0x0030 }) Poke(at, 0xC9);
        // the interrupt: to the BIOS's handler in slot 0 through the page 3 stub
        Poke(0x0038, 0xC3); PokeW(0x0039, IntStub);
        byte[] stub =
        [
            0xF5,             // PUSH AF
            0xDB, 0xA8,       // IN A,(A8h)
            0xF5,             // PUSH AF
            0xE6, 0xFC,       // AND FCh: page 0 to slot 0
            0xD3, 0xA8,       // OUT (A8h),A
            0xCD, 0x38, 0x00, // CALL 0038h (the BIOS's handler ends with EI / RET)
            0xF3,             // DI
            0xF1,             // POP AF
            0xD3, 0xA8,       // OUT (A8h),A
            0xF1,             // POP AF
            0xFB, 0xC9,       // EI / RET
        ];
        for (int i = 0; i < stub.Length; i++) Poke(IntStub + i, stub[i]);
        // the default FCB and the command line (empty)
        for (int i = 0; i < 11; i++) { Poke(0x5D + i, 0x20); Poke(0x6D + i, 0x20); }
        Poke(0x80, 0);
        for (int i = 0; i < got; i++) Poke(0x100 + i, code[i]);
        _dma = 0x80;
        DosMode = true;
        Cpu.SP = TpaTop;
        Push(0x0000);
        Cpu.PC = 0x0100;
        Cpu.Iff1 = Cpu.Iff2 = true;
    }

    static byte[] Name11(string name)
    {
        var r = new byte[11];
        Array.Fill(r, (byte)' ');
        string n = name.Trim().ToUpperInvariant();
        int dot = n.LastIndexOf('.');
        string b = dot >= 0 ? n[..dot] : n, e = dot >= 0 ? n[(dot + 1)..] : "";
        for (int i = 0; i < Math.Min(8, b.Length); i++) r[i] = (byte)b[i];
        for (int i = 0; i < Math.Min(3, e.Length); i++) r[8 + i] = (byte)e[i];
        return r;
    }

    /// <summary>The first command of AUTOEXEC.BAT that is a .COM file on the disk.</summary>
    string? AutoexecProgram()
    {
        if (Find(Name11("AUTOEXEC.BAT")) is not { } f) return null;
        int size = Math.Min(f.entry[28] | f.entry[29] << 8, 4096);
        var text = new byte[size];
        int n = ReadFile(f.entry[26] | f.entry[27] << 8, size, 0, text);
        foreach (var raw in Encoding.ASCII.GetString(text, 0, n).Split('\r', '\n', (char)0x1A))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            string cmd = line.Split(' ', '\t')[0];
            if (cmd.Length > 2 && cmd[1] == ':') cmd = cmd[2..];
            string com = cmd.Contains('.', StringComparison.Ordinal) ? cmd : cmd + ".COM";
            if (com.EndsWith(".COM", StringComparison.OrdinalIgnoreCase) && Find(Name11(com)) != null) return com;
        }
        return null;
    }

    string? OnlyCom()
    {
        string? found = null;
        var g = Layout();
        foreach (var d in Directory(g))
        {
            string ext = Encoding.ASCII.GetString(d.entry, 8, 3);
            string name = Encoding.ASCII.GetString(d.entry, 0, 8).TrimEnd();
            if (ext != "COM" || name is "COMMAND" or "MSXDOS") continue;
            if (found != null) return null;
            found = name + ".COM";
        }
        return found;
    }

    bool HasBas()
    {
        foreach (var d in Directory(Layout())) if (Encoding.ASCII.GetString(d.entry, 8, 3) == "BAS") return true;
        return false;
    }

    // ------------------------------------------------------------------ the system calls

    /// <summary>One system call (function C). False when it has to wait (the CPU goes to the wait loop and comes back).</summary>
    bool Call()
    {
        Cpu.Cycles += 300;
        int fn = Cpu.C;
        switch (fn)
        {
            case 0x00: Exit(); return false;
            case 0x01: case 0x07: case 0x08:
                {
                    if (!_m.Bios.KeyWaiting) return Wait();
                    byte k = _m.Bios.TakeKey();
                    if (fn == 0x01) _m.Bios.PutChar(k);
                    Cpu.A = Cpu.L = k;
                    return true;
                }
            case 0x02: _m.Bios.PutChar(Cpu.E); return true;
            case 0x03: Cpu.A = 0x1A; return true;
            case 0x04: case 0x05: return true;
            case 0x06:
                if (Cpu.E == 0xFF) Cpu.A = _m.Bios.KeyWaiting ? _m.Bios.TakeKey() : (byte)0;
                else _m.Bios.PutChar(Cpu.E);
                return true;
            case 0x09:
                for (int a = Cpu.DE, guard = 0; guard < 4096; a++, guard++) { byte c = Peek(a); if (c == '$') break; _m.Bios.PutChar(c); }
                return true;
            case 0x0A: return BufferedInput();
            case 0x0B: Cpu.A = Cpu.L = _m.Bios.KeyWaiting ? (byte)0xFF : (byte)0; return true;
            case 0x0C: Cpu.HL = 0x0022; Cpu.A = 0x22; Cpu.B = 0; return true;
            case 0x0D: _dma = 0x80; return true;
            case 0x0E: _defaultDrive = Cpu.E == 0 ? 0 : _defaultDrive; Cpu.A = 1; return true;
            case 0x0F: Result(Open(Cpu.DE)); return true;
            case 0x10: Result(Close(Cpu.DE)); return true;
            case 0x11: _searchIndex = 0; ReadFcbName(Cpu.DE, _searchFcb); Result(Search()); return true;
            case 0x12: Result(Search()); return true;
            case 0x13: Result(Delete(Cpu.DE)); return true;
            case 0x14: Result(Sequential(Cpu.DE, false)); return true;
            case 0x15: Result(Sequential(Cpu.DE, true)); return true;
            case 0x16: Result(Create(Cpu.DE)); return true;
            case 0x17: Result(0xFF); return true;
            case 0x18: Cpu.HL = 1; return true;
            case 0x19: Cpu.A = (byte)_defaultDrive; return true;
            case 0x1A: _dma = Cpu.DE; return true;
            case 0x1B:
                {
                    var g = Layout();
                    Cpu.A = (byte)g.SecPerCluster; Cpu.BC = 512; Cpu.DE = (ushort)g.Clusters; Cpu.HL = (ushort)FreeClusters(g);
                    return true;
                }
            case 0x21: case 0x22: Result(RandomRecord(Cpu.DE, fn == 0x22)); return true;
            case 0x23: Result(FileSize(Cpu.DE)); return true;
            case 0x24: SetRandom(Cpu.DE); return true;
            case 0x26: case 0x28: Result(RandomBlock(Cpu.DE, Cpu.HL, true)); return true;
            case 0x27: Result(RandomBlock(Cpu.DE, Cpu.HL, false)); return true;
            case 0x2A:
                Cpu.HL = 2000; Cpu.D = 1; Cpu.E = 1; Cpu.A = 6; return true;
            case 0x2B: case 0x2D: Cpu.A = 0; return true;
            case 0x2C: Cpu.H = 0; Cpu.L = 0; Cpu.D = 0; Cpu.E = 0; return true;
            case 0x2E: _verify = Cpu.E != 0; return true;
            case 0x2F: case 0x30: Result(Sectors(fn == 0x30)); return true;
            default: Cpu.A = 0xFF; Cpu.L = 0xFF; return true;
        }
    }

    void Result(int a) { Cpu.A = (byte)a; Cpu.L = (byte)a; }

    bool Wait()
    {
        // the call again after an interrupt (the key scan fills the buffer); the caller's return address stays on the stack
        Cpu.PC = WaitStub;
        return false;
    }

    int _lineLength;

    bool BufferedInput()
    {
        int buf = Cpu.DE, max = Math.Max(1, (int)Peek(buf));
        while (_m.Bios.KeyWaiting)
        {
            byte c = _m.Bios.TakeKey();
            if (c == 0x0D) { Poke(buf + 1, (byte)_lineLength); _lineLength = 0; _m.Bios.PutChar(0x0D); return true; }
            if (c == 0x08) { if (_lineLength > 0) { _lineLength--; _m.Bios.PutChar(8); _m.Bios.PutChar(0x20); _m.Bios.PutChar(8); } continue; }
            if (c < 0x20 || _lineLength >= max) continue;
            Poke(buf + 2 + _lineLength++, c);
            _m.Bios.PutChar(c);
        }
        return Wait();
    }

    void ReadFcbName(int fcb, byte[] name)
    {
        for (int i = 0; i < 11; i++) name[i] = Peek(fcb + 1 + i);
        name[11] = Peek(fcb);
    }

    int Search()
    {
        var g = Layout();
        foreach (var d in Directory(g))
        {
            if (d.index < _searchIndex) continue;
            if ((d.entry[11] & 0x02) != 0 || !NameMatches(_searchFcb, d.entry)) continue;
            _searchIndex = d.index + 1;
            // the directory entry in FCB form at the DMA: drive byte, then the entry
            Poke(_dma, 1);
            for (int i = 0; i < 32; i++) Poke(_dma + 1 + i, d.entry[i]);
            return 0;
        }
        _searchIndex = int.MaxValue;
        return 0xFF;
    }

    int Open(int fcb)
    {
        var name = new byte[11];
        for (int i = 0; i < 11; i++) name[i] = Peek(fcb + 1 + i);
        if (Find(name) is not { } f) return 0xFF;
        LoadFcb(fcb, f.index, f.entry);
        return 0;
    }

    void LoadFcb(int fcb, int index, byte[] e)
    {
        for (int i = 0; i < 11; i++) Poke(fcb + 1 + i, e[i]);
        PokeW(fcb + 12, 0);             // current block
        PokeW(fcb + 14, 128);           // record size
        for (int i = 0; i < 4; i++) Poke(fcb + 16 + i, e[28 + i]);
        Poke(fcb + 20, e[24]); Poke(fcb + 21, e[25]);
        Poke(fcb + 22, e[22]); Poke(fcb + 23, e[23]);
        Poke(fcb + 24, 0x40);
        Poke(fcb + 25, (byte)index);
        Poke(fcb + 26, e[26]); Poke(fcb + 27, e[27]);
        PokeW(fcb + 28, e[26] | e[27] << 8);
        PokeW(fcb + 30, 0);
        Poke(fcb + 32, 0);
    }

    int FcbSize(int fcb) => Peek(fcb + 16) | Peek(fcb + 17) << 8 | Peek(fcb + 18) << 16 | Peek(fcb + 19) << 24;
    int FcbCluster(int fcb) => Peek(fcb + 26) | Peek(fcb + 27) << 8;

    int Close(int fcb)
    {
        // the size and first cluster back into the directory entry
        var g = Layout();
        int index = Peek(fcb + 25);
        foreach (var d in Directory(g))
        {
            if (d.index != index) continue;
            var e = d.entry;
            for (int i = 0; i < 4; i++) e[28 + i] = Peek(fcb + 16 + i);
            e[26] = Peek(fcb + 26); e[27] = Peek(fcb + 27);
            if (_disk.ReadSector(0, new byte[512])) WriteDirEntry(g, index, e);
            return 0;
        }
        return 0;
    }

    int Create(int fcb)
    {
        var name = new byte[11];
        for (int i = 0; i < 11; i++) name[i] = Peek(fcb + 1 + i);
        if (Find(name) is { } existing) { LoadFcb(fcb, existing.index, existing.entry); return 0; }
        var g = Layout();
        var s = new byte[512];
        for (int i = 0; i < g.DirEntries; i++)
        {
            if (i % 16 == 0 && !_disk.ReadSector(g.DirStart + i / 16, s)) return 0xFF;
            byte first = s[(i % 16) * 32];
            if (first is not (0 or 0xE5)) continue;
            var e = new byte[32];
            name.CopyTo(e, 0);
            e[11] = 0x20;
            WriteDirEntry(g, i, e);
            LoadFcb(fcb, i, e);
            return 0;
        }
        return 0xFF;
    }

    int Delete(int fcb)
    {
        var name = new byte[11];
        for (int i = 0; i < 11; i++) name[i] = Peek(fcb + 1 + i);
        var g = Layout();
        var fat = ReadFat(g);
        bool any = false;
        foreach (var d in Directory(g).ToList())
        {
            if (!NameMatches(name, d.entry)) continue;
            int c = d.entry[26] | d.entry[27] << 8;
            for (int guard = 0; c is >= 2 and < 0xFF0 && guard < 4096; guard++) { int n = FatEntry(fat, c); SetFatEntry(fat, c, 0); c = n; }
            d.entry[0] = 0xE5;
            WriteDirEntry(g, d.index, d.entry);
            any = true;
        }
        if (any) WriteFat(g, fat);
        return any ? 0 : 0xFF;
    }

    /// <summary>Sequential read / write (14h / 15h): 128-byte records at the current block and record.</summary>
    int Sequential(int fcb, bool write)
    {
        int rec = PeekW(fcb + 12) * 128 + Peek(fcb + 32);
        int r = Transfer(fcb, rec * 128, 128, _dma, write, true);
        rec++;
        PokeW(fcb + 12, rec / 128);
        Poke(fcb + 32, (byte)(rec % 128));
        return r;
    }

    /// <summary>Random read / write (21h / 22h): the 128-byte record the random record field names.</summary>
    int RandomRecord(int fcb, bool write)
    {
        int rec = Peek(fcb + 33) | Peek(fcb + 34) << 8 | Peek(fcb + 35) << 16;
        PokeW(fcb + 12, rec / 128);
        Poke(fcb + 32, (byte)(rec % 128));
        return Transfer(fcb, rec * 128, 128, _dma, write, true);
    }

    /// <summary>Random block read / write (27h / 26h): HL records of the FCB's record size from the random record; HL = records
    /// done, the random record advanced.</summary>
    int RandomBlock(int fcb, int count, bool write)
    {
        int size = PeekW(fcb + 14);
        if (size == 0) size = 128;
        int rec = Peek(fcb + 33) | Peek(fcb + 34) << 8 | Peek(fcb + 35) << 16 | (size < 64 ? Peek(fcb + 36) << 24 : 0);
        long start = (long)rec * size, bytes = (long)count * size;
        if (start > 0xFFFFFF || bytes > 0x10000) return 0xFF;
        int fileSize = FcbSize(fcb);
        int n = (int)bytes;
        if (!write && start + n > fileSize) n = (int)Math.Max(0, fileSize - start);
        int r = Transfer(fcb, (int)start, n, _dma, write, false);
        int doneRecords = write ? count : (n + size - 1) / size;
        rec += doneRecords;
        Poke(fcb + 33, (byte)rec); Poke(fcb + 34, (byte)(rec >> 8)); Poke(fcb + 35, (byte)(rec >> 16));
        if (size < 64) Poke(fcb + 36, (byte)(rec >> 24));
        Cpu.HL = (ushort)doneRecords;
        return write ? r : (doneRecords < count || n == 0 ? 1 : r);
    }

    /// <summary>Moves bytes between the file and memory; reads past the end pad a record with zeros (1 when nothing was read).</summary>
    int Transfer(int fcb, int offset, int n, int mem, bool write, bool record)
    {
        int size = FcbSize(fcb);
        if (write)
        {
            var data = new byte[n];
            for (int i = 0; i < n; i++) data[i] = Peek((mem + i) & 0xFFFF);
            int first = WriteFile(FcbCluster(fcb), offset, data);
            if (first < 0) return 2;
            Poke(fcb + 26, (byte)first); Poke(fcb + 27, (byte)(first >> 8));
            int end = offset + n;
            if (end > size) { Poke(fcb + 16, (byte)end); Poke(fcb + 17, (byte)(end >> 8)); Poke(fcb + 18, (byte)(end >> 16)); Poke(fcb + 19, 0); }
            Cpu.Cycles += n * 20;
            return 0;
        }
        if (offset >= size) return 1;
        var buf = new byte[n];
        int got = ReadFile(FcbCluster(fcb), size, offset, buf);
        for (int i = 0; i < n; i++) Poke((mem + i) & 0xFFFF, i < got ? buf[i] : (byte)0);
        Cpu.Cycles += n * 20;
        return record || got > 0 ? 0 : 1;
    }

    int FileSize(int fcb)
    {
        var name = new byte[11];
        for (int i = 0; i < 11; i++) name[i] = Peek(fcb + 1 + i);
        if (Find(name) is not { } f) return 0xFF;
        int size = f.entry[28] | f.entry[29] << 8 | f.entry[30] << 16;
        int recs = (size + 127) / 128;
        Poke(fcb + 33, (byte)recs); Poke(fcb + 34, (byte)(recs >> 8)); Poke(fcb + 35, (byte)(recs >> 16));
        return 0;
    }

    void SetRandom(int fcb)
    {
        int rec = PeekW(fcb + 12) * 128 + Peek(fcb + 32);
        Poke(fcb + 33, (byte)rec); Poke(fcb + 34, (byte)(rec >> 8)); Poke(fcb + 35, (byte)(rec >> 16));
    }

    int FreeClusters(in DiskLayout g)
    {
        var fat = ReadFat(g);
        int free = 0;
        for (int k = 2; k < g.Clusters + 2; k++) if (FatEntry(fat, k) == 0) free++;
        return free;
    }

    /// <summary>Logical sector read / write (2Fh / 30h): H sectors from DE of drive L at the DMA.</summary>
    int Sectors(bool write)
    {
        int n = Cpu.H, sector = Cpu.DE;
        var s = new byte[512];
        for (int k = 0; k < n; k++)
        {
            int at = (_dma + k * 512) & 0xFFFF;
            if (write)
            {
                for (int i = 0; i < 512; i++) s[i] = Peek((at + i) & 0xFFFF);
                if (!_disk.WriteSector(sector + k, s)) return 0xFF;
            }
            else
            {
                if (!_disk.ReadSector(sector + k, s)) return 0xFF;
                for (int i = 0; i < 512; i++) Poke((at + i) & 0xFFFF, s[i]);
            }
        }
        Cpu.Cycles += n * 2000;
        return 0;
    }
}
