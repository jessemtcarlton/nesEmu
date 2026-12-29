using System.Globalization;
using System.Text;
using System.Text.Json;

namespace NesCore;

/// <summary>How a value is laid out in memory: size in bytes (1-4), signedness, byte order (default little endian) and BCD (two decimal digits per byte).</summary>
public readonly record struct RamFormat(int Size, bool Signed = false, bool BigEndian = false, bool Bcd = false)
{
    public static readonly RamFormat U8 = new(1);
    /// <summary>Marker returned by <see cref="Decode"/> when the bytes are not a valid value (bad BCD digit / out of range).</summary>
    public const long Invalid = long.MinValue;

    public long Decode(byte[] mem, int idx)
    {
        if (idx < 0 || idx + Size > mem.Length) return Invalid;
        long v = 0;
        if (Bcd)
        {
            for (int k = 0; k < Size; k++)
            {
                byte b = mem[BigEndian ? idx + k : idx + Size - 1 - k]; // most significant byte first
                if ((b >> 4) > 9 || (b & 15) > 9) return Invalid;
                v = v * 100 + (b >> 4) * 10 + (b & 15);
            }
            return v;
        }
        for (int k = 0; k < Size; k++)
            v |= (long)mem[BigEndian ? idx + Size - 1 - k : idx + k] << (8 * k);
        if (Signed) { int sh = 64 - 8 * Size; v = (v << sh) >> sh; }
        return v;
    }

    /// <summary>Memory bytes (in address order) for a value; BCD values are clamped to what fits.</summary>
    public byte[] Encode(long value)
    {
        var r = new byte[Size];
        if (Bcd)
        {
            long max = 1; for (int k = 0; k < Size; k++) max *= 100;
            value = Math.Clamp(value, 0, max - 1);
            for (int k = 0; k < Size; k++)
            {
                byte b = (byte)(((value / 10) % 10) << 4 | (value % 10));
                value /= 100;
                r[BigEndian ? Size - 1 - k : k] = b;
            }
            return r;
        }
        for (int k = 0; k < Size; k++)
            r[BigEndian ? Size - 1 - k : k] = (byte)(value >> (8 * k));
        return r;
    }

    public (long min, long max) Range
    {
        get
        {
            if (Bcd) { long m = 1; for (int k = 0; k < Size; k++) m *= 100; return (0, m - 1); }
            int bits = 8 * Size;
            return Signed ? (-(1L << (bits - 1)), (1L << (bits - 1)) - 1) : (0, (1L << bits) - 1);
        }
    }

    public string Format(long v, bool hex)
    {
        if (v == Invalid) return "?";
        if (hex && !Bcd) return (v & ((1L << (8 * Size)) - 1)).ToString("X" + 2 * Size, CultureInfo.InvariantCulture);
        return v.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Parses decimal (or hex with "$"/"0x" prefix, or when <paramref name="hex"/>); false when out of range.</summary>
    public bool TryParse(string text, bool hex, out long value)
    {
        value = 0;
        text = (text ?? "").Trim();
        bool neg = false;
        if (text.StartsWith('-')) { neg = true; text = text[1..].Trim(); }
        if (text.StartsWith('$')) { hex = true; text = text[1..]; }
        else if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) { hex = true; text = text[2..]; }
        if (text.Length == 0) return false;
        bool asHex = hex && !Bcd;
        if (!long.TryParse(text, asHex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out value)) return false;
        if (neg) value = -value;
        // a hex literal for a signed type is the raw bit pattern (FF = -1)
        if (asHex && Signed && !neg && value >= 0 && value < (1L << (8 * Size)))
        { int sh = 64 - 8 * Size; value = (value << sh) >> sh; }
        var (lo, hi) = Range;
        return value >= lo && value <= hi;
    }

    public override string ToString() => $"{Size}B {(Bcd ? "BCD" : Signed ? "signed" : "unsigned")} {(Size > 1 ? (BigEndian ? "BE" : "LE") : "")}".Trim();
}

