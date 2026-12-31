using NesCore.Systems;
using Ps1Core;

/// <summary>
/// coretest on the PlayStation (Ps1Core) with the user's BIOS (PS1_BIOS: the file, read in place; skipped without it), running the
/// BIOS with the drive empty from its memory card and CD player shell (700 frames in, past the intro, which reads no pad): determinism, rewind, run-ahead, rollback
/// netplay and movies with a power cycle, through <see cref="IConsoleCore"/> only.
/// </summary>
static partial class CoreTest
{
    static void Ps1CoreChecks()
    {
        string? path = Environment.GetEnvironmentVariable("PS1_BIOS");
        if (path == null || !File.Exists(path))
        {
            Console.WriteLine("SKIP  PlayStation: no BIOS (PS1_BIOS)");
            return;
        }
        var bios = Ps1Bios.FromFile(path);
        Func<IConsoleCore?> make = () =>
        {
            var p = new Playstation { BiosFor = _ => bios };
            p.LoadBiosOnly();
            for (int i = 0; i < 700; i++) p.RunFrame(); // past the intro: the shell reads the pads
            return p;
        };
        var probe = make()!;
        string sys = ConsoleSystems.Name(probe.System);
        Check(probe.System == ConsoleSystem.PlayStation && probe.AudioChannels == 2 && probe.Input.Ports.Count == 8,
            $"{sys}: system, {probe.FrameRate:F2} fps, {probe.FrameWidth}x{probe.FrameHeight}, stereo, eight pads (two ports, each with a multitap)");
        GbDeterminism(make, sys);
        GbRewind(make, sys);
        GbRunAhead(make, sys);
        GbNetplay(make, sys);
        GbMovies(make, sys);
    }
}
