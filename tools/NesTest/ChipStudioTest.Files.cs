using AtariCore;
using CommodoreCore;
using GbCore;
using MdCore;
using MsxCore;
using MusicCore;
using MusicCore.Studio;
using MusicCore.Studio.Chips;
using MusicCore.Studio.Export;
using NesCore;
using NesCore.ChipStudio;
using NesCore.Systems;
using PceCore;
using SmsCore;
using SnesCore;

// The chip studio's register files, live taps, capture / loop and files (ChipStudioTest.cs has the runner).
static partial class ChipStudioTest
{
    sealed class Sink : IChipWriteSink
    {
        public readonly List<(int Reg, byte Value)> Seen = [];
        public void ChipWrite(int register, byte value) => Seen.Add((register, value));
    }

    /// <summary>A song with a note on every track of the chip (a chord across the tone tracks, a drum on the noise tracks), and
    /// a second row of other notes and volumes.</summary>
    static Song Busy(ChipKind kind, int variant)
    {
        var s = Song.New(kind, variant);
        s.Instruments[0] = Plain(kind);
        var layout = ChipDriver.Layout(kind, variant);
        for (int t = 0; t < layout.Count; t++)
        {
            s.Patterns[0][t, 0] = new Cell(Cell.NoteOfKey(57 + 3 * (t % 8)), 0);
            s.Patterns[0][t, 8] = new Cell(Cell.NoteOfKey(64 + 2 * (t % 8)), 0, 9, '4', 0x46);
            s.Patterns[0][t, 24] = new Cell(Cell.Off);
        }
        s.RowsPerPattern = 32;
        s.Patterns[0].Resize(32);
        return s;
    }

    // ------------------------------------------------------------------ register files

    /// <summary>A chip's register file, restored into a new chip, leaves the same register file; the restored chip sounds.</summary>
    static void Registers()
    {
        foreach (var (kind, variant) in EveryChip())
        {
            string name = $"registers {SoundChips.Name(kind, variant)}";
            var p = new SongPlayer(Busy(kind, variant));
            Mono(p, 0.2);
            var a = p.Chips[0];
            var b = SoundChips.Create(kind, variant, a.ClockHz);
            foreach (var (r, v) in a.Registers.Restore()) b.Write(r, v);
            // the Game Boy's restore sets the trigger bit of each NRx4 (a channel sounds only once triggered)
            int Mask(int i) => kind == ChipKind.GbApu && a.Registers.Info(i).Id is 0xFF14 or 0xFF19 or 0xFF1E or 0xFF23 ? 0x7F : 0xFF;
            bool same = a.Registers.Count == b.Registers.Count && Enumerable.Range(0, a.Registers.Count).All(i =>
                a.Registers.Known(i) == b.Registers.Known(i) && (!a.Registers.Known(i) || (a.Registers.Value(i) & Mask(i)) == (b.Registers.Value(i) & Mask(i))));
            Check(name + ": restore gives the same registers", same && a.Registers.Restore().Any());
            var x = new float[8820];
            var y = new float[8820];
            a.Render(x);
            b.Render(y);
            Check(name + ": the restored chip sounds as loud", Rms(y) > Rms(x) * 0.5 && Rms(y) < Rms(x) * 2 + 0.001, $"(rms {Rms(x):0.0000} and {Rms(y):0.0000})");
        }
    }

    // ------------------------------------------------------------------ taps

