using System.Text;

namespace Ps1Core;

/// <summary>
/// The C# half of BeamRacer's built-in PlayStation BIOS (<see cref="Ps1BuiltInBios"/>): the work behind the kernel's
/// reserved <c>hle n</c> instructions (src/Ps1Core/Ps1Boot/defs.s lists the numbers): SYSTEM.CNF and loading executables,
/// the CD-ROM file system (ISO 9660), the files on cdrom: and bu00: / bu10:, the memory card's sectors, the TTY, the
/// character set lookup and the no-disc screen. The visible state is in emulated RAM (the FCBs and DCBs where the table of
/// tables names them, the boot name, the headers); what is kept here is the work in progress (a read until its data has
/// arrived, a card sector until it is through, the events to deliver), in plain fields so that it is saved with the
/// machine. Each function charges the cycles the drive or the card would take (docs/cleanroom/PS1.md gives the figures).
/// <para>Sources: psx-spx "BIOS Functions", "Kernel", "CDROM File Formats", "Memory Card Data Format".</para>
/// </summary>
public sealed partial class Ps1Kernel
{
    // the numbers of the traps (defs.s)
    const int HUnknownA = 0x01, HUnknownB = 0x02, HUnknownC = 0x03, HSysError = 0x04, HDisc = 0x05, HCnf = 0x06, HEnter = 0x07,
        HShell = 0x08, HFlush = 0x09, HSysInfo = 0x0A, HKrom = 0x0B, HKromOffset = 0x0C, HPutchar = 0x10, HPuts = 0x11,
        HPrintf = 0x12, HDevices = 0x13, HOpen = 0x20, HLseek = 0x21, HReadStart = 0x22, HReadStep = 0x23, HWriteStart = 0x24,
        HWriteStep = 0x25, HClose = 0x26, HIoctl = 0x27, HIsatty = 0x28, HGetc = 0x29, HPutc = 0x2A, HCd = 0x2B, HFormat = 0x2C,
        HFirstFile = 0x2D, HNextFile = 0x2E, HRename = 0x2F, HErase = 0x30, HUndelete = 0x31, HErrno = 0x32, HGetError = 0x33,
        HTestDevice = 0x34, HLoadStart = 0x38, HLoadStep = 0x39, HCdInit = 0x40, HCdGetLbn = 0x41, HCdReadStart = 0x42,
        HCdReadStep = 0x43, HCdStatus = 0x44, HCardTick = 0x50, HCardInit2 = 0x51, HCardInit = 0x52, HCardInfo = 0x53,
        HCardLoad = 0x54, HCardAuto = 0x55, HCardClear = 0x56, HCardWrite = 0x57, HCardRead = 0x58, HCardNew = 0x59,
        HCardChan = 0x5A, HCardStatus = 0x5B, HCardInfoSub = 0x5C;

    /// <summary>The step traps' "not finished yet" (defs.s BUSY).</summary>
    const uint Busy = 0x80000000;

    /// <summary>The drive's pace: a 2x drive reads 150 sectors a second; a seek and the first sector take about 1/15 s
    /// (unverified: the timing of the original BIOS's reads is not documented).</summary>
    const long SectorCycles = Psx.CpuClock / 150, SeekCycles = Psx.CpuClock / 15;

    [NonState] readonly Psx _m;

    /// <summary>The functions the kernel does not have yet that a program called (the boot check prints them).</summary>
    [NonState] public Action<string>? Unknown;
    /// <summary>The TTY: what programs print through putchar / puts / printf.</summary>
    [NonState] public StringBuilder? Tty;
    /// <summary>A SystemError function was called (type, code), for the boot check; (0, 0) when none.</summary>
    [NonState] public (uint Type, uint Code) SystemError;
    /// <summary>The cycle at which the boot executable was started (0 until then).</summary>
    [NonState] public long BootedAt;

    // the operation in progress (read, write, load, CD sectors): when its data has arrived
    int _op, _opFd;
    uint _opAddr, _opResult;
    int _opLen, _opLba, _opSize;
    long _opReady;
    // the last error (B(54h))
    int _errno;

    internal Ps1Kernel(Psx m) => _m = m;