public enum ScanCompare
{
    Equal, NotEqual, Greater, Less, GreaterOrEqual, LessOrEqual, Between,
    /// <summary>First scan only: keep every address (value unknown).</summary>
    Unknown,
    Increased, Decreased, IncreasedBy, DecreasedBy, Changed, Unchanged, EqualToFirst, NotEqualToFirst,
}

/// <summary>
/// Cheat-Engine-style memory search over CPU RAM ($0000-$07FF) and optionally PRG-RAM ($6000-$7FFF). Works on snapshots:
/// the first scan filters (or keeps all of) the address space, each next scan re-reads memory and keeps the candidates whose
/// new value satisfies the comparison against the previous scan (or against a typed value / the first scan). Candidates are a
/// bit set over the linear space, so thousands of candidates cost almost nothing. One level of undo.
/// Not thread-safe; callers capture memory under the emulation lock (see <see cref="Capture"/>).
/// </summary>
public sealed class RamSearch
{
    /// <summary>Linear space layout: (start index, length, CPU base address).</summary>
    public readonly (int Start, int Length, int CpuBase)[] Regions;
    public readonly int SpaceSize;
    readonly Func<byte[]> _capture;

    RamFormat _fmt = RamFormat.U8;
    ulong[] _bits;
    byte[] _first = Array.Empty<byte>(), _last = Array.Empty<byte>();
    int _count;
    int[] _results = Array.Empty<int>();
    bool _active;
    int _scans;
    // undo
    ulong[]? _uBits; byte[]? _uLast; int _uCount; bool _uActive; int _uScans; int[]? _uResults;

    public RamSearch(Func<byte[]> capture, (int Start, int Length, int CpuBase)[] regions)
    {
        _capture = capture; Regions = regions;
        SpaceSize = regions.Max(r => r.Start + r.Length);
        _bits = new ulong[(SpaceSize + 63) / 64];
    }

    /// <summary>Search over the console's RAM (and PRG-RAM when <paramref name="includePrgRam"/> and the cartridge has any).</summary>
    public static RamSearch ForNes(Nes nes, bool includePrgRam)
    {
        var regs = new List<(int Start, int Length, int CpuBase)> { (0, 0x800, 0) };
        int prg = includePrgRam && nes.Cart != null ? Math.Min(nes.Mapper.SaveRam.Length, 0x2000) : 0;
        if (prg > 0) regs.Add((0x800, prg, 0x6000));
        int total = 0x800 + prg;
        return new RamSearch(() =>
        {
            var b = new byte[total];
            Array.Copy(nes.Ram, b, 0x800);
            if (prg > 0) Array.Copy(nes.Mapper.SaveRam, 0, b, 0x800, prg);
            return b;
        }, regs.ToArray());
    }

    /// <summary>Search over every <see cref="Systems.MemorySpace.Searchable"/> space of any core (work RAM and cartridge RAM), each
    /// shown at its <see cref="Systems.MemorySpace.BaseAddress"/>. The NES's spaces are the same as <see cref="ForNes"/> with PRG-RAM.</summary>
    public static RamSearch ForCore(Systems.IConsoleCore core)
    {
        ArgumentNullException.ThrowIfNull(core);
        var spaces = core.Memory.Where(m => m.Searchable && m.Size > 0).ToArray();
        if (spaces.Length == 0) throw new InvalidOperationException("This system has no memory to search");
        var regs = new (int Start, int Length, int CpuBase)[spaces.Length];
        int total = 0;
        for (int i = 0; i < spaces.Length; i++) { regs[i] = (total, spaces[i].Size, spaces[i].BaseAddress); total += spaces[i].Size; }
        return new RamSearch(() =>
        {
            var b = new byte[total];
            for (int i = 0; i < spaces.Length; i++) spaces[i].PeekBlock(0, b.AsSpan(regs[i].Start, regs[i].Length));
            return b;
        }, regs);
    }

