using System.Text;
using NesCore.ChipStudio;
using NesCore.Nsf;

namespace MusicCore.Studio.Export;

/// <summary>
/// VGM files for the chips that have a VGM command (the VGM specification 1.71 as published with the format): SN76489 (50h, Game
/// Gear stereo 4Fh), YM2612 (52h / 53h), AY-3-8910 (A0h), Game Boy (B3h, register - FF10h), 2A03 (B4h: $4000-$401F as 00h-1Fh, FDS
/// $4080-$409E as 20h-3Eh, $4023 as 3Fh, the FDS wave $4040-$407F as 40h-7Fh; the header's FDS bit), HuC6280 (B9h) and POKEY (BBh).
/// Waits of 44 100 Hz samples (61h, 62h, 63h, 7xh), the loop offset and a GD3 tag. The SID and the S-DSP have no VGM command, and
/// nor do the 2A03's VRC6, MMC5, Namco 163 and 5B: their writes are left out and named.
/// <para>Reading takes the same commands back into one <see cref="RegisterLog"/> per chip (the chip loop plays VGM files that
/// way); everything else in a file is skipped by its length.</para>
/// </summary>
public static class VgmFile
{
    const int Rate = 44100;
    const int HeaderSize = 0x100;

    /// <summary>True when <paramref name="kind"/> has a VGM command.</summary>
    public static bool HasCommand(ChipKind kind) => kind is not (ChipKind.Sid or ChipKind.SDsp);

    /// <summary>A VGM file of the logs (one per chip, at most one of each kind; times in any tick rate, written at 44 100 Hz).
    /// <paramref name="loopSample"/>: where the file loops, in 44 100 Hz samples (-1: no loop). What was left out is added to
    /// <paramref name="skipped"/> ("a second YM2612", "SID 6581 (no VGM command)").</summary>
    public static byte[] Write(IReadOnlyList<RegisterLog> logs, string title = "", string author = "", string game = "", long loopSample = -1, List<string>? skipped = null)
    {
        ArgumentNullException.ThrowIfNull(logs);
        var skippedList = skipped ?? [];
        var h = new byte[HeaderSize];
        "Vgm "u8.CopyTo(h);
        Put(h, 0x08, 0x171);
        Put(h, 0x24, 60);
        Put(h, 0x34, HeaderSize - 0x34);
        var events = new List<(long Time, int Order, byte[] Cmd)>();
        int order = 0;
        var seen = new HashSet<ChipKind>();
        foreach (var log in logs)
        {
            if (!HasCommand(log.Chip)) { skippedList.Add(SoundChips.Name(log.Chip, log.Variant) + " (no VGM command)"); continue; }
            if (!seen.Add(log.Chip)) { skippedList.Add("a second " + SoundChips.Name(log.Chip) + " (one of each chip)"); continue; }
            uint clock = (uint)Math.Round(log.ClockHz);
            switch (log.Chip)
            {
                case ChipKind.Sn76489: Put(h, 0x0C, clock); h[0x28] = 0x09; h[0x2A] = 16; h[0x2B] = 0; break;
                case ChipKind.Ym2612: Put(h, 0x2C, clock); break;
                case ChipKind.Ay8910: Put(h, 0x74, clock); h[0x78] = 0x00; h[0x79] = 0x01; break;
                case ChipKind.GbApu: Put(h, 0x80, clock); break;
                case ChipKind.Apu2A03: Put(h, 0x84, clock | ((log.Variant & (int)NsfChips.Fds) != 0 ? 0x80000000u : 0)); break;
                case ChipKind.HuC6280: Put(h, 0xA4, clock); break;
                case ChipKind.Pokey: Put(h, 0xB0, clock); break;
            }
            int dropped = 0;
            void Add(long t, RegisterWrite w)
            {
                var cmd = Command(log.Chip, w.Register, w.Value);
                if (cmd == null) { dropped++; return; }
                events.Add((t, order++, cmd));
            }
            foreach (var w in log.Initial) Add(0, w);
            foreach (var w in log.Writes) Add((long)Math.Round(w.Time * (double)Rate / log.TickHz), w);
            if (dropped > 0) skippedList.Add($"{dropped} writes of {SoundChips.Name(log.Chip, log.Variant)} to parts without a VGM command");
        }
        events.Sort((a, b) => a.Time != b.Time ? a.Time.CompareTo(b.Time) : a.Order.CompareTo(b.Order));
        long end = logs.Count == 0 ? 0 : logs.Max(l => (long)Math.Round(l.Length * (double)Rate / l.TickHz));
        if (events.Count > 0) end = Math.Max(end, events[^1].Time);
        using var body = new MemoryStream();
        long now = 0, loopAt = -1;
        int e = 0;
        bool loopNeeded = loopSample >= 0 && loopSample <= end;
        while (e < events.Count || now < end)
        {
            if (loopNeeded && loopAt < 0 && now >= loopSample) loopAt = HeaderSize + body.Length;
            long next = e < events.Count ? events[e].Time : end;
            if (loopNeeded && loopAt < 0 && loopSample < next) next = loopSample;
            if (next > now) { Wait(body, next - now); now = next; continue; }
            while (e < events.Count && events[e].Time <= now) body.Write(events[e++].Cmd);
        }
        if (loopNeeded && loopAt < 0) loopAt = HeaderSize + body.Length;
        body.WriteByte(0x66);
        Put(h, 0x18, (uint)end);
        if (loopAt >= 0) { Put(h, 0x1C, (uint)(loopAt - 0x1C)); Put(h, 0x20, (uint)(end - loopSample)); }
        var gd3 = Gd3(title, game, author);
        long gd3At = HeaderSize + body.Length;
        Put(h, 0x14, (uint)(gd3At - 0x14));
        long total = gd3At + gd3.Length;
        Put(h, 0x04, (uint)(total - 4));
        var file = new byte[total];
        h.CopyTo(file, 0);
        body.ToArray().CopyTo(file, HeaderSize);
        gd3.CopyTo(file, gd3At);
        return file;
    }