    /// <summary>Each core's chip class tells an attached listener every register write, with the register number the chip debugger
    /// uses; detached, it tells nothing.</summary>
    static void Taps()
    {
        static void One(string name, Action<IChipWriteSink?> attach, Action write, (int, byte)[] want)
        {
            var s = new Sink();
            attach(s);
            write();
            attach(null);
            write();
            Check("tap " + name, s.Seen.SequenceEqual(want), $"({string.Join(" ", s.Seen.Select(w => $"{w.Reg:X}={w.Value:X2}"))})");
        }
        var sms = new SmsPsg();
        One("SN76489", s => sms.WriteSink = s, () => { sms.Write(0x8F); sms.Write(0x3F); }, [(0, 0x8F), (0, 0x3F)]);
        var ym = new Ym2612();
        One("YM2612", s => ym.WriteSink = s, () => { ym.WriteAddress(0, 0x28); ym.WriteData(0, 0xF0); ym.WriteAddress(1, 0xB4); ym.WriteData(1, 0xC0); }, [(0x28, 0xF0), (0x1B4, 0xC0)]);
        var dsp = new SnesDsp(new byte[0x10000]);
        One("S-DSP", s => dsp.WriteSink = s, () => { dsp.Write(0x0C, 0x7F); dsp.Write(0x4C, 0x01); }, [(0x0C, 0x7F), (0x4C, 0x01)]);
        var ay = new Ay8910();
        One("AY-3-8910", s => ay.WriteSink = s, () => { ay.WriteAddress(7); ay.WriteData(0x38); ay.WriteAddress(8); ay.WriteData(0x0F); }, [(7, 0x38), (8, 0x0F)]);
        var sid = new Sid(SidModel.Mos6581);
        One("SID", s => sid.WriteSink = s, () => { sid.Write(0x18, 0x0F); sid.Write(0x24, 0x11); }, [(0x18, 0x0F), (0x04, 0x11)]);
        var pokey = new Pokey();
        One("POKEY", s => pokey.WriteSink = s, () => { pokey.Write(0, 0x40); pokey.Write(0x11, 0xA8); }, [(0, 0x40), (1, 0xA8)]);
        var psg = new Psg();
        One("HuC6280 PSG", s => psg.WriteSink = s, () => { psg.Write(0x0800, 2); psg.Write(0x0804, 0x9F); }, [(0, 2), (4, 0x9F)]);
        var gb = new GameBoy();
        One("Game Boy APU", s => gb.Apu.WriteSink = s, () => { gb.Poke(GbMemoryRegion.Io, 0x26, 0x80); gb.Poke(GbMemoryRegion.Io, 0x12, 0xF0); }, [(0xFF26, 0x80), (0xFF12, 0xF0)]);
        var nes = NsfNes(SongExport.Nsf(Busy(ChipKind.Apu2A03, 0)));
        var chips = LiveChips.Find(nes);
        Check("tap NES: LiveChips finds the 2A03", chips.Count == 1 && chips[0].Kind == ChipKind.Apu2A03);
        var mon = new LiveChipMonitor(chips[0]);
        mon.Attach();
        for (int f = 0; f < 30; f++) nes.RunFrame();
        long seen = mon.TotalWrites;
        var recent = new RegisterWrite[16];
        int n = mon.Recent(recent);
        mon.Detach();
        for (int f = 0; f < 10; f++) nes.RunFrame();
        Check("tap NES: sound writes seen, only sound registers, none after detaching", seen > 10 && mon.TotalWrites == seen
            && recent.Take(n).All(w => w.Register is >= 0x4000 and <= 0x4017) && recent.Take(n).Zip(recent.Skip(1).Take(n - 1)).All(z => z.First.Time <= z.Second.Time),
            $"({seen} writes)");
        Check("tap NES: registers to the 2A03, others refused", LiveChips.NesRegister(0x4002, 0) == 0x4002 && LiveChips.NesRegister(0x2000, 0) == -1
            && LiveChips.NesRegister(0x9000, 0) == -1 && LiveChips.NesRegister(0x9000, (int)NesCore.Nsf.NsfChips.Vrc6) == 0x9000
            && LiveChips.NesRegister(0xB001, (int)NesCore.Nsf.NsfChips.Vrc6, vrc6b: true) == 0xB002);
        foreach (var core in new IConsoleCore[] { new Sms(), new Md(), new Pce(), new Snes(), new Msx(MsxModel.Msx1, MsxRegion.Japan, false), new C64(), new Atari8() })
        {
            var found = LiveChips.Find(core);
            Check($"tap {core.GetType().Name}: LiveChips names its chips", found.Count > 0, $"({string.Join(", ", found.Select(c => c.Name))})");
        }
    }

