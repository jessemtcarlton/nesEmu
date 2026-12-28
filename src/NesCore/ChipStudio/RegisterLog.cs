using System.Text;

namespace NesCore.ChipStudio;

/// <summary>
/// A stretch of one sound chip's register writes: the writes that put the chip into its state at the start (<see cref="Initial"/>,
/// all at time 0), then the writes as they came, time-stamped in <see cref="TickHz"/> ticks from the start, and the stretch's length.
/// The chip loop plays it on the chip alone, with no CPU, over and over; the studio's songs become one per chip for export.
/// <para>File format (".chiplog", BeamRacer's own): "BRCHIPLOG" 1Ah, version (u16, 1), chip kind (u16), variant (u32), chip
/// clock in Hz (f64), tick rate in Hz (f64), length in ticks (i64), the initial and the timed write counts (u32 each), then each
/// initial write as register (unsigned LEB128) and value, then each timed write as the ticks since the previous one (LEB128),
/// register (LEB128) and value. Little-endian.</para>
/// </summary>
public sealed class RegisterLog
{
    /// <summary>The most writes a log may hold (initial and timed together): about 100 minutes of a busy FM song.</summary>
    public const int MaxWrites = 4_000_000;
    /// <summary>The highest register number of any chip (the S-DSP's sound RAM ends at 1FFFFh).</summary>
    public const int MaxRegister = 0x1FFFF;
    static readonly byte[] Magic = "BRCHIPLOG\x1A"u8.ToArray();
    const ushort Version = 1;

    /// <summary>The chip the writes are for.</summary>
    public ChipKind Chip { get; set; }
    /// <summary>The chip's options: for the 2A03 the expansion chips as <see cref="Nsf.NsfChips"/> bits; for the SID 1 = 8580; else 0.</summary>
    public int Variant { get; set; }
    /// <summary>The chip's input clock in Hz.</summary>
    public double ClockHz { get; set; }
    /// <summary>What one tick of <see cref="RegisterWrite.Time"/> is, in Hz.</summary>
    public double TickHz { get; set; } = 44100;
    /// <summary>The stretch's length in ticks (the loop restarts here); at least the last write's time.</summary>
    public long Length { get; set; }
    /// <summary>The writes that set the chip up before the first timed write (the registers as they stood when the capture began).</summary>
    public List<RegisterWrite> Initial { get; } = [];
    /// <summary>The timed writes, in time order.</summary>
    public List<RegisterWrite> Writes { get; } = [];

    /// <summary>The length in seconds.</summary>
    public double Seconds => TickHz > 0 ? Length / TickHz : 0;

    /// <summary>Writes the log in the ".chiplog" format.</summary>
    public void Save(Stream s)
    {
        ArgumentNullException.ThrowIfNull(s);
        using var w = new BinaryWriter(s, Encoding.UTF8, leaveOpen: true);
        w.Write(Magic);
        w.Write(Version);
        w.Write((ushort)Chip);
        w.Write(Variant);
        w.Write(ClockHz);
        w.Write(TickHz);
        w.Write(Length);
        w.Write((uint)Initial.Count);
        w.Write((uint)Writes.Count);
        foreach (var x in Initial) { Leb(w, (ulong)x.Register); w.Write(x.Value); }
        long t = 0;
        foreach (var x in Writes) { Leb(w, (ulong)Math.Max(0, x.Time - t)); t = Math.Max(t, x.Time); Leb(w, (ulong)x.Register); w.Write(x.Value); }
    }

    /// <summary>The log as ".chiplog" bytes.</summary>
    public byte[] ToBytes()
    {
        using var ms = new MemoryStream();
        Save(ms);
        return ms.ToArray();
    }

