using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using NesCore.Library;
using NesCore.Systems;
using SnesCore;

// msutest : the MSU-1 add-on of the Super NES core, on synthetic files written by the test (never a game's files).
//   The register side (ID, status, data seek and read port, track select with its busy times, a missing track, the loop, the
//   stop, the volume), the mixing (the level of a sine after resampling to 48 kHz, no click where a track loops), the files
//   (a zip with a stored and a deflated entry, read at random) and the console (the bus at $2000, a save state taken mid-track
//   and loaded back plays the same sound again, the library ignores the MSU-1 files).
//   The folder of the test is made under the temp path and removed at the end.
static partial class SnesMsuTest
{
    static int _failed, _passed;

    /// <summary>Runs one group of checks; an exception in it is a failed check (the others still run).</summary>
    static void Guard(string group, Action checks)
    {
        try { checks(); }
        catch (Exception e) { Check(false, $"{group}: an exception: {e.GetType().Name}: {e.Message}"); }
    }

    static void Check(bool ok, string what)
    {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
        if (ok) _passed++; else _failed++;
    }

    public static int Run(string[] a)
    {
        var sw = Stopwatch.StartNew();
        string dir = Path.Combine(Path.GetTempPath(), "msutest-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var media = WriteFiles(dir);
            Guard("Identity", () => Identity(media));
            Guard("DataPort", () => DataPort(media));
            Guard("TrackPlayback", () => TrackPlayback(media));
            Guard("MissingTrack", () => MissingTrack(media));
            Guard("Volume", () => Volume(media));
            Guard("SoftLimit", () => SoftLimit(media));
            Guard("Resampling", () => Resampling(media));
            Guard("ZipFiles", () => ZipFiles(dir));
            Guard("Console_", () => Console_(media));
            Guard("Library", () => Library(dir, media));
            Guard("Protocol", () => Protocol(media));
            Guard("LoopGuard", () => LoopGuard(dir));
            Guard("ZipPairs", () => ZipPairs(dir));
            Guard("BigDeflatedTrack", () => BigDeflatedTrack(dir));
            Guard("DeflateCap", () => DeflateCap(dir));
            Guard("DamagedTrack", () => DamagedTrack(dir));
            Guard("HostChecks", () => HostChecks(dir));
            Guard("StateSection", () => StateSection(media));
            Guard("OpenerErrors", OpenerErrors);
            Guard("ResetLevel", () => ResetLevel(media));
            Guard("RefusalNotice", () => RefusalNotice(dir));
            Guard("LibretroUnload", () => LibretroUnload(dir));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } // best effort: the temp folder of this run
        }
        Console.WriteLine($"msutest: {_passed} passed, {_failed} failed, {sw.Elapsed.TotalSeconds:F1} s");
        return _failed == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- synthetic files

    const string Base = "synth";
    const int DataBytes = 9000;
    const int TrackFrames = 2000, TrackLoop = 500;
    const int SineFrames = 4400; // 44 cycles of 100 frames: a sine that loops without a step

    /// <summary>The data byte at <paramref name="i"/> (a pattern that is not periodic in a window).</summary>
    static byte DataAt(int i) => (byte)(i * 31 + i / 256 * 7);

    static SnesMsuMedia WriteFiles(string dir)
    {
        var data = new byte[DataBytes];
        for (int i = 0; i < data.Length; i++) data[i] = DataAt(i);
        File.WriteAllBytes(Path.Combine(dir, Base + ".msu"), data);
        WritePcm(Path.Combine(dir, Base + "-1.pcm"), TrackFrames, TrackLoop, 12000, 50);
        WritePcm(Path.Combine(dir, Base + "-2.pcm"), SineFrames, 0, 16000, 100);
        return SnesMsuMedia.ForFile(Path.Combine(dir, Base + ".sfc"));
    }

    /// <summary>A .pcm: "MSU1", the loop point, then <paramref name="frames"/> stereo frames of a sine with the given period in frames
    /// (the right channel is a quieter copy, so a channel mix-up shows).</summary>
    static void WritePcm(string path, int frames, int loop, short amplitude, int period) => File.WriteAllBytes(path, PcmBytes(frames, loop, amplitude, period));

