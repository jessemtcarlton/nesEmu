using MusicCore.Studio;
using MusicCore.Studio.Export;
using MusicCore.Studio.Midi;
using NesCore.ChipStudio;

// The MIDI parser and transcoder, and hostile input for every chip-studio parser (ChipStudioTest.cs has the runner).
static partial class ChipStudioTest
{
    /// <summary>A Standard MIDI File built by hand: each track a list of (delta ticks, event bytes).</summary>
    static byte[] Smf(int format, int division, params List<(int Delta, byte[] Event)>[] tracks)
    {
        var o = new List<byte>();
        void U32(int v) { o.Add((byte)(v >> 24)); o.Add((byte)(v >> 16)); o.Add((byte)(v >> 8)); o.Add((byte)v); }
        o.AddRange("MThd"u8.ToArray()); U32(6);
        o.AddRange([0, (byte)format, 0, (byte)tracks.Length, (byte)(division >> 8), (byte)division]);
        foreach (var t in tracks)
        {
            var d = new List<byte>();
            foreach (var (delta, ev) in t)
            {
                var vlq = new List<byte> { (byte)(delta & 0x7F) };
                for (int v = delta >> 7; v > 0; v >>= 7) vlq.Insert(0, (byte)(0x80 | v & 0x7F));
                d.AddRange(vlq); d.AddRange(ev);
            }
            d.AddRange([0, 0xFF, 0x2F, 0]);
            o.AddRange("MTrk"u8.ToArray()); U32(d.Count); o.AddRange(d);
        }
        return [.. o];
    }

    static List<(int, byte[])> Notes(int channel, int length, bool running, params int[] keys)
    {
        var t = new List<(int, byte[])>();
        bool first = true;
        foreach (int k in keys)
        {
            t.Add((0, running && !first ? [(byte)k, 100] : [(byte)(0x90 | channel), (byte)k, 100]));
            t.Add((length, running ? [(byte)k, 0] : [(byte)(0x80 | channel), (byte)k, 64])); // running status: note on, velocity 0
            first = false;
        }
        return t;
    }

    internal static byte[] TestMidiForDebug() => TestMidi();

    static byte[] TestMidi()
    {
        var conductor = new List<(int, byte[])> { (0, [0xFF, 0x03, 4, (byte)'S', (byte)'o', (byte)'n', (byte)'g']), (0, [0xFF, 0x51, 3, 0x07, 0xA1, 0x20]) }; // 120 BPM
        var melody = Notes(0, 96, false, 72, 76, 79, 84);
        melody.Insert(0, (0, [0xFF, 0x03, 6, (byte)'M', (byte)'e', (byte)'l', (byte)'o', (byte)'d', (byte)'y']));
        melody.Insert(1, (0, [0xC0, 80]));
        melody.Insert(2, (0, [0xF0, 3, 0x7E, 0x7F, 0xF7])); // a sysex, skipped
        var bass = Notes(1, 192, true, 36, 43);
        var drums = Notes(9, 48, false, 36, 38, 42, 38);
        // a chord of six notes on one channel (more than a chip has voices)
        var chord = new List<(int, byte[])>();
        foreach (int k in new[] { 60, 64, 67, 70, 74, 77 }) chord.Add((0, [0x92, (byte)k, 90]));
        chord.Add((384, [0x82, 60, 0]));
        foreach (int k in new[] { 64, 67, 70, 74, 77 }) chord.Add((0, [0x82, (byte)k, 0]));
        return Smf(1, 96, conductor, melody, bass, drums, chord);
    }

