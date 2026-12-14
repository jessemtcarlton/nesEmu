namespace NesCore;

/// <summary>
/// Code/Data Logger. One flag byte per PRG ROM byte and per CHR ROM byte, FCEUX compatible:
///   PRG: 0x01 code (opcode/operand), 0x02 data (read), 0x10 indirectly accessed code, 0x20 indirectly read data,
///        0x40 PCM audio data, bits 2-3 (0x0C) = bits 13-14 of the CPU address the byte was seen at.
///   CHR: 0x01 rendered by the PPU, 0x02 read through $2007.
/// File format (.cdl): the PRG flag bytes followed directly by the CHR flag bytes (no header).
/// Zero cost while not attached: the debugger instruction loop and the bus/PPU hooks only run while logging.
/// </summary>
public sealed class Cdl
{
    public const byte Code = 0x01, Data = 0x02, IndirectCode = 0x10, IndirectData = 0x20, Pcm = 0x40;
    public const byte ChrRendered = 0x01, ChrRead = 0x02;

    readonly Nes _nes;
    public readonly byte[] Prg;
    public readonly byte[] Chr;
    /// <summary>True while marks are being recorded.</summary>
    public bool Logging;

    public Cdl(Nes nes)
    {
        _nes = nes;
        var cart = nes.Cart ?? throw new InvalidOperationException("No ROM loaded");
        Prg = new byte[cart.Prg.Length];
        Chr = new byte[cart.ChrIsRam ? 0 : cart.Chr.Length];
    }

    public void Reset() { Array.Clear(Prg); Array.Clear(Chr); }

    // ------------------------------------------------------------------ recording (called by the debugger)

    /// <summary>Marks an executed instruction (opcode + operand bytes) at CPU address pc.</summary>
    public void MarkCode(ushort pc, int len)
    {
        var m = _nes.Mapper;
        for (int i = 0; i < len; i++)
        {
            ushort a = (ushort)(pc + i);
            int off = m.CpuToPrgOffset(a);
            if (off >= 0 && off < Prg.Length) Prg[off] |= (byte)(Code | ((a >> 11) & 0x0C));
        }
    }

    /// <summary>Marks a ROM byte read as data (bytes already known to be code are left alone: RTS/branch dummy reads touch code).</summary>
    public void MarkData(ushort addr, bool indirect)
    {
        int off = _nes.Mapper.CpuToPrgOffset(addr);
        if (off >= 0 && off < Prg.Length && (Prg[off] & Code) == 0) Prg[off] |= (byte)((indirect ? IndirectData : Data) | ((addr >> 11) & 0x0C));
    }

    /// <summary>Marks the target of an indirect jump as indirectly accessed code.</summary>
    public void MarkIndirectCode(ushort addr)
    {
        int off = _nes.Mapper.CpuToPrgOffset(addr);
        if (off >= 0 && off < Prg.Length) Prg[off] |= IndirectCode;
    }

    public void MarkChr(ushort addr, byte flag)
    {
        int off = _nes.Mapper.PpuToChrOffset(addr);
        if (off >= 0 && off < Chr.Length) Chr[off] |= flag;
    }

    // ------------------------------------------------------------------ queries

    public bool IsCode(int prgOffset) => (uint)prgOffset < (uint)Prg.Length && (Prg[prgOffset] & (Code | IndirectCode)) != 0;
    public bool IsData(int prgOffset) => (uint)prgOffset < (uint)Prg.Length && (Prg[prgOffset] & (Data | IndirectData | Pcm)) != 0;

    public int PrgCodeBytes => Prg.Count(b => (b & Code) != 0);
    public int PrgDataBytes => Prg.Count(b => (b & (Data | IndirectData | Pcm)) != 0);
    public int PrgLoggedBytes => Prg.Count(b => (b & (Code | Data | IndirectData | Pcm | IndirectCode)) != 0);
    public int ChrRenderedBytes => Chr.Count(b => (b & ChrRendered) != 0);
    public int ChrReadBytes => Chr.Count(b => (b & ChrRead) != 0);
    public int ChrLoggedBytes => Chr.Count(b => (b & 3) != 0);

    /// <summary>Human readable coverage summary.</summary>
    public string Summary()
    {
        int pt = Prg.Length, ct = Chr.Length;
        double P(int n, int t) => t == 0 ? 0 : 100.0 * n / t;
        int code = PrgCodeBytes, data = PrgDataBytes, logged = PrgLoggedBytes;
        var s = $"PRG {pt / 1024}KB: code {code} ({P(code, pt):F1}%)  data {data} ({P(data, pt):F1}%)  total logged {logged} ({P(logged, pt):F1}%)";
        if (ct > 0) s += $"\nCHR {ct / 1024}KB: rendered {ChrRenderedBytes} ({P(ChrRenderedBytes, ct):F1}%)  read {ChrReadBytes} ({P(ChrReadBytes, ct):F1}%)  total logged {ChrLoggedBytes} ({P(ChrLoggedBytes, ct):F1}%)";
        else s += "\nCHR RAM (not logged)";
        return s;
    }

    // ------------------------------------------------------------------ file

    public void Save(Stream s) { s.Write(Prg); s.Write(Chr); }

    public void Save(string path) { using var f = File.Create(path); Save(f); }

    /// <summary>Loads a CDL; the size must match this ROM (PRG + CHR ROM) or InvalidDataException is thrown. Existing marks are replaced.</summary>
    public void Load(Stream s)
    {
        var buf = new byte[Prg.Length + Chr.Length];
        int got = 0;
        while (got < buf.Length) { int n = s.Read(buf, got, buf.Length - got); if (n <= 0) break; got += n; }
        if (got != buf.Length || s.ReadByte() >= 0)
            throw new InvalidDataException($"CDL size does not match this ROM (expected {buf.Length} bytes)");
        Array.Copy(buf, 0, Prg, 0, Prg.Length);
        Array.Copy(buf, Prg.Length, Chr, 0, Chr.Length);
    }

    public void Load(string path) { using var f = File.OpenRead(path); Load(f); }
}