    static byte[] PcmBytes(int frames, int loop, short amplitude, int period)
    {
        var bytes = new byte[8 + frames * 4];
        "MSU1"u8.CopyTo(bytes);
        BitConverter.TryWriteBytes(bytes.AsSpan(4), loop);
        for (int i = 0; i < frames; i++)
        {
            double s = Math.Sin(2 * Math.PI * i / period);
            short l = (short)Math.Round(s * amplitude), r = (short)Math.Round(s * amplitude / 2);
            BitConverter.TryWriteBytes(bytes.AsSpan(8 + i * 4), l);
            BitConverter.TryWriteBytes(bytes.AsSpan(10 + i * 4), r);
        }
        return bytes;
    }

    /// <summary>Advances the chip by <paramref name="samples"/> sound samples.</summary>
    static void Run32k(SnesMsu1 m, int samples)
    {
        for (int i = 0; i < samples; i++) m.Advance();
    }

    static SnesMsu1 Chip(SnesMsuMedia media)
    {
        var m = SnesMsu1.Open(media) ?? throw new InvalidOperationException("no .msu beside the test game");
        return m;
    }

    /// <summary>Selects a track and waits out its busy time.</summary>
    static void Select(SnesMsu1 m, int track)
    {
        m.Write(4, (byte)track);
        m.Write(5, (byte)(track >> 8));
        Run32k(m, SnesMsu1.AudioBusySamples);
    }

    // ---------------------------------------------------------------- checks

    static void Identity(SnesMsuMedia media)
    {
        var m = Chip(media);
        string id = "";
        for (int r = 2; r <= 7; r++) id += (char)m.Read(r);
        Check(id == "S-MSU1", $"ID: $2002-$2007 read \"{id}\"");
        Check((m.StatusByte & 0x0F) == 1 && (m.StatusByte & 0xF0) == 0, $"status at reset: revision 1, nothing busy or playing (${m.StatusByte:X2})");
        Check(SnesMsu1.Open(SnesMsuMedia.ForFile(Path.Combine(Path.GetTempPath(), "no-such-game.sfc"))) == null, "no .msu beside a game: no MSU-1 chip");
        m.Dispose();
    }

    static void DataPort(SnesMsuMedia media)
    {
        var m = Chip(media);
        m.Write(0, 0xFA); m.Write(1, 0x0F); m.Write(2, 0x00); // seek 4090: the window edge at 4096 is inside the read
        m.Write(3, 0x00);
        Check(m.DataPointer == 4090, "data seek: the pointer is the seek address");
        Check((m.StatusByte & 0x80) != 0, "data seek: the data-busy bit is set while the seek takes its time");
        byte early = m.Read(1);
        Check(early == 0 && m.DataPointer == 4090, "data port: a read while the data-busy bit is set has no effect (the value it returns is unverified: 0)");
        Run32k(m, SnesMsu1.DataBusySamples);
        Check((m.StatusByte & 0x80) == 0, "data seek: the busy bit clears after its time");
        bool ok = true;
        for (int i = 0; i < 12; i++) ok &= m.Read(1) == DataAt(4090 + i);
        Check(ok, "data port: 12 bytes across the 4 KiB window edge match the file");
        Check(m.DataPointer == 4102, "data port: each read moves the pointer on by one");
        m.Write(0, 0x27); m.Write(1, 0x23); m.Write(2, 0); m.Write(3, 0); // 8999, the last byte of the file
        Run32k(m, SnesMsu1.DataBusySamples);
        bool last = m.Read(1) == DataAt(DataBytes - 1);
        Check(last && m.Read(1) == 0 && m.Read(1) == 0, "data port: the last byte reads, then past the end of the file the port reads 0");
        m.Write(0, 0xFF); m.Write(1, 0xFF); m.Write(2, 0xFF); m.Write(3, 0xFF);
        Run32k(m, SnesMsu1.DataBusySamples);
        m.Read(1);
        Check(m.DataPointer == 0, "data port: the pointer wraps at 32 bits after $FFFFFFFF (unverified)");
        m.Dispose();
    }