    /// <summary>Reads a ".chiplog" file. Refuses a damaged or foreign file with <see cref="InvalidDataException"/>.</summary>
    public static RegisterLog Load(ReadOnlySpan<byte> d)
    {
        if (d.Length < Magic.Length + 44 || !d[..Magic.Length].SequenceEqual(Magic)) throw new InvalidDataException("Not a BeamRacer chip log.");
        int p = Magic.Length;
        ushort U16(ReadOnlySpan<byte> b) { var v = BitConverter.ToUInt16(b.Slice(p, 2)); p += 2; return v; }
        uint U32(ReadOnlySpan<byte> b) { var v = BitConverter.ToUInt32(b.Slice(p, 4)); p += 4; return v; }
        double F64(ReadOnlySpan<byte> b) { var v = BitConverter.ToDouble(b.Slice(p, 8)); p += 8; return v; }
        long I64(ReadOnlySpan<byte> b) { var v = BitConverter.ToInt64(b.Slice(p, 8)); p += 8; return v; }
        if (U16(d) != Version) throw new InvalidDataException("The chip log was written by a newer BeamRacer.");
        ushort kind = U16(d);
        if (!Enum.IsDefined((ChipKind)kind)) throw new InvalidDataException("The chip log is for a chip this BeamRacer does not know.");
        var log = new RegisterLog { Chip = (ChipKind)kind, Variant = (int)U32(d), ClockHz = F64(d), TickHz = F64(d), Length = I64(d) };
        if (!(log.ClockHz is > 0 and < 100e6) || !(log.TickHz is > 0 and < 100e6) || log.Length < 0)
            throw new InvalidDataException("The chip log's clock, tick rate or length is out of range.");
        long nInit = U32(d), nWrites = U32(d);
        // each write takes at least two bytes: a count beyond what the file can hold is refused before anything is allocated
        if (nInit + nWrites > MaxWrites || (nInit + nWrites) * 2 > d.Length - p) throw new InvalidDataException("The chip log's write count does not fit the file.");
        log.Initial.Capacity = (int)nInit;
        log.Writes.Capacity = (int)nWrites;
        for (long i = 0; i < nInit; i++)
        {
            int reg = Register(d, ref p);
            log.Initial.Add(new(0, reg, Byte(d, ref p)));
        }
        long t = 0;
        for (long i = 0; i < nWrites; i++)
        {
            ulong dt = ReadLeb(d, ref p);
            if (dt > long.MaxValue / 4 || t + (long)dt > long.MaxValue / 4) throw new InvalidDataException("The chip log's times overflow.");
            t += (long)dt;
            int reg = Register(d, ref p);
            log.Writes.Add(new(t, reg, Byte(d, ref p)));
        }
        if (log.Length < t) log.Length = t;
        return log;
    }

    static int Register(ReadOnlySpan<byte> d, ref int p)
    {
        ulong r = ReadLeb(d, ref p);
        if (r > MaxRegister) throw new InvalidDataException("The chip log names a register past the end of every chip.");
        return (int)r;
    }

    static byte Byte(ReadOnlySpan<byte> d, ref int p)
    {
        if (p >= d.Length) throw new InvalidDataException("The chip log is cut short.");
        return d[p++];
    }

    static void Leb(BinaryWriter w, ulong v)
    {
        do
        {
            byte b = (byte)(v & 0x7F);
            v >>= 7;
            if (v != 0) b |= 0x80;
            w.Write(b);
        } while (v != 0);
    }

    static ulong ReadLeb(ReadOnlySpan<byte> d, ref int p)
    {
        ulong v = 0;
        for (int shift = 0; shift < 64; shift += 7)
        {
            if (p >= d.Length) throw new InvalidDataException("The chip log is cut short.");
            byte b = d[p++];
            v |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) return v;
        }
        throw new InvalidDataException("The chip log holds a number longer than 64 bits.");
    }

    /// <summary>A copy whose times are in <paramref name="tickHz"/> ticks (rounded to the nearest tick).</summary>
    public RegisterLog Retimed(double tickHz)
    {
        if (!(tickHz > 0)) throw new ArgumentOutOfRangeException(nameof(tickHz));
        double k = tickHz / TickHz;
        var r = new RegisterLog { Chip = Chip, Variant = Variant, ClockHz = ClockHz, TickHz = tickHz, Length = (long)Math.Round(Length * k) };
        r.Initial.AddRange(Initial);
        foreach (var w in Writes) r.Writes.Add(w with { Time = (long)Math.Round(w.Time * k) });
        return r;
    }
}
