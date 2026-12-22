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
        }
        finally { try { File.Delete(path); } catch (IOException) { } }
    }
}