    /// <summary>Snapshot of the whole search space right now (call under the emulation lock).</summary>
    public byte[] Capture() => _capture();

    public bool Active => _active;
    public int ScanCount => _scans;
    public int Count => _count;
    public RamFormat Format => _fmt;
    public bool CanUndo => _uBits != null;

    /// <summary>CPU address of result k.</summary>
    public int Address(int k) => ToCpu(_results[k]);
    public long ValueIn(int k, byte[] snapshot) => _fmt.Decode(snapshot, _results[k]);
    public long Previous(int k) => _fmt.Decode(_last, _results[k]);
    public long First(int k) => _fmt.Decode(_first, _results[k]);

    public int ToCpu(int idx)
    {
        foreach (var r in Regions) if (idx >= r.Start && idx < r.Start + r.Length) return r.CpuBase + idx - r.Start;
        return idx;
    }

    public void Reset()
    {
        _active = false; _count = 0; _scans = 0; _results = Array.Empty<int>();
        Array.Clear(_bits); _first = _last = Array.Empty<byte>();
        _uBits = null; _uLast = null; _uResults = null;
    }

    bool ValidStart(int idx)
    {
        foreach (var r in Regions)
            if (idx >= r.Start && idx < r.Start + r.Length) return idx + _fmt.Size <= r.Start + r.Length;
        return false;
    }

    void SaveUndo()
    {
        _uBits = (ulong[])_bits.Clone(); _uLast = _last; _uCount = _count; _uActive = _active; _uScans = _scans; _uResults = _results;
    }

    /// <summary>Restores the state before the last scan (undoing the first scan resets the search).</summary>
    public bool Undo()
    {
        if (_uBits == null) return false;
        _bits = _uBits; _last = _uLast!; _count = _uCount; _active = _uActive; _scans = _uScans; _results = _uResults!;
        if (!_active) { _first = _last = Array.Empty<byte>(); _count = 0; _results = Array.Empty<int>(); }
        _uBits = null; _uLast = null; _uResults = null;
        return true;
    }

    /// <summary>Starts a search with the given value layout. Compare must be a value comparison (Equal, Greater, ..., Between) or Unknown.</summary>
    public int FirstScan(RamFormat fmt, ScanCompare cmp, long v1 = 0, long v2 = 0)
    {
        if (cmp is ScanCompare.Increased or ScanCompare.Decreased or ScanCompare.IncreasedBy or ScanCompare.DecreasedBy
            or ScanCompare.Changed or ScanCompare.Unchanged or ScanCompare.EqualToFirst or ScanCompare.NotEqualToFirst)
            throw new ArgumentException("This comparison needs a previous scan");
        var snap = _capture();
        SaveUndo();
        _fmt = fmt;
        Array.Clear(_bits);
        _count = 0;
        for (int i = 0; i < SpaceSize; i++)
        {
            if (!ValidStart(i)) continue;
            long cur = fmt.Decode(snap, i);
            if (cur == RamFormat.Invalid) continue;
            if (cmp == ScanCompare.Unknown || Test(cmp, cur, cur, cur, v1, v2)) { _bits[i >> 6] |= 1UL << (i & 63); _count++; }
        }
        _uActive = false; // undoing the first scan resets the search
        _first = snap; _last = snap; _active = true; _scans = 1;
        BuildResults();
        return _count;
    }

    /// <summary>Filters the candidates against fresh memory. Throws when there is no first scan yet.</summary>
    public int NextScan(ScanCompare cmp, long v1 = 0, long v2 = 0)
    {
        if (!_active) throw new InvalidOperationException("No first scan");
        var snap = _capture();
        SaveUndo();
        int count = 0;
        for (int w = 0; w < _bits.Length; w++)
        {
            ulong bits = _bits[w];
            if (bits == 0) continue;
            ulong keep = 0;
            while (bits != 0)
            {
                int b = System.Numerics.BitOperations.TrailingZeroCount(bits);
                bits &= bits - 1;
                int i = w * 64 + b;
                long cur = _fmt.Decode(snap, i);
                if (cur == RamFormat.Invalid) continue;
                if (Test(cmp, cur, _fmt.Decode(_last, i), _fmt.Decode(_first, i), v1, v2)) { keep |= 1UL << b; count++; }
            }
            _bits[w] = keep;
        }
        _last = snap; _count = count; _scans++;
        BuildResults();
        return count;
    }