    static Nes NsfNes(byte[] nsf)
    {
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, nsf, "chipstudio.nsf"));
        return nes;
    }

    // ------------------------------------------------------------------ capture and loop

    /// <summary>A 2A03 song made into an NSF and run on the NES core: the capture of its writes is the song's writes, frame by
    /// frame; the captured stretch loops on the chip alone the same way every time, before and after a save and load.</summary>
    static void Loop()
    {
        var song = Busy(ChipKind.Apu2A03, 0);
        song.Order.Add(0);
        var want = SongExport.Logs(song, out _);
        var nes = NsfNes(SongExport.Nsf(song));
        var mon = new LiveChipMonitor(LiveChips.Find(nes)[0]);
        mon.Attach();
        nes.RunFrame();
        mon.StartCapture();
        for (int f = 0; f < 150; f++) nes.RunFrame();
        var log = mon.StopCapture()!;
        mon.Detach();
        var got = log.Writes.Select(w => (w.Register, w.Value)).ToList();
        var exp = want[0].Writes.Where(w => w.Register is >= 0x4000 and <= 0x4017).Select(w => (w.Register, w.Value)).ToList();
        // the capture starts a frame in: find where the song's writes line up with it
        int start = -1;
        for (int i = 0; i < exp.Count && start < 0; i++)
            if (got.Count >= 8 && exp.Skip(i).Take(8).SequenceEqual(got.Take(8))) start = i;
        int match = 0;
        if (start >= 0) while (start + match < exp.Count && match < got.Count && exp[start + match] == got[match]) match++;
        Check("loop: the NSF's writes are the song's", start >= 0 && match >= Math.Min(got.Count, exp.Count - start) && match > 20, $"({match} of {got.Count} captured writes match from song write {start})");
        double cyclesPerFrame = Apu2A03Chip.NtscClock / song.TickHz;
        var frames = log.Writes.Select(w => w.Time / cyclesPerFrame).ToList();
        // a frame's writes come together (the player takes a few thousand cycles for them); the frames a whole number apart
        var gaps = frames.Zip(frames.Skip(1)).Select(z => z.Second - z.First).ToList();
        bool steps = gaps.All(g => g < 0.15 || Math.Abs(g - Math.Round(g)) < 0.15) && gaps.Count(g => g >= 0.5) >= 6;
        Check("loop: the writes come in frames at the song's rate", steps && log.Seconds is > 2.4 and < 2.6,
            $"({log.Seconds:0.000} s captured, {gaps.Count(g => g >= 0.5)} frame steps, worst {gaps.Select(g => g < 0.15 ? 0 : Math.Abs(g - Math.Round(g))).DefaultIfEmpty().Max():0.000})");
        Check("loop: the capture starts from the registers as they stood", log.Initial.Count > 0);

        uint Play(RegisterLog l, out int loops, out long writes)
        {
            var player = new ChipLoopPlayer(l);
            var buf = new float[(int)(player.Length * 2.5) * 2];
            player.Render(buf);
            loops = player.Loops;
            writes = player.Chip.WriteCount;
            return Hash(buf);
        }
        uint h1 = Play(log, out int loops1, out long writes1), h2 = Play(log, out _, out _), h3 = Play(RegisterLog.Load(log.ToBytes()), out _, out _);
        Check("loop: plays the same each time, and after a save and load", h1 == h2 && h1 == h3 && loops1 == 2, $"({h1:X8} {h2:X8} {h3:X8}, {loops1} loops)");
        Check("loop: every pass replays the writes", writes1 >= log.Initial.Count + 2L * log.Writes.Count, $"({writes1} writes to the chip, {log.Writes.Count} a pass)");
        var lp = new ChipLoopPlayer(log);
        var once = new float[(int)lp.Length * 2];
        lp.Render(once);
        Check("loop: the loop is not silent", Rms(once) > 0.01, $"(rms {Rms(once):0.0000})");
        var back = RegisterLog.Load(log.ToBytes());
        Check("loop: the chip log reads back as written", back.Chip == log.Chip && back.Variant == log.Variant && back.ClockHz == log.ClockHz
            && back.TickHz == log.TickHz && back.Length == log.Length && back.Initial.SequenceEqual(log.Initial) && back.Writes.SequenceEqual(log.Writes));
    }

    // ------------------------------------------------------------------ song files

    /// <summary>A song with every kind of thing in it reads back as written.</summary>
    static void SongFiles()
    {
        var s = Busy(ChipKind.Apu2A03, AllExpansions);
        s.Title = "Test | song 100%";
        s.Author = "nobody";
        s.TickHz = 50;
        s.Speed = 3;
        s.AddChip(ChipKind.Ym2612);
        s.Instruments.Add(FmSine());
        var inst = Instrument.Default(ChipKind.Apu2A03);
        inst.Name = "arp";
        inst.Envelope.AddRange([15, 12, 9, 6]);
        inst.Arpeggio.AddRange([0, 4, 7]);
        inst.Wave[3] = 60;
        s.Instruments.Add(inst);
        s.AddPattern();
        s.Patterns[1][s.TrackCount - 1, 5] = new Cell(Cell.NoteOfKey(60), 1, 12, 'A', 0x0F);
        s.Order.AddRange([1, 0]);
        s.LoopOrder = 1;
        s.Chips[1].Volume = 0.5f;
        s.Chips[1].Pan = -0.25f;
        s.Chips[1].TrackMuted[2] = true; // the YM2612's third track
        string text = SongFile.Write(s);
        var r = SongFile.Read(text);
        Check("song: reads back as written", SongFile.Write(r) == text, $"({text.Length} characters)");
        Check("song: the fields", r.Title == s.Title && r.TickHz == 50 && r.Speed == 3 && r.Chips.Count == 2 && r.LoopOrder == 1
            && r.Instruments[^1].Arpeggio.SequenceEqual(inst.Arpeggio) && r.Instruments[^1].Wave[3] == 60
            && r.Patterns[1][s.TrackCount - 1, 5] == s.Patterns[1][s.TrackCount - 1, 5] && r.Chips[1].TrackMuted[2]);
        uint a = Hash(SongExport.Render(s, 0, 3)), b = Hash(SongExport.Render(r, 0, 3));
        Check("song: plays the same after reading back", a == b, $"({a:X8} {b:X8})");
    }

    // ------------------------------------------------------------------ export

    /// <summary>WAV, VGM and chip-log exports of a song of every VGM chip read back to the same writes, and the music player plays
    /// the VGM.</summary>
    static void Export()
    {
        var s = new Song();
        foreach (var (k, v) in new[] { (ChipKind.Sn76489, 0), (ChipKind.Ym2612, 0), (ChipKind.Ay8910, 0), (ChipKind.GbApu, 0),
            (ChipKind.Apu2A03, (int)NesCore.Nsf.NsfChips.Fds), (ChipKind.HuC6280, 0), (ChipKind.Pokey, 0), (ChipKind.Sid, 0) })
        {
            s.AddChip(k, v);
            s.Instruments.Add(Plain(k));
        }
        s.RowsPerPattern = 32;
        s.AddPattern();
        s.Order.Add(0);
        for (int c = 0, t = 0; c < s.Chips.Count; t += s.Chips[c].Tracks, c++)
            for (int i = 0; i < s.Chips[c].Tracks; i++) { s.Patterns[0][t + i, i * 2] = new Cell(Cell.NoteOfKey(60 + i * 4), (short)c); s.Patterns[0][t + i, 20] = new Cell(Cell.Off); }
        var logs = SongExport.Logs(s, out long loop);
        var skipped = new List<string>();
        var vgm = VgmFile.Write(logs, "t", "a", "", loop, skipped);
        var read = VgmFile.Read(vgm);
        bool all = true;
        string bad = "";
        foreach (var log in logs.Where(l => VgmFile.HasCommand(l.Chip)))
        {
            var back = read.FirstOrDefault(l => l.Chip == log.Chip);
            var w = log.Writes.Where(x => back != null).Select(x => (x.Register, x.Value, T: x.Time)).ToList();
            var g = back?.Writes.Select(x => (x.Register, x.Value, T: x.Time)).ToList() ?? [];
            bool ok = back != null && Math.Abs(back.ClockHz - Math.Round(log.ClockHz)) < 1 && w.Count == g.Count
                && w.Zip(g).All(z => z.First.Register == z.Second.Register && z.First.Value == z.Second.Value && Math.Abs(z.First.T - z.Second.T) <= 1);
            if (!ok) { all = false; bad += $" {log.Chip} ({w.Count} written, {g.Count} read)"; }
        }
        Check("export: VGM reads back to the same writes", all && read.Count == 7, bad);
        Check("export: VGM names what it left out", skipped.Count == 1 && skipped[0].Contains("SID", StringComparison.Ordinal), $"({string.Join("; ", skipped)})");
        var eng = MusicEngines.Open(vgm, "chipstudio.vgm");
        eng.Start(0, 44100);
        var buf = new float[44100 * 2];
        eng.Render(buf);
        Check("export: the music player plays the VGM", Rms(buf) > 0.01, $"(rms {Rms(buf):0.0000})");
        var wav = SongExport.Wav(s);
        int frames = BitConverter.ToInt32(wav, 40) / 4;
        Check("export: WAV header", wav.AsSpan(0, 4).SequenceEqual("RIFF"u8) && BitConverter.ToInt16(wav, 22) == 2 && BitConverter.ToInt32(wav, 24) == 44100
            && wav.Length == 44 + frames * 4 && Math.Abs(frames - (s.LengthTicks() / s.TickHz + 1) * 44100) < 2, $"({frames} frames)");
        Check("export: renders the same each time", Hash(SongExport.Render(s)) == Hash(SongExport.Render(s)));
        Check("export: NSF of a song with no 2A03 is refused", Throws<InvalidOperationException>(() => SongExport.Nsf(Song.New(ChipKind.Sid))));
        var nsf = NesCore.Nsf.NsfFile.Parse(SongExport.Nsf(Song.New(ChipKind.Apu2A03, AllExpansions)));
        Check("export: NSF header names the expansion chips", (int)nsf.Chips == AllExpansions);
    }

    static bool Throws<T>(Action a) where T : Exception
    {
        try { a(); return false; }
        catch (T) { return true; }
    }
}