    /// <summary>The power-on state.</summary>
    public void Reset()
    {
        _op = 0;
        _opFd = 0;
        _opAddr = _opResult = 0;
        _opLen = _opLba = _opSize = 0;
        _opReady = 0;
        _errno = 0;
        ResetCards();
        SystemError = (0, 0);
        BootedAt = 0;
        _shellShown = 0;
    }

    uint R(int n) => _m.Cpu.R[n];
    void Ret(uint v) => _m.Cpu.R[2] = v;
    void Ret(int v) => _m.Cpu.R[2] = (uint)v;

    /// <summary>Answers trap <paramref name="code"/>.</summary>
    internal void Call(int code)
    {
        _m.Cycles += 20;
        switch (code)
        {
            case HUnknownA: Unknown?.Invoke($"A({R(9):X2}h)"); Ret(0); break;
            case HUnknownB: Unknown?.Invoke($"B({R(9):X2}h)"); Ret(0); break;
            case HUnknownC: Unknown?.Invoke($"C({R(9):X2}h)"); Ret(0); break;
            case HSysError: if (SystemError == (0, 0)) SystemError = (R(4), R(5)); break;
            case HDisc: Ret(DiscKind()); break;
            case HCnf: ReadCnf(); break;
            case HEnter: BootedAt = _m.Cycles; break;
            case HShell: NoDiscScreen((int)R(4)); break;
            case HFlush: _m.Cpu.InvalidateDecode(); Array.Clear(_m.Cpu.ICacheTag); _m.Cycles += 2000; break;
            case HSysInfo: Ret(SystemInfo(R(4))); break;
            case HKrom: Ret(Ps1Kanji.RawAddress((int)(R(4) & 0xFFFF))); break;
            case HKromOffset: Ret(Ps1Kanji.Offset((int)(R(4) & 0xFFFF), out _)); break;
            case HPutchar: Tty?.Append((char)(R(4) & 0xFF)); Ret(R(4) & 0xFF); break;
            case HPuts: Puts(R(4)); break;
            case HPrintf: Printf(); break;
            case HDevices: InstallDevices(); break;
            case HOpen: Ret(Open(R(4), R(5))); break;
            case HLseek: Ret(Lseek((int)R(4), (int)R(5), (int)R(6))); break;
            case HReadStart: Ret(ReadStart((int)R(4), R(5), (int)R(6), false)); break;
            case HWriteStart: Ret(ReadStart((int)R(4), R(5), (int)R(6), true)); break;
            case HReadStep: case HWriteStep: case HLoadStep: case HCdReadStep: Ret(Step()); break;
            case HClose: Ret(Close((int)R(4))); break;
            case HIoctl: Ret(Fcb((int)R(4)) == 0 ? Fail(9) : 0); break;
            case HIsatty: Ret(Fcb((int)R(4)) == 0 ? Fail(9) : (int)((Rd32(Fcb((int)R(4)) + 0x14) >> 1) & 1)); break;
            case HGetc: Ret(Getc((int)R(4))); break;
            case HPutc: Ret(Putc((int)R(4), (int)R(5))); break;
            case HCd: Ret(1); break;
            case HFormat: Ret(Format(R(4))); break;
            case HFirstFile: Ret(FirstFile(R(4), R(5))); break;
            case HNextFile: Ret(NextFile(R(4))); break;
            case HRename: Ret(Rename(R(4), R(5))); break;
            case HErase: Ret(Erase(R(4), false)); break;
            case HUndelete: Ret(Erase(R(4), true)); break;
            case HErrno: Ret(_errno); break;
            case HGetError: Ret(Fcb((int)R(4)) is uint f and not 0 ? Rd32(f + 0x18) : 0xFFFFFFFF); break;
            case HTestDevice: Ret(Device(Cstr(R(4)), out _, out _) != 0 ? 1 : 0); break;
            case HLoadStart: Ret(LoadStart(R(4), R(5), R(6) != 0)); break;
            case HCdInit: break;
            case HCdGetLbn: Ret(CdGetLbn(R(4))); break;
            case HCdReadStart: Ret(CdReadStart((int)R(4), (int)R(5), R(6))); break;
            case HCdStatus: Ret(_m.Cd.Disc != null ? 0x02 : 0x10); break;
            default: CardCall(code); break;
        }
    }

