using System.Buffers.Binary;
using System.Globalization;

namespace NesCore.Inspect.Cpu;

/// <summary>
/// The code/data logger of the processor debugger (the systems other than the NES, which keeps its FCEUX-format <c>NesCore.Cdl</c>):
/// one flag byte per program ROM byte, marked while a <see cref="CpuDebugSession"/> logs. Every processor of the console that
/// reads the ROM marks the same log, through the core's <see cref="ICodeDataMap"/> (one log per ROM, the bank mapping per core).
/// Flags: <see cref="Code"/> (an instruction's opcode or operand bytes ran), <see cref="Data"/> (the program read the byte),
/// <see cref="JumpTarget"/> (a jump or branch landed there), <see cref="SubEntry"/> (a call landed there).
/// File (.cdl, documented in docs/site/tools/debugger.md): "BRCDL", version 1, two zero bytes, the game's CRC-32 and the ROM
/// length (both little-endian 32-bit), then the flag bytes. A file of only the flag bytes (no header, as FCEUX writes for the
/// NES) loads too when its length is the ROM's. Nothing here is console state.
/// </summary>
public sealed class CodeDataLog
{
    /// <summary>The flag bits.</summary>
    public const byte Code = 0x01, Data = 0x02, JumpTarget = 0x04, SubEntry = 0x08;

    /// <summary>The header's first bytes.</summary>
    public static ReadOnlySpan<byte> Magic => "BRCDL"u8;

    /// <summary>Bytes before the flags in a file with a header.</summary>
    public const int HeaderSize = 16;

    /// <summary>The largest ROM a log is made for (64 MiB: more than any cartridge of the supported systems).</summary>
    public const long MaxLength = 64L << 20;

    /// <summary>One flag byte per ROM byte.</summary>
    public byte[] Flags { get; }

    /// <summary>True while marks are recorded.</summary>
    public bool Logging { get; set; }

    /// <param name="length">The ROM's length in bytes (1 to <see cref="MaxLength"/>).</param>
    public CodeDataLog(long length)
    {
        if (length <= 0 || length > MaxLength) throw new ArgumentOutOfRangeException(nameof(length), "The ROM is too large or empty for a code/data log");
        Flags = new byte[length];
    }

    /// <summary>Clears every mark.</summary>
    public void Reset() => Array.Clear(Flags);

    /// <summary>ORs <paramref name="flag"/> into the byte at <paramref name="offset"/> (ignored outside the ROM).</summary>
    public void Mark(long offset, byte flag)
    {
        if ((ulong)offset < (ulong)Flags.Length) Flags[offset] |= flag;
    }

    /// <summary>True when the byte at <paramref name="offset"/> ran as part of an instruction.</summary>
    public bool IsCode(long offset) => (ulong)offset < (ulong)Flags.Length && (Flags[offset] & Code) != 0;

    /// <summary>True when the byte at <paramref name="offset"/> was read as data and never ran.</summary>
    public bool IsDataOnly(long offset) => (ulong)offset < (ulong)Flags.Length && (Flags[offset] & (Code | Data)) == Data;

    /// <summary>The number of bytes with any bit of <paramref name="mask"/> set.</summary>
    public long Count(byte mask)
    {
        long n = 0;
        foreach (byte b in Flags) if ((b & mask) != 0) n++;
        return n;
    }

    /// <summary>The coverage in words: code, data, both, and what was never touched, with percentages of the ROM.</summary>
    public string Summary()
    {
        long total = Flags.Length, code = 0, data = 0, both = 0, none = 0, jumps = 0, subs = 0;
        foreach (byte b in Flags)
        {
            bool c = (b & Code) != 0, d = (b & Data) != 0;
            if (c) code++;
            if (d) data++;
            if (c && d) both++;
            if (!c && !d) none++;
            if ((b & JumpTarget) != 0) jumps++;
            if ((b & SubEntry) != 0) subs++;
        }
        string P(long n) => (100.0 * n / total).ToString("F1", CultureInfo.InvariantCulture) + "%";
        return string.Create(CultureInfo.InvariantCulture,
            $"ROM {total / 1024} KiB: code {code} ({P(code)})  data {data} ({P(data)})  both {both}  not reached {none} ({P(none)})\njump targets {jumps}  subroutine entries {subs}");
    }

    // ------------------------------------------------------------------ file

    /// <summary>Writes the log with its header (<paramref name="crc"/>: the game's CRC-32, <c>IConsoleCore.ContentCrc</c>).</summary>
    public void Save(Stream s, uint crc)
    {
        ArgumentNullException.ThrowIfNull(s);
        Span<byte> head = stackalloc byte[HeaderSize];
        head.Clear();
        Magic.CopyTo(head);
        head[5] = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(head[8..], crc);
        BinaryPrimitives.WriteUInt32LittleEndian(head[12..], (uint)Flags.Length);
        s.Write(head);
        s.Write(Flags);
    }

    public void Save(string path, uint crc)
    {
        // a temporary file replaced at the end: a failed write keeps the old log
        string tmp = path + ".tmp";
        using (var f = File.Create(tmp)) Save(f, crc);
        File.Move(tmp, path, true);
    }

    /// <summary>Loads a log for this ROM, replacing the marks. A file with the header must name this game's CRC-32
    /// (<paramref name="crc"/>) and this ROM's length; a file without one must be exactly as long as the ROM. Anything else throws
    /// <see cref="InvalidDataException"/> and leaves the marks as they were.</summary>
    public void Load(Stream s, uint crc)
    {
        ArgumentNullException.ThrowIfNull(s);
        long max = Flags.Length + HeaderSize;
        var buf = new byte[max + 1];
        int got = 0;
        while (got < buf.Length) { int n = s.Read(buf, got, buf.Length - got); if (n <= 0) break; got += n; }
        if (got >= HeaderSize && buf.AsSpan(0, 5).SequenceEqual(Magic))
        {
            if (buf[5] != 1) throw new InvalidDataException($"This code/data log is version {buf[5]}; this build reads version 1");
            uint fileCrc = BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(8));
            uint len = BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(12));
            if (len != Flags.Length || got != HeaderSize + Flags.Length)
                throw new InvalidDataException($"The code/data log is for a ROM of {len} bytes; this one has {Flags.Length}");
            if (fileCrc != crc)
                throw new InvalidDataException($"The code/data log was made for another game (CRC {fileCrc:X8}, this game {crc:X8})");
            Array.Copy(buf, HeaderSize, Flags, 0, Flags.Length);
            return;
        }
        if (got != Flags.Length)
            throw new InvalidDataException($"The code/data log does not match this game (expected {Flags.Length} bytes, or the BRCDL header)");
        Array.Copy(buf, 0, Flags, 0, Flags.Length);
    }

    public void Load(string path, uint crc) { using var f = File.OpenRead(path); Load(f, crc); }
}
