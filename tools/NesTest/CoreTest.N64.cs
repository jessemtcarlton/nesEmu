using N64Core;
using NesCore.Systems;

/// <summary>
/// coretest on the Nintendo 64 (N64Core): a game from N64_ROM (read in place; a game reads its pads, so the input checks mean
/// something), else BeamRacer's test cartridge with its I/O loop (it reads pad 1 and keeps the AI's DMA going), 120 frames in: determinism, rewind, run-ahead, rollback
/// netplay and movies with a power cycle, through <see cref="IConsoleCore"/> only; and the four pads' bytes of the frame.
/// </summary>
static partial class CoreTest
{
    static void N64CoreChecks()
    {
        string? path = Environment.GetEnvironmentVariable("N64_ROM");
        byte[] rom = path != null && File.Exists(path) ? File.ReadAllBytes(path) : N64TestCartridge.Build(io: true);
        if (path == null) Console.WriteLine("NOTE  Nintendo 64: BeamRacer's test cartridge with its pad and sound loop (N64_ROM names a game)");
        Func<IConsoleCore?> make = () =>
        {
            var n = new Nintendo64 { SampleRate = 48000 };
            n.LoadRom(rom);
            for (int i = 0; i < 120; i++) n.RunFrame();
            return n;
        };
        var probe = (Nintendo64)make()!;
        string sys = ConsoleSystems.Name(probe.System);
        Check(probe.System == ConsoleSystem.Nintendo64 && probe.AudioChannels == 2 && probe.Input.Ports.Count == 4,
            $"{sys}: system, {probe.FrameRate:F2} fps, {probe.FrameWidth}x{probe.FrameHeight}, stereo, four pads");
        // pad 3's buttons and stick sit in the frame's tail (bytes 12-13 and 16-17) and reach the controller
        var f = new InputFrame();
        probe.Input.SetButtons(ref f, 2, 1); // A
        var stick = probe.Input.Controls.First(c => c.Device == "Pad 3" && c.Name == "Stick X");
        stick.Write(ref f, 100);
        probe.ApplyInput(f);
        Check(probe.GetPortButtons(2) == 1 && f[12] == 1 && f[N64InputLayout.StickByte34] == 100,
            $"{sys}: pad 3's A and stick in the frame's bytes 12 and 16 (buttons {probe.GetPortButtons(2)}, stick byte {f[N64InputLayout.StickByte34]})");
        probe.Dispose();
        GbDeterminism(make, sys);
        GbRewind(make, sys);
        GbRunAhead(make, sys);
        GbNetplay(make, sys);
        GbMovies(make, sys);
    }
}
