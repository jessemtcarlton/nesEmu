using System.IO.Compression;
using NesCore.Media;
using NesCore;
using NesEmu;
using SnesCore;

// The MSU-1 checks of the save-state section, the opener and reset, the refusal notice of a zip and the libretro unload (part of msutest).
static partial class SnesMsuTest
{
    /// <summary>The chip's section of a state is checked before the chip changes, and a damaged one is refused with the file's state
    /// unchanged (LoadState restores its undo): a flipped magic, a flipped layout signature, a wrong length and a truncated section.</summary>
    static void StateSection(SnesMsuMedia media)
    {
        var snes = new Snes { MsuMedia = media };
        snes.Load(MakeRom());
        snes.Msu!.Write(4, 1); snes.Msu.Write(5, 0);
        for (int i = 0; i < 4; i++) snes.RunFrame();
        snes.Msu.Write(7, 0x01);
        for (int i = 0; i < 10; i++) snes.RunFrame();
        byte[] good = snes.SaveState();
        var raw = new MemoryStream();
        snes.SaveStateRaw(raw);
        byte[] body = raw.ToArray();
        int at = SectionAt(body);
        Check(at > 0, "state section: the chip's section is at the end of the body");
        if (at <= 0) { snes.CloseMsu(); return; }

        // the good file loads, and it is the same state after a reload
        string? okErr = Error(() => snes.LoadState(good));
        Check(okErr == null && snes.SaveState().AsSpan().SequenceEqual(good), $"state section: the file as saved loads unchanged ({okErr ?? "loaded"})");

        var corrupt = new (string Name, byte[] Body, string Says)[]
        {
            ("magic", Flip(body, at), "Damaged save state (the MSU-1 part)"),
            ("layout signature", Flip(body, at + 4), "another build (its MSU-1 part)"),
            ("length", Patch(body, at + 8, BitConverter.GetBytes(BitConverter.ToInt32(body, at + 8) + 1)), "Damaged save state (the MSU-1 part)"),
            ("truncated", body[..^1], "Damaged save state (the MSU-1 part)"),
            // four bytes the chip's walk does not use, inside a section whose length says they are its own
            ("trailing bytes", Patch(body, at + 8, BitConverter.GetBytes(BitConverter.ToInt32(body, at + 8) + 4)).Concat(new byte[] { 1, 2, 3, 4 }).ToArray(),
                "Damaged save state (the MSU-1 part)"),
        };
        foreach (var c in corrupt)
        {
            byte[] before = snes.SaveState();
            string? err = null;
            try { snes.LoadState(WithBody(good, c.Body)); }
            catch (InvalidDataException e) { err = e.Message; }
            bool same = snes.SaveState().AsSpan().SequenceEqual(before);
            Check(err != null && err.Contains(c.Says, StringComparison.Ordinal) && same,
                $"state section: a {c.Name} that is wrong is refused ({err ?? "loaded"}) and the console is unchanged");
        }
        snes.CloseMsu();
    }

    /// <summary>Where the chip's section starts in a body: the magic whose length field ends the body.</summary>
    static int SectionAt(byte[] body)
    {
        for (int i = 0; i + 12 <= body.Length; i++)
        {
            if (BitConverter.ToUInt32(body, i) != 0x3153534D) continue; // the section magic (MSU1 section, little-endian)
            if (BitConverter.ToInt32(body, i + 8) == body.Length - i - 12) return i;
        }
        return -1;
    }

    static byte[] Flip(byte[] body, int at)
    {
        byte[] b = (byte[])body.Clone();
        b[at] ^= 0xFF;
        return b;
    }

    static byte[] Patch(byte[] body, int at, byte[] value)
    {
        byte[] b = (byte[])body.Clone();
        value.CopyTo(b, at);
        return b;
    }

    /// <summary>A state file with the same header as <paramref name="goodFile"/> and the given body (Brotli, as SaveState writes it).</summary>
    static byte[] WithBody(byte[] goodFile, byte[] body)
    {
        using var ms = new MemoryStream();
        ms.Write(goodFile, 0, 16);
        using (var br = new BrotliStream(ms, CompressionLevel.Fastest, true)) br.Write(body);
        return ms.ToArray();
    }

    static string? Error(Action a)
    {
        try { a(); return null; }
        catch (Exception e) { return e.GetType().Name + ": " + e.Message; }
    }