    /// <summary>The parser reads notes, tempo, names and running status; the transcoder places the notes on the rows they fall on,
    /// keeps a chord's highest notes when the chip has too few voices, puts drums on the noise track and moves notes out of a
    /// chip's range by octaves.</summary>
    static void Midi()
    {
        var m = MidiFile.Parse(TestMidi());
        Check("midi: header and tracks", m.Format == 1 && m.Division == 96 && !m.Smpte && m.TrackNames.Contains("Melody"), $"(format {m.Format}, division {m.Division})");
        Check("midi: the notes", m.Notes.Count == 4 + 2 + 4 + 6, $"({m.Notes.Count} notes)");
        var bass = m.Notes.Where(n => n.Channel == 1).OrderBy(n => n.StartTick).ToList();
        Check("midi: running status and velocity 0 as note off", bass.Count == 2 && bass[0].Key == 36 && bass[0].EndTick == 192 && bass[1].StartTick == 192);
        var mel = m.Notes.Where(n => n.Channel == 0).OrderBy(n => n.StartTick).ToList();
        Check("midi: tempo gives the times", Math.Abs(mel[1].Start - 0.5) < 1e-6 && Math.Abs(mel[3].End - 2.0) < 1e-6 && mel[0].Program == 80, $"({mel[1].Start:0.000} s, {mel[3].End:0.000} s)");
        var parts = MidiTranscoder.Parts(m);
        Check("midi: parts per track and channel", parts.Count == 4 && parts.Any(p => p.Channel == 2 && p.Polyphony == 6), $"({parts.Count} parts)");

        var (song, rep) = MidiTranscoder.Transcode(m, [(ChipKind.Apu2A03, 0)]);
        var p0 = song.Patterns[song.Order[0]];
        Check("midi: rows per beat", song.TickHz == 2 * 4 * 6, $"(tick {song.TickHz} Hz)");
        int melodyTrack = Enumerable.Range(0, song.TrackCount).FirstOrDefault(t => Enumerable.Range(0, 16).Count(r => p0[t, r].Note is > 0 and < Cell.Off) == 4 && p0[t, 4].Note == Cell.NoteOfKey(76));
        Check("midi: notes on their rows", p0[melodyTrack, 0].Note == Cell.NoteOfKey(72) && p0[melodyTrack, 4].Note == Cell.NoteOfKey(76) && p0[melodyTrack, 12].Note == Cell.NoteOfKey(84),
            $"(track {melodyTrack}: {p0[melodyTrack, 0]} / {p0[melodyTrack, 4]} / {p0[melodyTrack, 12]})");
        Check("midi: drums on the noise track", Enumerable.Range(0, 16).Any(r => p0[3, r].Note is > 0 and < Cell.Off), "(2A03 noise)");
        Check("midi: a chord wider than the chip loses notes", rep.NotesDropped > 0 && rep.NotesPlaced + rep.NotesDropped == rep.NotesIn, $"({rep.NotesIn} in, {rep.NotesPlaced} placed, {rep.NotesDropped} dropped)");

        // a note too low for every SN76489 tone track (below 109 Hz) is moved up by octaves
        var low = MidiFile.Parse(Smf(0, 96, Notes(0, 96, false, 24)));
        var (gs, grep) = MidiTranscoder.Transcode(low, [(ChipKind.Sn76489, 0)]);
        int key = Cell.MidiKey(gs.Patterns[gs.Order[0]][0, 0].Note);
        Check("midi: out of range moves by octaves", grep.NotesTransposed == 1 && key > 24 && (key - 24) % 12 == 0 && Cell.Hz(Cell.NoteOfKey(key)) >= 109, $"(key {key})");
        // the manual map puts a part where it is told
        var opt = new TranscodeOptions();
        int melodyPart = parts.First(p => p.Channel == 0).Index;
        opt.Tracks[melodyPart] = [2];
        var (ms, _) = MidiTranscoder.Transcode(m, [(ChipKind.Apu2A03, 0)], opt);
        Check("midi: manual track map", ms.Patterns[ms.Order[0]][2, 0].Note == Cell.NoteOfKey(72), $"({ms.Patterns[ms.Order[0]][2, 0]})");
        Check("midi: the song plays", Rms(SongExport.Render(song, 0, 2)) > 0.01);
        Check("midi: SMPTE division", MidiFile.Parse(Smf(0, 0xE728, Notes(0, 40, false, 60))).Smpte);
    }

