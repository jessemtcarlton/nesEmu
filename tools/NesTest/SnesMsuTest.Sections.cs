using System.IO.Compression;
using NesCore;
using NesEmu;
using SnesCore;

// The MSU-1 checks of the save-state section, the opener and reset, the refusal notice of a zip and the libretro unload (part of msutest).
static partial class SnesMsuTest
{
    /// <summary>The chip's part of a state is checked before the chip changes, and a damaged one is refused with the console's state
    /// unchanged (LoadState restores its undo). A version 2 body is the console's named body with its length, then the magic
    /// <c>MSS2</c> and the chip's named body: a flipped magic, a cut chip body, bytes after it and a console length that runs into
    /// the chip's part are refused. (The version 1 section, raw with its own signature and length, is checked on a state of an
    /// earlier build by statecompat.)</summary>
    static void StateSection(SnesMsuMedia media)
    {
        var snes = new Snes { MsuMedia = media };
        snes.Load(MakeRom());
        snes.Msu!.Write(4, 1); snes.Msu.Write(5, 0);
        for (int i = 0; i < 4; i++) snes.RunFrame();
        snes.Msu.Write(7, 0x01);
        for (int i = 0; i < 10; i++) snes.RunFrame();
        byte[] good = snes.SaveState();
        byte[] body = Inflate(good);
        int at = 4 + BitConverter.ToInt32(body, 0);
        bool found = at + 4 < body.Length && BitConverter.ToUInt32(body, at) == 0x3253534D; // "MSS2", little-endian
        Check(found, "state section: the chip's part follows the console's body, with its magic");
        if (!found) { snes.CloseMsu(); return; }

        // the good file loads, and it is the same state after a reload
        string? okErr = Error(() => snes.LoadState(good));
        Check(okErr == null && snes.SaveState().AsSpan().SequenceEqual(good), $"state section: the file as saved loads unchanged ({okErr ?? "loaded"})");

        var corrupt = new (string Name, byte[] Body, string Says)[]
        {
            ("magic", Flip(body, at), "Damaged save state (the MSU-1 part)"),
            ("chip body cut short", body[..^1], ""),
            ("chip body with bytes after it", body.Concat(new byte[] { 1, 2, 3, 4 }).ToArray(), ""),
            ("console length into the chip's part", Patch(body, 0, BitConverter.GetBytes(BitConverter.ToInt32(body, 0) + 2)), ""),
        };
        foreach (var c in corrupt)
        {
            byte[] before = snes.SaveState();
            string? err = null;
            try { snes.LoadState(WithBody(good, c.Body)); }
            catch (InvalidDataException e) { err = e.Message; }
            bool same = snes.SaveState().AsSpan().SequenceEqual(before);
            Check(err != null && err.Contains(c.Says, StringComparison.Ordinal) && same,
                $"state section: a {c.Name} is refused ({err ?? "loaded"}) and the console is unchanged");
        }
        snes.CloseMsu();
    }

    /// <summary>The body of a state file (after its 16-byte header).</summary>
    internal static byte[] Inflate(byte[] file)
    {
        var o = new MemoryStream();
        using (var z = new BrotliStream(new MemoryStream(file, 16, file.Length - 16), CompressionMode.Decompress)) z.CopyTo(o);
        return o.ToArray();
    }

    /// <summary>Where the chip's raw section of a version 1 body starts: the magic whose length field ends the body.</summary>
    internal static int SectionAt(byte[] body)
    {
        for (int i = 0; i + 12 <= body.Length; i++)
        {
            if (BitConverter.ToUInt32(body, i) != 0x3153534D) continue; // the section magic (MSS1, little-endian)
            if (BitConverter.ToInt32(body, i + 8) == body.Length - i - 12) return i;
        }
        return -1;
    }

    internal static byte[] Flip(byte[] body, int at)
    {
        byte[] b = (byte[])body.Clone();
        b[at] ^= 0xFF;
        return b;
    }

    internal static byte[] Patch(byte[] body, int at, byte[] value)
    {
        byte[] b = (byte[])body.Clone();
        value.CopyTo(b, at);
        return b;
    }

    /// <summary>A state file with the same header as <paramref name="goodFile"/> and the given body (Brotli, as SaveState writes it).</summary>
    internal static byte[] WithBody(byte[] goodFile, byte[] body)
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