    static bool Test(ScanCompare c, long cur, long prev, long first, long v1, long v2) => c switch
    {
        ScanCompare.Equal => cur == v1,
        ScanCompare.NotEqual => cur != v1,
        ScanCompare.Greater => cur > v1,
        ScanCompare.Less => cur < v1,
        ScanCompare.GreaterOrEqual => cur >= v1,
        ScanCompare.LessOrEqual => cur <= v1,
        ScanCompare.Between => cur >= Math.Min(v1, v2) && cur <= Math.Max(v1, v2),
        ScanCompare.Increased => cur > prev,
        ScanCompare.Decreased => cur < prev,
        ScanCompare.IncreasedBy => cur - prev == v1,
        ScanCompare.DecreasedBy => prev - cur == v1,
        ScanCompare.Changed => cur != prev,
        ScanCompare.Unchanged => cur == prev,
        ScanCompare.EqualToFirst => cur == first,
        ScanCompare.NotEqualToFirst => cur != first,
        _ => true,
    };

    void BuildResults()
    {
        var r = new int[_count];
        int n = 0;
        for (int w = 0; w < _bits.Length; w++)
        {
            ulong bits = _bits[w];
            while (bits != 0) { r[n++] = w * 64 + System.Numerics.BitOperations.TrailingZeroCount(bits); bits &= bits - 1; }
        }
        _results = r;
    }
}

/// <summary>One address-list entry: where, how to interpret it, an optional frozen value.</summary>
public sealed class WatchEntry
{
    public int Address;
    public RamFormat Format = RamFormat.U8;
    public bool Hex;
    public string Description = "";
    public bool Frozen;
    public long FrozenValue;
}

/// <summary>
/// The user's address list (like Cheat Engine's table): read/poke values and freeze them. Frozen values are re-written by
/// <see cref="Nes.RunFrame"/> at the start of every frame (same mechanism and cost as RAM cheats; the game may change the value
/// during a frame, it is forced back at the next frame start). Suspended while netplay runs (see <see cref="CheatSet.Suspended"/>).
/// Not part of save states. Call <see cref="Changed"/> after editing <see cref="Items"/> or toggling Frozen.
/// </summary>
public sealed class WatchList
{
    public readonly List<WatchEntry> Items = new();
    WatchEntry[] _frozen = Array.Empty<WatchEntry>();

    public bool HasFrozen => _frozen.Length != 0;

    public void Changed() => _frozen = Items.Where(e => e.Frozen).ToArray();

    public WatchEntry Add(int address, RamFormat fmt, string description = "", bool hex = false)
    {
        var e = new WatchEntry { Address = address, Format = fmt, Description = description, Hex = hex };
        Items.Add(e);
        return e;
    }

    public static bool IsWritable(int addr) => addr >= 0 && (addr < 0x2000 || (addr >= 0x6000 && addr < 0x8000));

    /// <summary>Current value (side-effect free read); <see cref="RamFormat.Invalid"/> for bad BCD.</summary>
    public static long Read(Nes nes, WatchEntry e)
    {
        var b = new byte[e.Format.Size];
        for (int k = 0; k < b.Length; k++) b[k] = nes.Peek((ushort)((e.Address + k) & 0xFFFF));
        return e.Format.Decode(b, 0);
    }

    /// <summary>Writes a value into RAM/PRG-RAM now (no bus side effects).</summary>
    public static void Poke(Nes nes, WatchEntry e, long value)
    {
        var b = e.Format.Encode(value);
        for (int k = 0; k < b.Length; k++) nes.Poke((ushort)((e.Address + k) & 0xFFFF), b[k]);
    }

