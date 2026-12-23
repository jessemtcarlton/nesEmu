using FmTownsCore;
using NesCore.Systems;

/// <summary>
/// coretest on the FM Towns (FmTownsCore) with the user's ROMs (FMTOWNS_ROMS: a folder or zip; skipped without them), running the
/// boot floppy fmtownstest writes (FmTownsTest.BootFloppy): determinism, rewind, run-ahead, rollback netplay and movies with a
/// power cycle, through <see cref="IConsoleCore"/> only.
/// </summary>
static partial class CoreTest
{
    static void TownsCore()
    {
        if (TownsRoms.Read(Environment.GetEnvironmentVariable("FMTOWNS_ROMS")) is not { } roms)
        {
            Console.WriteLine("SKIP  FM Towns: no ROMs (FMTOWNS_ROMS)");
            return;
        }
        string path = Path.Combine(Path.GetTempPath(), $"beamracer-coretest-towns-{Environment.ProcessId}.hdm");
        File.WriteAllBytes(path, FmTownsTest.BootFloppy());
        try
        {
            Func<IConsoleCore?> make = () => FmTownsTest.MakeBooted(roms, path, 240);
            var probe = make()!;
            string sys = ConsoleSystems.Name(probe.System);
            Check(probe.System == ConsoleSystem.FmTowns && probe.FrameWidth == 640 && probe.Input.Keyboard?.Offset == 12 && probe.AudioChannels == 2,
                $"{sys}: system, {probe.FrameRate:F2} fps, {probe.FrameWidth}x{probe.FrameHeight}, stereo, keyboard at byte 12");
            GbDeterminism(make, sys);
            GbRewind(make, sys);
            GbRunAhead(make, sys);
            GbNetplay(make, sys);
            GbMovies(make, sys);
            TownsBrotliBomb(make, sys);
        }
        finally { try { File.Delete(path); } catch (IOException) { } }
    }
    /// <summary>A state that inflates to 64 MB (a few kilobytes of Brotli) is refused, and the load allocates less than the cap: the body
    /// is read up to the cap, then refused, not copied whole.</summary>
    static void TownsBrotliBomb(Func<IConsoleCore?> make, string sys)
    {
        var m = make()!;
        byte[] good = m.SaveState();
        using var bomb = new MemoryStream();
        bomb.Write(good, 0, 20); // the header of an FM Towns state is 20 bytes
        using (var z = new System.IO.Compression.BrotliStream(bomb, System.IO.Compression.CompressionLevel.Fastest, true))
        {
            var zeros = new byte[1 << 20];
            for (int i = 0; i < 64; i++) z.Write(zeros);
        }
        byte[] evil = bomb.ToArray();
        long before = GC.GetAllocatedBytesForCurrentThread();
        string got;
        try { m.LoadState(evil); got = "loaded"; }
        catch (InvalidDataException) { got = "refused"; }
        catch (Exception e) { got = "threw " + e.GetType().Name; }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(got == "refused" && allocated < 64L << 20, $"{sys}: a 64 MB Brotli bomb in a {evil.Length >> 10} KB state is refused ({got}, {allocated >> 20} MB allocated)");
    }

}