    int Fail(int errno)
    {
        _errno = errno;
        return -1;
    }

    // ------------------------------------------------------------------ memory (CPU addresses: RAM and the scratchpad)

    /// <summary>A word of RAM or the scratchpad.</summary>
    internal uint Rd32(uint a) => (uint)(_m.Peek8(a) | _m.Peek8(a + 1) << 8 | _m.Peek8(a + 2) << 16 | _m.Peek8(a + 3) << 24);

    internal void Wr32(uint a, uint v)
    {
        _m.Poke8(a, (byte)v);
        _m.Poke8(a + 1, (byte)(v >> 8));
        _m.Poke8(a + 2, (byte)(v >> 16));
        _m.Poke8(a + 3, (byte)(v >> 24));
    }

    /// <summary>Bytes into RAM (or the scratchpad), the CPU's decoded copies dropped.</summary>
    internal void WrBlock(uint a, ReadOnlySpan<byte> data)
    {
        uint p = R3000A.Physical(a);
        if (p < 0x00800000 && (p & 0x1FFFFF) + (uint)data.Length <= Psx.RamSize)
        {
            data.CopyTo(_m.Ram.AsSpan((int)(p & 0x1FFFFF)));
            for (uint o = p & 0x1FFFFC; o < (p & 0x1FFFFF) + data.Length; o += 4) _m.Cpu.RamWritten(o);
            return;
        }
        for (int i = 0; i < data.Length; i++) _m.Poke8(a + (uint)i, data[i]);
    }

    internal void RdBlock(uint a, Span<byte> dest)
    {
        for (int i = 0; i < dest.Length; i++) dest[i] = _m.Peek8(a + (uint)i);
    }

    /// <summary>A zero-ended string from memory (at most <paramref name="max"/> bytes).</summary>
    internal string Cstr(uint a, int max = 256)
    {
        if (a == 0) return "";
        var sb = new StringBuilder();
        for (int i = 0; i < max; i++)
        {
            byte b = _m.Peek8(a + (uint)i);
            if (b == 0) break;
            sb.Append((char)b);
        }
        return sb.ToString();
    }

    void WrCstr(uint a, string s, int max)
    {
        int n = Math.Min(s.Length, max - 1);
        for (int i = 0; i < n; i++) _m.Poke8(a + (uint)i, (byte)s[i]);
        _m.Poke8(a + (uint)n, 0);
    }

    // ------------------------------------------------------------------ the system

    int DiscKind()
    {
        var d = _m.Cd.Disc;
        if (d == null) return 0;
        return Ps1Disc.IsPlayStation(d) ? 1 : 2;
    }

    /// <summary>A(B4h) GetSystemInfo (psx-spx: 0 the date, 1 the flags, 2 the version text, 5 the RAM in KB, 6..0Eh the
    /// usual halfwords).</summary>
    uint SystemInfo(uint index)
    {
        ReadOnlySpan<uint> words = [0, 0x400, 0, 0x200, 0, 0, 1, 1, 1];
        return index switch
        {
            0 => 0x20261231,
            1 => 3,
            2 => 0xBFC00108,
            5 => Rd32(0x80000060) << 10,
            >= 6 and <= 0x0E => words[(int)index - 6],
            _ => 0,
        };
    }