    /// <summary>Current value of an entry on any core: the NES as above, other cores through their CPU address space
    /// (<see cref="Systems.MemoryKind.Bus"/>, side-effect free).</summary>
    public static long Read(Systems.IConsoleCore core, WatchEntry e)
    {
        ArgumentNullException.ThrowIfNull(core);
        ArgumentNullException.ThrowIfNull(e);
        if (core is Nes nes) return Read(nes, e);
        var bus = Systems.ConsoleCoreExtensions.FindMemory(core, Systems.MemoryKind.Bus);
        var b = new byte[e.Format.Size];
        for (int k = 0; k < b.Length; k++) b[k] = bus?.Peek(e.Address + k) ?? 0;
        return e.Format.Decode(b, 0);
    }

    /// <summary>Writes a value on any core (RAM only, no side effects: the CPU address space's poke).</summary>
    public static void Poke(Systems.IConsoleCore core, WatchEntry e, long value)
    {
        ArgumentNullException.ThrowIfNull(core);
        ArgumentNullException.ThrowIfNull(e);
        if (core is Nes nes) { Poke(nes, e, value); return; }
        var bus = Systems.ConsoleCoreExtensions.FindMemory(core, Systems.MemoryKind.Bus);
        var b = e.Format.Encode(value);
        for (int k = 0; k < b.Length; k++) bus?.Poke(e.Address + k, b[k]);
    }