    static void TrackPlayback(SnesMsuMedia media)
    {
        var m = Chip(media);
        m.Write(4, 1); m.Write(5, 0);
        Check((m.StatusByte & 0x40) != 0, "track select: the audio-busy bit is set while the track opens");
        Check(!m.TrackOpen, "track select: the track is not open until its busy time has passed");
        Run32k(m, SnesMsu1.AudioBusySamples);
        Check(m.TrackOpen && (m.StatusByte & 0x40) == 0, "track select: open after the busy time, audio-busy clear");
        m.Write(7, 0x03); // play and repeat
        Check((m.StatusByte & 0x30) == 0x30, "control: play and repeat show in the status");
        // 44100 units per sound sample; the track is 2000 frames = 64,000,000 units. The step that passes the end wraps to the
        // loop point (frame 500) with the overshoot carried over.
        int steps = (int)Math.Ceiling((double)TrackFrames * SnesMsu1.DspRate / SnesMsu1.PcmRate);
        Run32k(m, steps);
        long end = (long)TrackFrames * SnesMsu1.DspRate;
        long expect = (long)TrackLoop * SnesMsu1.DspRate + (steps * (long)SnesMsu1.PcmRate - end);
        Check(m.PlayPosition == expect && m.PlayBit, $"repeat: past the end the track is at the loop point with the overshoot (position {m.PlayPosition}, expected {expect})");
        m.Write(7, 0x01); // play without repeat
        Run32k(m, (int)(2 * TrackFrames * SnesMsu1.DspRate / SnesMsu1.PcmRate));
        Check(!m.PlayBit && m.PlayPosition == end, "no repeat: the track stops at its end, the play bit clears");
        Check(!m.Audible, "no repeat: a stopped track is not mixed");
        m.Dispose();
    }

    static void MissingTrack(SnesMsuMedia media)
    {
        var m = Chip(media);
        Select(m, 9); // there is no synth-9.pcm
        Check((m.StatusByte & 0x08) != 0 && !m.TrackOpen, "missing track: the error bit is set once the open has failed");
        m.Write(7, 0x01);
        float l = 0, r = 0;
        m.Mix(1.0, ref l, ref r);
        Check(l == 0 && r == 0 && (m.StatusByte & 0x10) != 0, "missing track: plays silence (the play bit stays set, nothing is mixed)");
        Select(m, 1);
        Check((m.StatusByte & 0x08) == 0, "a track that opens clears the error bit");
        m.Dispose();
    }

    static void Volume(SnesMsuMedia media)
    {
        var m = Chip(media);
        Select(m, 2); // the sine, repeating
        m.Write(7, 0x03);
        // a change is reached over a few milliseconds: the first sound sample after the change is nearly silent, not full
        m.Write(6, 255);
        m.Advance();
        float first = 0, firstR = 0;
        m.Mix(1.0, ref first, ref firstR);
        Check(Math.Abs(first) < 0.02, $"volume: a change is ramped, not stepped (the first sample after 255 is {first:F4}; full scale of the sine is 0.49)");
        Run32k(m, 300);
        double full = Rms(m, 2000);
        m.Write(6, 128);
        Run32k(m, 300);
        double half = Rms(m, 2000);
        m.Write(6, 0);
        Run32k(m, 300);
        double off = Rms(m, 2000);
        Check(off == 0, "volume 0: nothing is mixed");
        Check(full != 0 && Math.Abs(half / full - 128.0 / 255.0) < 0.02, $"volume: 128 is {half / full:F3} of 255 (linear, 128/255 = {128.0 / 255:F3})");
        m.Dispose();
    }

    /// <summary>The RMS of the chip's left channel over <paramref name="samples"/> sound samples (advancing the chip).</summary>
    static double Rms(SnesMsu1 m, int samples)
    {
        double sum = 0;
        for (int i = 0; i < samples; i++)
        {
            m.Advance();
            float l = 0, r = 0;
            m.Mix(1.0, ref l, ref r);
            sum += (double)l * l;
        }
        return Math.Sqrt(sum / samples);
    }