    /// <summary>SYSTEM.CNF: BOOT (the name to boot_name, the argument to 180h), TCB, EVENT, STACK (hex); the defaults without
    /// the file (psx-spx: PSX.EXE, 4 threads, 16 events, 801FFF00h). a0 = EVENT, a1 = TCB, a2 = STACK.</summary>
    void ReadCnf()
    {
        string boot = "cdrom:PSX.EXE;1", arg = "";
        uint tcb = 4, ev = 0x10, stack = 0x801FFF00;
        var disc = _m.Cd.Disc;
        var cnf = disc != null ? Ps1Disc.Read(disc, "SYSTEM.CNF", 0x10000) : null;
        if (cnf != null)
        {
            foreach (var raw in Encoding.ASCII.GetString(cnf).Split('\n'))
            {
                var line = raw.Trim('\r', ' ', '\t', '\0');
                int eq = line.IndexOf('=', StringComparison.Ordinal);
                if (eq < 0) continue;
                var key = line[..eq].Trim().ToUpperInvariant();
                var v = line[(eq + 1)..].Trim();
                switch (key)
                {
                    case "BOOT":
                        {
                            int sp = v.IndexOfAny([' ', '\t']);
                            if (sp >= 0) { arg = v[(sp + 1)..].Trim(); v = v[..sp]; }
                            boot = v;
                            break;
                        }
                    case "TCB": tcb = Hex(v, tcb); break;
                    case "EVENT": ev = Hex(v, ev); break;
                    case "STACK": stack = Hex(v, stack); break;
                }
            }
        }
        WrCstr(Ps1BuiltInBiosData.BootName, boot, 0x80);
        WrCstr(0x80000180, arg, 0x80);
        _m.Cpu.R[4] = ev;
        _m.Cpu.R[5] = tcb;
        _m.Cpu.R[6] = stack;
        _m.Cycles += SeekCycles + SectorCycles;
    }

    static uint Hex(string s, uint fallback)
    {
        int e = 0;
        while (e < s.Length && Uri.IsHexDigit(s[e])) e++;
        return e > 0 && e <= 8 ? Convert.ToUInt32(s[..e], 16) : fallback;
    }

    // ------------------------------------------------------------------ the TTY

    void Puts(uint a)
    {
        if (Tty == null) return;
        if (a == 0) { Tty.Append("<NULL>"); return; }
        Tty.Append(Cstr(a, 4096));
    }

    void Printf()
    {
        if (Tty == null) return;
        uint sp = R(29);
        int arg = 1;
        uint Next() => arg < 4 ? R(4 + arg++) : Rd32(sp + (uint)(4 * arg++));
        Tty.Append(Ps1Printf.Format(Cstr(R(4), 4096), Next, a => Cstr(a, 4096)));
    }

    // ------------------------------------------------------------------ the no-disc screen

    /// <summary>A plain screen with BeamRacer's message (drawn through the GPU's ports, as a program would).</summary>
    void NoDiscScreen(int reason)
    {
        if (_shellShown == reason + 1) return;
        _shellShown = reason + 1;
        void Gp0(uint v) => _m.Write32(0x1F801810, v);
        void Gp1(uint v) => _m.Write32(0x1F801814, v);
        Gp1(0x00000000);
        Gp1(0x08000001); // 320 x 240
        Gp1(0x05000000);
        Gp1(0x06C60260);
        Gp1(0x07040010);
        Gp0(0xE1000400);
        Gp0(0xE3000000);
        Gp0(0xE4077D3F);
        Gp0(0xE5000000);
        Gp0(0x02301810); // the background
        Gp0(0x00000000);
        Gp0(0x00F00140);
        string[] lines = reason == 0
            ? ["BeamRacer", "", "No disc in the drive.", "Insert a PlayStation disc."]
            : ["BeamRacer", "", "This disc is not a", "PlayStation disc."];
        for (int i = 0; i < lines.Length; i++) DrawText(lines[i], 160 - lines[i].Length * 6, 80 + i * 20, Gp0);
        Gp1(0x03000000); // display on
    }

    int _shellShown;

    static void DrawText(string s, int x, int y, Action<uint> gp0)
    {
        if (s.Length == 0) return;
        int w = s.Length * 12, h = 14;
        gp0(0xA0000000);
        gp0((uint)(y << 16 | x));
        gp0((uint)(h << 16 | w));
        for (int row = 0; row < h; row++)
        {
            uint pair = 0;
            for (int col = 0; col < w; col++)
            {
                var g = NesCore.Scripting.Font5x7.Glyph(s[col / 12]);
                int gx = (col % 12) / 2, gy = row / 2;
                bool on = gx < 5 && gy < 7 && (g[gy] & (0x10 >> gx)) != 0;
                uint px = on ? 0x7FFFu : 0x1862u; // white on the background's blue
                if ((col & 1) == 0) pair = px;
                else gp0(pair | px << 16);
            }
        }
    }
}