    // ------------------------------------------------------------------ hostile input

    /// <summary>Damaged chip logs, MIDI files, songs and VGM files are refused with InvalidDataException (or read), never with
    /// another exception, a hang or a huge allocation.</summary>
    static void Hostile()
    {
        var rng = new Random(1234);
        var song = Busy(ChipKind.Apu2A03, AllExpansions);
        song.AddChip(ChipKind.Ym2612);
        var logs = SongExport.Logs(song, out long loop);
        byte[] chiplog = logs[0].ToBytes(), midi = TestMidi(), vgm = VgmFile.Write(logs, "", "", "", loop);
        string text = SongFile.Write(song);
        void Fuzz(string name, byte[] good, Action<byte[]> parse)
        {
            int refused = 0, other = 0;
            string first = "";
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 1500; i++)
            {
                byte[] d = rng.Next(4) switch
                {
                    0 => good[..rng.Next(good.Length)],
                    1 => [.. good, .. Enumerable.Range(0, rng.Next(64)).Select(_ => (byte)rng.Next(256))],
                    _ => (byte[])good.Clone(),
                };
                for (int k = rng.Next(1, 8); k > 0 && d.Length > 0; k--) d[rng.Next(d.Length)] = (byte)rng.Next(256);
                if (rng.Next(8) == 0 && d.Length > 16) BitConverter.TryWriteBytes(d.AsSpan(rng.Next(d.Length - 4)), rng.Next(2) == 0 ? int.MaxValue : -1);
                try { parse(d); }
                catch (InvalidDataException) { refused++; }
                catch (Exception e) { if (other++ == 0) first = e.GetType().Name + ": " + e.Message; }
            }
            Check($"hostile {name}", other == 0 && watch.Elapsed.TotalSeconds < 60, $"({refused} refused, {other} other{(first.Length > 0 ? ": " + first : "")}, {watch.Elapsed.TotalSeconds:0.0} s)");
        }
        Fuzz("chip log", chiplog, d => RegisterLog.Load(d));
        Fuzz("MIDI", midi, d => { var m = MidiFile.Parse(d); MidiTranscoder.Transcode(m, [(ChipKind.Apu2A03, 0)]); });
        Fuzz("VGM", vgm, d => VgmFile.Read(d));
        Fuzz("song", System.Text.Encoding.UTF8.GetBytes(text), d => SongFile.Read(System.Text.Encoding.UTF8.GetString(d)));
        var lines = text.Split('\n');
        int bad = 0;
        string firstBad = "";
        for (int i = 0; i < 600; i++)
        {
            var l = (string[])lines.Clone();
            int at = rng.Next(l.Length);
            var parts = l[at].Split(' ');
            parts[rng.Next(parts.Length)] = rng.Next(5) switch { 0 => "-1", 1 => "99999999999", 2 => "NaN", 3 => "", _ => "zz" };
            l[at] = string.Join(' ', parts);
            try { SongFile.Read(string.Join('\n', l)); }
            catch (InvalidDataException) { }
            catch (Exception e) { if (bad++ == 0) firstBad = $"line {at}: {e.GetType().Name}: {e.Message}"; }
        }
        Check("hostile song fields", bad == 0, firstBad);
        Check("hostile: a huge write count is refused before allocating", Throws<InvalidDataException>(() =>
        {
            // an empty log ends with its write count
            var log = new RegisterLog { Chip = ChipKind.Apu2A03, ClockHz = 1, TickHz = 1 };
            var h = log.ToBytes();
            BitConverter.TryWriteBytes(h.AsSpan(h.Length - 4), int.MaxValue);
            RegisterLog.Load(h);
        }));
    }
}
