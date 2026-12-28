using System.Text;

namespace MusicCore.Studio.Midi;

/// <summary>One note of a MIDI file: when it starts and ends (seconds and ticks), its key and velocity, its channel and track.</summary>
public readonly record struct MidiNote(int Track, int Channel, int Key, int Velocity, long StartTick, long EndTick, double Start, double End, int Program);

/// <summary>
/// A Standard MIDI File (format 0, 1 or 2), read from the MIDI Manufacturers Association's published SMF description: the
/// "MThd" header (format, track count, division in ticks per quarter note or SMPTE frames), "MTrk" chunks of events with
/// variable-length delta times, running status, meta events (tempo 51h, track name 03h, end of track 2Fh) and system-exclusive
/// events (skipped). Notes are paired note-on / note-off (a note-on with velocity 0 is an off) per track, channel and key,
/// oldest first; a note still on at the end of its track ends there. Times in seconds follow the tempo map (one map for the
/// whole file, from every track's tempo events, as format 1 has it).
/// </summary>
public sealed class MidiFile
{
    /// <summary>The largest file read (16 MB).</summary>
    public const int MaxBytes = 16 << 20;
    /// <summary>The most tracks and the most notes read.</summary>
    public const int MaxTracks = 256, MaxNotes = 500_000;

    /// <summary>0, 1 or 2.</summary>
    public int Format { get; private set; }
    /// <summary>Ticks per quarter note (or, for SMPTE time, ticks per second).</summary>
    public int Division { get; private set; }
    /// <summary>True when the division is SMPTE frames rather than quarter notes.</summary>
    public bool Smpte { get; private set; }
    /// <summary>The tracks' names ("" where a track has none), one per MTrk chunk.</summary>
    public List<string> TrackNames { get; } = [];
    /// <summary>Every note, in start order.</summary>
    public List<MidiNote> Notes { get; } = [];
    /// <summary>The tempo changes: tick and microseconds per quarter note (a file without any plays at 500000, 120 BPM).</summary>
    public List<(long Tick, int MicrosPerQuarter)> Tempos { get; } = [];

    /// <summary>The first tempo in beats a minute.</summary>
    public double Bpm => 60_000_000.0 / (Tempos.Count > 0 ? Tempos[0].MicrosPerQuarter : 500_000);

    /// <summary>Reads a MIDI file. Refuses a damaged or foreign one with <see cref="InvalidDataException"/>.</summary>
    public static MidiFile Parse(ReadOnlySpan<byte> d)
    {
        if (d.Length > MaxBytes) throw new InvalidDataException($"The MIDI file is larger than {MaxBytes >> 20} MB.");
        // a RIFF MIDI file (RMID) wraps the SMF in a "data" chunk
        if (d.Length >= 20 && d[..4].SequenceEqual("RIFF"u8) && d.Slice(8, 4).SequenceEqual("RMID"u8)) d = Rmid(d);
        if (d.Length < 14 || !d[..4].SequenceEqual("MThd"u8)) throw new InvalidDataException("Not a MIDI file (no MThd header).");
        long hlen = Be32(d, 4);
        if (hlen < 6 || 8 + hlen > d.Length) throw new InvalidDataException("The MIDI header is cut short.");
        var m = new MidiFile { Format = Be16(d, 8) };
        int ntrks = Be16(d, 10), div = Be16(d, 12);
        if (m.Format > 2) throw new InvalidDataException($"MIDI format {m.Format} is not 0, 1 or 2.");
        if (ntrks == 0 || ntrks > MaxTracks) throw new InvalidDataException($"The MIDI file has {ntrks} tracks (1-{MaxTracks} are read).");
        if ((div & 0x8000) != 0)
        {
            int fps = -(sbyte)(div >> 8), perFrame = div & 0xFF;
            if (fps is not (24 or 25 or 29 or 30) || perFrame == 0) throw new InvalidDataException("The MIDI file's SMPTE time division is not valid.");
            m.Smpte = true;
            m.Division = (fps == 29 ? 30 : fps) * perFrame;
        }
        else
        {
            if (div == 0) throw new InvalidDataException("The MIDI file's time division is 0.");
            m.Division = div;
        }
        long p = 8 + hlen;
        var raw = new List<RawNote>();
        int track = 0;
        while (p + 8 <= d.Length && track < ntrks)
        {
            long len = Be32(d, (int)p + 4);
            bool mtrk = d.Slice((int)p, 4).SequenceEqual("MTrk"u8);
            long body = p + 8;
            if (body + len > d.Length) throw new InvalidDataException($"MIDI track {track + 1} runs past the end of the file.");
            if (mtrk) { m.ReadTrack(d.Slice((int)body, (int)len), track, raw); track++; }
            p = body + len; // unknown chunks are skipped, as the format allows
        }
        if (track == 0) throw new InvalidDataException("The MIDI file has no tracks.");
        m.Tempos.Sort((a, b) => a.Tick.CompareTo(b.Tick));
        foreach (var n in raw.OrderBy(n => n.Start).ThenBy(n => n.Track).ThenBy(n => n.Key))
            m.Notes.Add(new MidiNote(n.Track, n.Channel, n.Key, n.Velocity, n.Start, n.End, m.Seconds(n.Start), m.Seconds(n.End), n.Program));
        return m;
    }

    readonly record struct RawNote(int Track, int Channel, int Key, int Velocity, long Start, long End, int Program);

