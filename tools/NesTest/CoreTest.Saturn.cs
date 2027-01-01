using NesCore.Media;
using NesCore.Systems;
using SaturnCore;

/// <summary>
/// coretest on the Saturn (SaturnCore): BeamRacer's own test BIOS and disc (SaturnTestImages: a program counting in high work
/// RAM, no Sega code), 60 frames in: determinism, rewind, run-ahead, rollback netplay and movies with a power cycle, through
/// <see cref="IConsoleCore"/> only; the two pads' bytes of the host frame and the power flag in byte 11 (the SNES / Mega Drive
/// frame's place, where the apps put it).
/// </summary>
static partial class CoreTest
{
    static Saturn SaturnTestConsole(int frames)
    {
        var bios = SaturnBios.FromImage(SaturnTestImages.Bios());
        var s = new Saturn { SampleRate = 48000, BiosProvider = () => bios };
        s.LoadDiscs([CdImage.FromIso("coretest.iso", new MemoryStream(SaturnTestImages.DiscIso(), false))], [("coretest", "coretest.iso")], 0);
        for (int i = 0; i < frames; i++) s.RunFrame();
        return s;
    }

    static void SaturnCoreChecks()
    {
        Func<IConsoleCore?> make = () => SaturnTestConsole(60);
        var probe = (Saturn)make()!;
        string sys = ConsoleSystems.Name(probe.System);
        uint before = SaturnTestImages.Counter(probe);
        probe.RunFrame();
        Check(probe.System == ConsoleSystem.Saturn && probe.AudioChannels == 2 && probe.Input.Ports.Count == 2 && SaturnTestImages.Counter(probe) > before,
            $"{sys}: system, {probe.FrameRate:F2} fps, {probe.FrameWidth}x{probe.FrameHeight}, stereo, two pads, the test BIOS's program runs");
        // pad 2's buttons sit in the frame's bytes 2-3 (the host's Pad3 / Pad4 bytes, as the Super NES's and the Mega Drive's)
        var f = new InputFrame();
        probe.Input.SetButtons(ref f, 1, 1u << 12); // pad 2's Start
        probe.ApplyInput(f);
        Check(probe.GetPortButtons(1) == 1u << 12 && f[3] == 0x10, $"{sys}: pad 2's Start in the frame's byte 3 (buttons {probe.GetPortButtons(1):X}, byte {f[3]:X2})");
        // the power flag in byte 11: the console starts again, its counter from 0
        var r = new InputFrame();
        r[11] = NesCore.PortInput.FlagPower;
        for (int i = 0; i < 30; i++) probe.RunFrame();
        uint high = SaturnTestImages.Counter(probe);
        probe.ApplyInput(r);
        probe.RunFrame();
        Check(SaturnTestImages.Counter(probe) < high, $"{sys}: the power flag in the frame's byte 11 starts the console again (counter {high} before, {SaturnTestImages.Counter(probe)} after)");
        probe.CloseDiscs();
        GbDeterminism(make, sys);
        GbRewind(make, sys);
        GbRunAhead(make, sys);
        GbNetplay(make, sys);
        GbMovies(make, sys);
    }
}