    /// <summary>The left sample of the chip at volume <paramref name="volume"/>, at the current position (the same position each time).</summary>
    static float Sample(SnesMsu1 m, byte volume)
    {
        m.Write(6, volume);
        Run32k(m, 300); // the volume is reached over a few milliseconds
        float l = 0, r = 0;
        m.Mix(1.0, ref l, ref r);
        return l;
    }

    /// <summary>The sound module's resampling of the track to 48 kHz (the loop of <see cref="SnesApu"/>'s output, run here on the
    /// chip alone): the RMS of the output is the track's (A / sqrt 2), and no sample step is larger than the sine's steepest one,
    /// so the loop, which joins the end of the sine to its start, makes no click.</summary>
    static void Resampling(SnesMsuMedia media)
    {
        var m = Chip(media);
        Select(m, 2);
        m.Write(6, 255);
        m.Write(7, 0x03);
        const int rate = 48000;
        var outL = new float[rate * 2 / 5];
        int n = 0;
        long acc = 0;
        for (int dsp = 0; dsp < 24000 && n < outL.Length; dsp++)
        {
            m.Advance();
            acc += rate;
            while (acc >= 32000 && n < outL.Length)
            {
                acc -= 32000;
                double frac = 1.0 - (double)acc / rate;
                float l = 0, r = 0;
                m.Mix(frac, ref l, ref r);
                outL[n++] = l;
            }
        }
        // the first 2 loops of 4400 frames: 4400 frames at 44.1 kHz = 0.0998 s = 4788 host samples; use the whole span
        double sum = 0;
        for (int i = 0; i < n; i++) sum += outL[i] * outL[i];
        double rms = Math.Sqrt(sum / n);
        double expect = 16000.0 / Math.Sqrt(2) / 32768.0;
        Check(Math.Abs(rms / expect - 1) < 0.03, $"resampling: level of the 44.1 kHz sine at 48 kHz is {rms / expect:F3} of A/sqrt(2)");
        double steep = 16000.0 * 2 * Math.PI * 441 / 48000 / 32768; // the sine's largest step per host sample (441 Hz)
        double maxStep = 0;
        for (int i = 1; i < n; i++) maxStep = Math.Max(maxStep, Math.Abs(outL[i] - outL[i - 1]));
        Check(maxStep <= steep * 1.1, $"loop: no step larger than the sine's own (max {maxStep:F4}, sine {steep:F4}) where the track wraps");
        m.Dispose();
    }