    static byte[]? Command(ChipKind kind, int reg, byte v) => kind switch
    {
        ChipKind.Sn76489 => reg == 0 ? [0x50, v] : reg == 1 ? [0x4F, v] : null,
        ChipKind.Ym2612 => [(byte)(0x52 + (reg >> 8 & 1)), (byte)reg, v],
        ChipKind.Ay8910 => reg is >= 0 and <= 15 ? [0xA0, (byte)reg, v] : null,
        ChipKind.GbApu => reg is >= 0xFF10 and <= 0xFF3F ? [0xB3, (byte)(reg - 0xFF10), v] : null,
        ChipKind.Apu2A03 => NesReg(reg) is int a ? [0xB4, (byte)a, v] : null,
        ChipKind.HuC6280 => reg is >= 0 and <= 15 ? [0xB9, (byte)reg, v] : null,
        ChipKind.Pokey => reg is >= 0 and <= 15 ? [0xBB, (byte)reg, v] : null,
        _ => null,
    };

    static int? NesReg(int a) => a switch
    {
        >= 0x4000 and <= 0x401F => a - 0x4000,
        >= 0x4080 and <= 0x409E => a - 0x4080 + 0x20,
        0x4023 => 0x3F,
        >= 0x4040 and <= 0x407F => a - 0x4040 + 0x40,
        _ => null,
    };

    static int NesAddress(int r) => r switch { <= 0x1F => 0x4000 + r, <= 0x3E => 0x4080 + r - 0x20, 0x3F => 0x4023, _ => 0x4040 + r - 0x40 };

    static void Wait(Stream s, long n)
    {
        while (n > 0)
        {
            if (n == 735) { s.WriteByte(0x62); return; }
            if (n == 882) { s.WriteByte(0x63); return; }
            if (n <= 16) { s.WriteByte((byte)(0x70 + n - 1)); return; }
            int k = (int)Math.Min(n, 65535);
            s.WriteByte(0x61); s.WriteByte((byte)k); s.WriteByte((byte)(k >> 8));
            n -= k;
        }
    }

    static byte[] Gd3(string title, string game, string author)
    {
        var s = new StringBuilder();
        foreach (var x in new[] { title, "", game, "", "", "", author, "", "", "BeamRacer chip studio", "" }) s.Append(x).Append('\0');
        var text = Encoding.Unicode.GetBytes(s.ToString());
        var g = new byte[12 + text.Length];
        "Gd3 "u8.CopyTo(g);
        Put(g, 4, 0x100);
        Put(g, 8, (uint)text.Length);
        text.CopyTo(g, 12);
        return g;
    }

    static void Put(byte[] d, int at, uint v) => BitConverter.TryWriteBytes(d.AsSpan(at, 4), v);