    /// <summary>An opener that refuses a track (UnauthorizedAccessException, as a file the user may not read does): the track sets the
    /// error bit and RunFrame does not throw.</summary>
    static void OpenerErrors()
    {
        var media = new SnesMsuMedia("denied", file => file == "denied.msu" ? new MemoryStream(new byte[16])
            : throw new UnauthorizedAccessException("the file is not readable"));
        var snes = new Snes { MsuMedia = media };
        snes.Load(MakeRom());
        snes.Msu!.Write(4, 1); snes.Msu.Write(5, 0);
        string? what = null;
        try
        {
            for (int i = 0; i < 8; i++) snes.RunFrame();
            snes.Msu.Write(7, 0x01);
            for (int i = 0; i < 8; i++) snes.RunFrame();
        }
        catch (Exception e) { what = e.GetType().Name + ": " + e.Message; }
        Check(what == null && (snes.Msu.StatusByte & 0x08) != 0 && !snes.Msu.TrackOpen,
            $"opener: an UnauthorizedAccessException from the opener sets the error bit and RunFrame does not throw ({what ?? "no exception"})");
        snes.CloseMsu();
    }

    /// <summary>A reset returns the chip to its power-on state, the sound level included: a chip that played loud and was reset saves the
    /// same state as a new chip (the level is 0 at power-on, so the next track starts from silence).</summary>
    static void ResetLevel(SnesMsuMedia media)
    {
        byte[] powerOn = SaveChip(Chip(media));
        var m = Chip(media);
        Select(m, 1);
        m.Write(6, 255);
        m.Write(7, 0x01);
        Run32k(m, SnesMsu1.DspRate); // a second at full volume: the level is at 1
        m.Reset();
        Check(SaveChip(m).AsSpan().SequenceEqual(powerOn), "reset: after a loud track the chip's state is its power-on state (the level included)");
        m.Dispose();
    }

    static byte[] SaveChip(SnesMsu1 m)
    {
        var ms = new MemoryStream();
        StateSnapshot.Save(m, ms, Array.Empty<Array>());
        return ms.ToArray();
    }

    /// <summary>A zip whose track is deflated and over the cap: the host says why (the notice), the one place the user sees the refusal.</summary>
    static void RefusalNotice(string dir)
    {
        const int frames = 2_200_000; // 8.8 MB of PCM, over the cap once deflated or not
        string zip = Path.Combine(dir, "notice.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using (var s = z.CreateEntry("notice.sfc", CompressionLevel.NoCompression).Open()) s.Write(MakeRom());
            using (var s = z.CreateEntry("notice.msu", CompressionLevel.NoCompression).Open()) s.Write(new byte[16]);
            using (var s = z.CreateEntry("notice-1.pcm", CompressionLevel.Optimal).Open()) s.Write(PcmBytes(frames, 0, 9000, 50));
        }
        var host = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
        var notes = new List<string>();
        host.Notice += notes.Add;
        host.LoadRom(zip);
        Check(notes.Any(n => n.Contains("store the tracks uncompressed in the zip", StringComparison.Ordinal)),
            $"notice: a zip with a deflated track over the cap raises the host's notice with the reason ({notes.Count} notices)");
    }

    /// <summary>Unloading a libretro game closes its MSU-1 files: after the unload the .msu can be deleted (the core is loaded by path
    /// with the file beside it, as the frontend loads it).</summary>
    static void LibretroUnload(string dir)
    {
        string folder = Path.Combine(dir, "lr");
        Directory.CreateDirectory(folder);
        string rom = Path.Combine(folder, "lrgame.sfc"), msu = Path.Combine(folder, "lrgame.msu");
        File.WriteAllBytes(msu, new byte[16]);
        byte[] image = MakeRom();
        bool loaded = BeamRacer.Libretro.RetroCore.Load(image, "lrgame.sfc", rom);
        Check(loaded && BeamRacer.Libretro.RetroCore.Current != null, "libretro: a Super NES game loads by its path with its MSU-1 files beside it");
        BeamRacer.Libretro.RetroCore.Unload();
        string? why = null;
        try { File.Delete(msu); }
        catch (IOException e) { why = e.Message; }
        Check(why == null && !File.Exists(msu), $"libretro: after the unload the .msu can be deleted ({why ?? "deleted"})");
    }
}