    void ReadTrack(ReadOnlySpan<byte> t, int track, List<RawNote> notes)
    {
        int p = 0, status = 0;
        long tick = 0;
        string name = "";
        var open = new Dictionary<int, Queue<(long Start, int Velocity)>>();
        var program = new int[16];
        while (p < t.Length)
        {
            long delta = Vlq(t, ref p);
            tick += delta;
            if (tick > int.MaxValue * 64L) throw new InvalidDataException($"MIDI track {track + 1} runs too long.");
            if (p >= t.Length) break;
            int b = t[p];
            if (b >= 0x80) { p++; if (b < 0xF0) status = b; }
            else if (status == 0) throw new InvalidDataException($"MIDI track {track + 1} starts with data and no status (running status with nothing before it).");
            else b = status;
            if (b == 0xFF)
            {
                if (p >= t.Length) throw new InvalidDataException($"MIDI track {track + 1} ends inside a meta event.");
                int type = t[p++];
                long len = Vlq(t, ref p);
                if (p + len > t.Length) throw new InvalidDataException($"A meta event of MIDI track {track + 1} runs past the track's end.");
                var data = t.Slice(p, (int)len);
                p += (int)len;
                if (type == 0x51 && len == 3) Tempos.Add((tick, Math.Max(1, data[0] << 16 | data[1] << 8 | data[2])));
                else if (type == 0x03 && name.Length == 0) name = Encoding.Latin1.GetString(data[..Math.Min(data.Length, 64)]).Trim();
                else if (type == 0x2F) break;
                status = 0; // meta and sysex events cancel running status
                continue;
            }
            if (b is 0xF0 or 0xF7)
            {
                long len = Vlq(t, ref p);
                if (p + len > t.Length) throw new InvalidDataException($"A system-exclusive event of MIDI track {track + 1} runs past the track's end.");
                p += (int)len;
                status = 0;
                continue;
            }
            if (b >= 0xF0) throw new InvalidDataException($"MIDI track {track + 1} holds a system message ({b:X2}h) a file may not.");
            int ch = b & 0xF, kind = b >> 4;
            int need = kind is 0xC or 0xD ? 1 : 2;
            if (p + need > t.Length) throw new InvalidDataException($"MIDI track {track + 1} ends inside an event.");
            int d1 = t[p] & 0x7F, d2 = need == 2 ? t[p + 1] & 0x7F : 0;
            p += need;
            int key = ch << 7 | d1;
            if (kind == 0x9 && d2 > 0)
            {
                if (!open.TryGetValue(key, out var q)) open[key] = q = new Queue<(long, int)>();
                q.Enqueue((tick, d2));
            }
            else if (kind == 0x8 || kind == 0x9)
            {
                if (open.TryGetValue(key, out var q) && q.Count > 0)
                {
                    var (start, vel) = q.Dequeue();
                    Add(notes, new RawNote(track, ch, d1, vel, start, Math.Max(tick, start + 1), program[ch]));
                }
            }
            else if (kind == 0xC) program[ch] = d1;
        }
        foreach (var (key, q) in open)
            while (q.Count > 0)
            {
                var (start, vel) = q.Dequeue();
                Add(notes, new RawNote(track, key >> 7, key & 0x7F, vel, start, Math.Max(tick, start + 1), program[key >> 7]));
            }
        TrackNames.Add(name);
    }

    static void Add(List<RawNote> notes, RawNote n)
    {
        if (notes.Count >= MaxNotes) throw new InvalidDataException($"The MIDI file has more than {MaxNotes:N0} notes.");
        notes.Add(n);
    }

    /// <summary>Seconds at tick <paramref name="tick"/>, through the tempo map.</summary>
    public double Seconds(long tick)
    {
        if (Smpte) return tick / (double)Division;
        double s = 0;
        long at = 0;
        int tempo = 500_000;
        foreach (var (t, us) in Tempos)
        {
            if (t >= tick) break;
            s += (t - at) * (double)tempo / Division / 1e6;
            at = t; tempo = us;
        }
        return s + (tick - at) * (double)tempo / Division / 1e6;
    }

    static long Vlq(ReadOnlySpan<byte> d, ref int p)
    {
        long v = 0;
        for (int i = 0; i < 4; i++)
        {
            if (p >= d.Length) throw new InvalidDataException("A MIDI track ends inside a number.");
            byte b = d[p++];
            v = v << 7 | (uint)(b & 0x7F);
            if ((b & 0x80) == 0) return v;
        }
        throw new InvalidDataException("A MIDI number is longer than four bytes.");
    }

    static int Be16(ReadOnlySpan<byte> d, int at) => d[at] << 8 | d[at + 1];
    static long Be32(ReadOnlySpan<byte> d, int at) => (long)d[at] << 24 | (long)d[at + 1] << 16 | (long)d[at + 2] << 8 | d[at + 3];

    static ReadOnlySpan<byte> Rmid(ReadOnlySpan<byte> d)
    {
        int p = 12;
        while (p + 8 <= d.Length)
        {
            long len = BitConverter.ToUInt32(d.Slice(p + 4, 4));
            if (d.Slice(p, 4).SequenceEqual("data"u8) && p + 8 + len <= d.Length) return d.Slice(p + 8, (int)len);
            p += 8 + (int)Math.Min(len + (len & 1), d.Length);
        }
        throw new InvalidDataException("The RIFF MIDI file has no data chunk.");
    }
}