    static void ZipFiles(string dir)
    {
        string zip = Path.Combine(dir, "pack.zip");
        var msu = new byte[600];
        for (int i = 0; i < msu.Length; i++) msu[i] = DataAt(i);
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            z.CreateEntry("pack.sfc", CompressionLevel.NoCompression).Open().Dispose();
            using (var s = z.CreateEntry("pack.msu", CompressionLevel.NoCompression).Open()) s.Write(msu);
            using (var s = z.CreateEntry("pack-1.pcm", CompressionLevel.Optimal).Open()) s.Write(PcmBytes(1000, 0, 9000, 50));
        }
        var media = SnesMsuMedia.ForZip(zip) ?? throw new InvalidOperationException("the zip holds no Super NES ROM");
        var m = Chip(media); // (the .sfc entry is empty: the game is named by the zip's file name)
        string id = "";
        for (int r = 2; r <= 7; r++) id += (char)m.Read(r);
        Check(id == "S-MSU1", "zip: the .msu entry beside the game is the data file (ID read)");
        bool data = true;
        m.Write(0, 100); m.Write(1, 0); m.Write(2, 0); m.Write(3, 0);
        Run32k(m, SnesMsu1.DataBusySamples); // a read while the seek is busy has no effect
        for (int i = 0; i < 200; i++) data &= m.Read(1) == DataAt(100 + i);
        Check(data, "zip: a stored entry reads its bytes at a seek");
        Select(m, 1);
        m.Write(7, 0x03); // play and repeat: the 1000-frame track wraps to its start (a seek back in the deflated entry)
        Run32k(m, 800);
        float v = Sample(m, 255);
        Check(m.Audible && m.PlayPosition < 1000L * SnesMsu1.DspRate, "zip: a deflated track plays and wraps (a seek back starts the inflation again)");
        Check(v != 0 || Sample(m, 255) != 0, "zip: the deflated track has sound after the wrap");
        m.Dispose();
    }

    static void Console_(SnesMsuMedia media)
    {
        var rom = MakeRom();
        var snes = new Snes { MsuMedia = media };
        snes.Load(rom);
        Check(snes.Msu != null, "console: the MSU-1 chip is attached to the game");
        // bus: LDA $2002 (the first ID byte) and LDA $2000 (the status) into work RAM
        var prog = new Snes { MsuMedia = media };
        prog.Load(MakeRom(ProbeProgram));
        prog.RunFrame(); prog.RunFrame();
        Check(prog.PeekBus(0x000100) == (byte)'S' && prog.PeekBus(0x000101) == 0x01,
            $"bus: $2002 reads the ID and $2000 the status through the CPU (${prog.PeekBus(0x100):X2}, ${prog.PeekBus(0x101):X2})");
        // a state taken mid-track, loaded into a fresh console (the track is not open there): the track reopens at the saved
        // sample and plays the same sound again
        snes.Msu!.Write(4, 1); snes.Msu.Write(5, 0);
        for (int i = 0; i < 2; i++) snes.RunFrame(); // the track opens (the audio-busy bit ignores control writes until then)
        snes.Msu.Write(6, 255); snes.Msu.Write(7, 0x03);
        for (int i = 0; i < 30; i++) snes.RunFrame();
        snes.ReadSamples(new float[1 << 16]);
        byte[] state = snes.SaveState();
        long saved = snes.Msu.PlayPosition;
        for (int i = 0; i < 10; i++) snes.RunFrame();
        float[] first = Drain(snes);
        var replay = new Snes { MsuMedia = media };
        replay.Load(rom);
        replay.LoadState(state);
        Check(replay.Msu!.TrackOpen && replay.Msu.PlayPosition == saved, $"state: loading into a new console reopens the track at the saved sample ({replay.Msu.PlayPosition} = {saved})");
        for (int i = 0; i < 10; i++) replay.RunFrame();
        float[] second = Drain(replay);
        Check(first.Length > 0 && first.AsSpan().SequenceEqual(second), $"state: the sound after a load equals the sound of the first run ({first.Length} floats)");
        Check(first.Any(v => v != 0), "state: the sound is not silent (the track is mixed)");
        replay.Msu.Dispose();
        // the state is a section after the console's own snapshot: the chip's registers are in it, and a game without the
        // chip's files refuses it with the reason, leaving the console as it was
        var bare = new Snes();
        bare.Load(rom);
        byte[] bareBefore = bare.SaveState();
        string? why = null;
        try { bare.LoadState(state); }
        catch (InvalidDataException e) { why = e.Message; }
        Check(why != null && why.Contains("MSU-1 files") && bare.SaveState().AsSpan().SequenceEqual(bareBefore),
            $"state with MSU-1 files, the files missing: refused with the reason, console unchanged ({why ?? "loaded"})");
        // the register side changes the state hash: a chip with a different seek address hashes differently
        var twin = new Snes { MsuMedia = media };
        twin.Load(rom);
        twin.LoadState(state);
        var other = new Snes { MsuMedia = media };
        other.Load(rom);
        other.LoadState(state);
        bool same = twin.StateHash() == other.StateHash();
        twin.Msu!.Write(0, 0x11); // the seek address: a register the state keeps
        Check(same && twin.StateHash() != other.StateHash(), "state hash: the chip's registers are part of it");
        other.Msu!.Dispose();
        // a game loaded without the files drops the previous game's chip (and its open files)
        var dropped = new Snes { MsuMedia = media };
        dropped.Load(rom);
        dropped.MsuMedia = null;
        dropped.Load(rom);
        Check(dropped.Msu == null, "load: a game loaded without the files has no MSU-1 chip (the old one is dropped)");
        // a plain game (no files) has no chip at all, and its state has no section
        var plain = new Snes();
        plain.Load(rom);
        Check(plain.Msu == null, "console: a game without the files has no MSU-1 chip");
        snes.Msu.Dispose();
        prog.Msu?.Dispose();
        replay.Msu?.Dispose();
        twin.Msu?.Dispose();
    }

    static float[] Drain(Snes snes)
    {
        var buf = new float[1 << 16];
        int n = snes.ReadSamples(buf);
        return buf.AsSpan(0, n).ToArray();
    }

    /// <summary>The ROM: a LoROM header with a reset vector to $8000 and a program that spins (<see cref="SpinProgram"/>).</summary>
    internal static byte[] MakeRom(byte[]? program = null)
    {
        var rom = new byte[0x8000];
        byte[] p = program ?? SpinProgram;
        p.CopyTo(rom, 0);
        Encoding.ASCII.GetBytes("MSU TEST GAME      ").CopyTo(rom, 0x7FC0);
        rom[0x7FD5] = 0x20;      // LoROM, slow
        rom[0x7FD7] = 0x05;      // 32 KiB
        rom[0x7FD9] = 0x01;      // NTSC
        rom[0x7FFC] = 0x00; rom[0x7FFD] = 0x80; // reset vector $8000
        return rom;
    }

    static readonly byte[] SpinProgram = [0x80, 0xFE]; // BRA *

    /// <summary>LDA $2002; STA $0100; LDA $2000; STA $0101; BRA *</summary>
    static readonly byte[] ProbeProgram = [0xAD, 0x02, 0x20, 0x8D, 0x00, 0x01, 0xAD, 0x00, 0x20, 0x8D, 0x01, 0x01, 0x80, 0xFE];

    static void Library(string dir, SnesMsuMedia media)
    {
        Check(RomFiles.SystemOfName("game.msu") == null && RomFiles.SystemOfName("game-1.pcm") == null,
            "library: .msu and .pcm are not games");
        Check(!RomIndex.RomExtensions.Contains(".msu", StringComparer.OrdinalIgnoreCase) && !RomIndex.RomExtensions.Contains(".pcm", StringComparer.OrdinalIgnoreCase),
            "library: the game index does not list .msu or .pcm files");
        string folder = Path.Combine(dir, "library");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, Base + "-game.sfc"), MakeRom());
        File.WriteAllBytes(Path.Combine(folder, Base + "-game.msu"), new byte[16]);
        File.WriteAllBytes(Path.Combine(folder, Base + "-game-1.pcm"), PcmBytes(10, 0, 1000, 50));
        File.WriteAllBytes(Path.Combine(folder, Base + "-game-2.pcm"), PcmBytes(10, 0, 1000, 50));
        var loose = RomIndex.Scan(folder, readHeaders: false);
        Check(loose.Entries.Count == 1 && loose.Entries[0].System == ConsoleSystem.SuperNes,
            $"library: a game in a folder with its MSU-1 files is one entry ({loose.Entries.Count} listed)");
        string zipFolder = Path.Combine(dir, "library-zip");
        Directory.CreateDirectory(zipFolder);
        using (var z = ZipFile.Open(Path.Combine(zipFolder, Base + "-pack.zip"), ZipArchiveMode.Create))
        {
            using (var s = z.CreateEntry(Base + "-pack.sfc").Open()) s.Write(MakeRom());
            using (var s = z.CreateEntry(Base + "-pack.msu").Open()) s.Write(new byte[16]);
            using (var s = z.CreateEntry(Base + "-pack-1.pcm").Open()) s.Write(PcmBytes(10, 0, 1000, 50));
        }
        var zipped = RomIndex.Scan(zipFolder); // with headers read, a zip is listed under the system of the game inside it
        Check(zipped.Entries.Count == 1 && zipped.Entries[0].System == ConsoleSystem.SuperNes,
            $"library: a zip with its MSU-1 files is one game ({zipped.Entries.Count} listed)");
        Check(media.NetplayRefusal.Contains(Base + ".msu", StringComparison.Ordinal) && media.NetplayRefusal.Contains(Base + "-n.pcm", StringComparison.Ordinal),
            "netplay: a host with MSU-1 files is refused with a message naming them");
    }
}