    /// <summary>Freezes / unfreezes on any core (see <see cref="SetFrozen(Nes, WatchEntry, bool, long?)"/>).</summary>
    public void SetFrozen(Systems.IConsoleCore core, WatchEntry e, bool frozen, long? value = null)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (frozen) e.FrozenValue = value ?? Read(core, e);
        if (e.FrozenValue == RamFormat.Invalid) e.FrozenValue = 0;
        e.Frozen = frozen;
        Changed();
    }

    /// <summary>Re-writes every frozen value on a core that is not the NES (the host calls it before each frame; the NES does it
    /// itself in <see cref="Nes.RunFrame"/>). Not while <paramref name="suspended"/> (netplay).</summary>
    public void ApplyTo(Systems.IConsoleCore core, bool suspended)
    {
        if (suspended || core is Nes) return;
        foreach (var e in _frozen) Poke(core, e, e.FrozenValue);
    }

    /// <summary>Re-writes every frozen value (called at frame start).</summary>
    internal void Apply(Nes nes)
    {
        foreach (var e in _frozen)
            if (IsWritable(e.Address)) Poke(nes, e, e.FrozenValue);
    }

    /// <summary>Freezes at the current value (or at <paramref name="value"/> when given), or unfreezes.</summary>
    public void SetFrozen(Nes nes, WatchEntry e, bool frozen, long? value = null)
    {
        if (frozen) e.FrozenValue = value ?? Read(nes, e);
        if (e.FrozenValue == RamFormat.Invalid) e.FrozenValue = 0;
        e.Frozen = frozen;
        Changed();
    }

    /// <summary>Adds one raw "AAAA=VV" RAM cheat per byte of the entry's frozen value (or current value when not frozen). Returns the number added/updated.</summary>
    public int ExportCheats(Nes nes, WatchEntry e)
    {
        long v = e.Frozen ? e.FrozenValue : Read(nes, e);
        if (v == RamFormat.Invalid) return 0;
        var b = e.Format.Encode(v);
        int n = 0;
        for (int k = 0; k < b.Length; k++)
        {
            int a = e.Address + k;
            if (!IsWritable(a)) continue;
            string desc = (e.Description.Length > 0 ? e.Description : "RAM search") + (b.Length > 1 ? $" [{k + 1}/{b.Length}]" : "");
            var old = nes.Cheats.Items.FirstOrDefault(c => c.Kind == CheatKind.Ram && c.Address == a);
            if (old != null) nes.Cheats.Items.Remove(old);
            nes.Cheats.Add($"{a:X4}={b[k]:X2}", desc);
            n++;
        }
        return n;
    }

    /// <summary>The same on any core: one raw RAM code "ADDR=VV" per byte, for the CPU's address space (the NES as above).
    /// Bytes outside the core's bus space, or on a core whose bus cannot be written, are skipped. Call under the emulation lock;
    /// the cheat list must hold the core's system's codes (<see cref="CheatSet.System"/>).</summary>
    public int ExportCheats(Systems.IConsoleCore core, CheatSet cheats, WatchEntry e)
    {
        ArgumentNullException.ThrowIfNull(core);
        ArgumentNullException.ThrowIfNull(cheats);
        ArgumentNullException.ThrowIfNull(e);
        if (core is Nes nes) return ExportCheats(nes, e);
        var bus = Systems.ConsoleCoreExtensions.FindMemory(core, Systems.MemoryKind.Bus);
        if (bus is not { CanWrite: true }) return 0;
        long v = e.Frozen ? e.FrozenValue : Read(core, e);
        if (v == RamFormat.Invalid) return 0;
        var b = e.Format.Encode(v);
        int n = 0;
        for (int k = 0; k < b.Length; k++)
        {
            long a = (long)e.Address + k;
            if (a < 0 || a >= bus.Size) continue;
            string desc = (e.Description.Length > 0 ? e.Description : "RAM search") + (b.Length > 1 ? $" [{k + 1}/{b.Length}]" : "");
            if (!CheatCodes.TryParse(cheats.System, $"{a:X4}={b[k]:X2}", out var c, out _)) continue;
            var old = cheats.Items.FirstOrDefault(x => x.Kind == CheatKind.Ram && x.Parts == null && x.Space == null && x.Size == 1 && x.Address == a);
            if (old != null) cheats.Items.Remove(old);
            c!.Description = desc;
            cheats.Items.Add(c);
            n++;
        }
        cheats.Changed();
        return n;
    }

    // ------------------------------------------------------------------ persistence (JSON, per ROM)
    public string ToJson()
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteStartArray("entries");
            foreach (var e in Items)
            {
                w.WriteStartObject();
                w.WriteNumber("address", e.Address);
                w.WriteNumber("size", e.Format.Size);
                w.WriteBoolean("signed", e.Format.Signed);
                w.WriteBoolean("bigEndian", e.Format.BigEndian);
                w.WriteBoolean("bcd", e.Format.Bcd);
                w.WriteBoolean("hex", e.Hex);
                w.WriteString("description", e.Description);
                w.WriteBoolean("frozen", e.Frozen);
                w.WriteNumber("frozenValue", e.FrozenValue);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    /// <summary>Replaces the list from <see cref="ToJson"/> output; malformed input leaves an empty list.</summary>
    /// <returns>False when the text is not a watch list (the list is then empty).</returns>
    public bool LoadJson(string json)
    {
        Items.Clear();
        bool ok = true;
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var j in doc.RootElement.GetProperty("entries").EnumerateArray())
            {
                int size = Math.Clamp(j.GetProperty("size").GetInt32(), 1, 4);
                Items.Add(new WatchEntry
                {
                    Address = Math.Max(0, j.GetProperty("address").GetInt32()), // the NES masks to 16 bits when it reads
                    Format = new RamFormat(size, j.GetProperty("signed").GetBoolean(), j.GetProperty("bigEndian").GetBoolean(), j.GetProperty("bcd").GetBoolean()),
                    Hex = j.GetProperty("hex").GetBoolean(),
                    Description = j.GetProperty("description").GetString() ?? "",
                    Frozen = j.GetProperty("frozen").GetBoolean(),
                    FrozenValue = j.GetProperty("frozenValue").GetInt64(),
                });
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException) { Items.Clear(); ok = false; }
        Changed();
        return ok;
    }
}