    /// <summary>The writes of a VGM file, one log per chip it has (and BeamRacer plays), at 44 100 Hz ticks; the length runs to the end
    /// of the data. A gzipped file (VGZ) is read too. Refuses a damaged file with <see cref="InvalidDataException"/>.</summary>
    public static List<RegisterLog> Read(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        var d = file.Length >= 2 && file[0] == 0x1F && file[1] == 0x8B ? Gunzip(file) : file;
        if (d.Length < 0x40 || !d.AsSpan(0, 4).SequenceEqual("Vgm "u8)) throw new InvalidDataException("Not a VGM file.");
        uint U32(int at) => at + 4 <= d.Length ? BitConverter.ToUInt32(d, at) : 0;
        uint version = U32(0x08);
        long start = version >= 0x150 && U32(0x34) != 0 ? 0x34L + U32(0x34) : 0x40;
        long end = Math.Min(d.Length, 4L + U32(0x04));
        if (start < 0x40 || start >= d.Length) throw new InvalidDataException("The VGM data offset points outside the file.");
        uint Clock(int at) => at + 4 <= start ? U32(at) & 0x3FFFFFFF : 0;
        var logs = new Dictionary<ChipKind, RegisterLog>();
        void Chip(ChipKind k, uint clock, int variant = 0) { if (clock != 0) logs[k] = new RegisterLog { Chip = k, ClockHz = clock, TickHz = Rate, Variant = variant }; }
        Chip(ChipKind.Sn76489, Clock(0x0C));
        if (version >= 0x110) Chip(ChipKind.Ym2612, Clock(0x2C));
        Chip(ChipKind.Ay8910, Clock(0x74));
        Chip(ChipKind.GbApu, Clock(0x80));
        Chip(ChipKind.Apu2A03, Clock(0x84), (U32(0x84) & 0x80000000) != 0 && start > 0x88 ? (int)NsfChips.Fds : 0);
        Chip(ChipKind.HuC6280, Clock(0xA4));
        Chip(ChipKind.Pokey, Clock(0xB0));
        long t = 0;
        int p = (int)start, writes = 0;
        void Add(ChipKind k, int reg, byte v)
        {
            if (!logs.TryGetValue(k, out var log)) return;
            if (++writes > RegisterLog.MaxWrites) throw new InvalidDataException("The VGM file has more writes than a chip log holds.");
            log.Writes.Add(new RegisterWrite(t, reg, v));
        }
        while (p < end)
        {
            byte op = d[p];
            int len = op switch
            {
                0x4F or 0x50 => 2, 0x51 or 0x52 or 0x53 => 3, 0x61 => 3, 0x62 or 0x63 or 0x66 => 1, 0x67 => 7, 0x68 => 12,
                >= 0x70 and <= 0x8F => 1, 0x90 or 0x91 or 0x95 => 5, 0x92 => 6, 0x93 => 11, 0x94 => 2,
                >= 0x30 and <= 0x3F => 2, >= 0x40 and <= 0x4E => 3, >= 0x54 and <= 0x5F => 3, >= 0xA0 and <= 0xBF => 3,
                >= 0xC0 and <= 0xDF => 4, >= 0xE0 and <= 0xFF => 5, _ => -1,
            };
            if (len < 0 || op == 0x66) break;
            if (p + len > end) throw new InvalidDataException("The VGM data ends inside a command.");
            byte a = len > 1 ? d[p + 1] : (byte)0, b = len > 2 ? d[p + 2] : (byte)0;
            switch (op)
            {
                case 0x4F: Add(ChipKind.Sn76489, 1, a); break;
                case 0x50: Add(ChipKind.Sn76489, 0, a); break;
                case 0x52: case 0x53: Add(ChipKind.Ym2612, (op - 0x52) << 8 | a, b); break;
                case 0x61: t += a | b << 8; break;
                case 0x62: t += 735; break;
                case 0x63: t += 882; break;
                case 0x67:
                    long size = BitConverter.ToUInt32(d, p + 3) & 0x7FFFFFFF;
                    if (p + 7 + size > end) throw new InvalidDataException("A VGM data block runs past the end of the data.");
                    p += (int)(7 + size);
                    continue;
                case >= 0x70 and <= 0x7F: t += (op & 0xF) + 1; break;
                case >= 0x80 and <= 0x8F: t += op & 0xF; break; // YM2612 DAC from a data block: the wait only (the samples are not kept)
                case 0xA0 when (a & 0x80) == 0: Add(ChipKind.Ay8910, a & 0x0F, b); break;
                case 0xB3 when (a & 0x80) == 0 && a <= 0x2F: Add(ChipKind.GbApu, 0xFF10 + a, b); break;
                case 0xB4 when (a & 0x80) == 0: Add(ChipKind.Apu2A03, NesAddress(a), b); break;
                case 0xB9 when (a & 0x80) == 0: Add(ChipKind.HuC6280, a & 0x0F, b); break;
                case 0xBB when (a & 0x80) == 0: Add(ChipKind.Pokey, a & 0x0F, b); break;
            }
            p += len;
        }
        foreach (var log in logs.Values) log.Length = t;
        return [.. logs.Values];
    }

    static byte[] Gunzip(byte[] gz)
    {
        using var z = new System.IO.Compression.GZipStream(new MemoryStream(gz), System.IO.Compression.CompressionMode.Decompress);
        using var o = new MemoryStream();
        var buf = new byte[65536];
        int n;
        try
        {
            while ((n = z.Read(buf, 0, buf.Length)) > 0)
            {
                if (o.Length + n > 64 << 20) throw new InvalidDataException("The VGZ file inflates past 64 MB.");
                o.Write(buf, 0, n);
            }
        }
        catch (InvalidDataException) { throw; }
        catch (IOException e) { throw new InvalidDataException("The VGZ file is damaged: " + e.Message, e); }
        return o.ToArray();
    }

    /// <summary>The chip the 2A03 variant can put in a VGM: the base APU and the FDS (the other expansions are left out).</summary>
    public static int VgmVariant(int variant) => variant & (int)NsfChips.Fds;
}
