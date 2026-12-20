using GwCore;
using NesCore;
using NesCore.Achievements;
using NesCore.Systems;

/// <summary>
/// coretest on the Game &amp; Watch core, with a small SM510 program written here (no game needed): it strobes the movement keys
/// and adds what it reads into RAM over and over, so the state follows the input. Determinism, rewind, run-ahead, rollback
/// netplay, movies with a power cycle, RAM search, no achievements and no battery, and the NES pad conversion the apps use,
/// through <see cref="IConsoleCore"/> only; the Game Boy checks are system-neutral and are reused.
/// </summary>
static partial class CoreTest
{
    static void GameAndWatchCore()
    {
        byte[] rom = GwPadProgram();
        Func<IConsoleCore?> make = () =>
        {
            var g = new Gw { SampleRate = 48000 };
            g.Load(rom);
            return g;
        };
        var probe = make()!;
        const string sys = "Game & Watch";
        probe.RunFrame();
        Check(probe.System == ConsoleSystem.GameAndWatch && probe.FrameRate == 64 && probe.FrameWidth == Gw.FrameWidth && probe.FrameHeight == Gw.FrameHeight
            && probe.Input.Ports.Count == 1 && probe.Input.Ports[0].Buttons.Count == 9 && probe.Input.FlagsOffset == 11
            && ConsoleSystems.NominalFrameRate(ConsoleSystem.GameAndWatch) == probe.FrameRate && Gw.LooksLikeProgram(rom),
            $"{sys}: system, {probe.FrameRate} fps, {probe.FrameWidth}x{probe.FrameHeight}, {probe.Input.Ports.Count} port, 9 buttons, flags at byte 11, a dump's layout");
        GbDeterminism(make, sys);
        GbRewind(make, sys);
        GbRunAhead(make, sys);
        GbNetplay(make, sys);
        GbMovies(make, sys);
        GwMemory(make()!, sys);
        GwPad(sys);
    }

    static void GwMemory(IConsoleCore core, string sys)
    {
        for (int k = 0; k < 30; k++) { core.ApplyInput(GbScript(k)); core.RunFrame(); }
        var ram = core.Memory.First(m => m.Name == "ram");
        ram.Poke(0x45, 0x9);
        var rs = RamSearch.ForCore(core);
        rs.FirstScan(RamFormat.U8, ScanCompare.Equal, 0x9);
        Check(Enumerable.Range(0, rs.Count).Any(i => rs.Address(i) == 0x45), $"{sys}: ram search finds a value poked into RAM ({rs.Count} results)");
        Check(!AchievementSession.SupportsSystem(core.System) && core.FindMemory(MemoryKind.Achievements) == null,
            $"{sys}: no RetroAchievements (no achievements map)");
        Check(core is ICartridgeCore { HasBattery: false } c && c.GetBatteryRam() == null && core.BatteryRam == null, $"{sys}: no battery save");
    }

    /// <summary>The NES pad as the apps hand it to the core (GwNesPad): the d-pad, A = Action, B = Time, Start = Game A, Select =
    /// Game B, Turbo B = Alarm (held), Turbo A = autofire Action; reset / power flags carried, the rest dropped.</summary>
    static void GwPad(string sys)
    {
        Check(GwNesPad.FromNesPad(Controller.A, false) == GwInputLayout.Action && GwNesPad.FromNesPad(Controller.B, false) == GwInputLayout.Time
            && GwNesPad.FromNesPad(Controller.Start, false) == GwInputLayout.GameA && GwNesPad.FromNesPad(Controller.Select, false) == GwInputLayout.GameB
            && GwNesPad.FromNesPad(Controller.Up | Controller.Right, false) == (GwInputLayout.Up | GwInputLayout.Right)
            && GwNesPad.FromNesPad(Controller.Down | Controller.Left, true) == (GwInputLayout.Down | GwInputLayout.Left | GwInputLayout.Alarm),
            $"{sys}: NES pad A / B / Start / Select = Action / Time / Game A / Game B, turbo B = Alarm");
        var q = new PortInput { Pad1 = Controller.A, Turbo = PortInput.TurboB, Flags = PortInput.FlagMic | PortInput.FlagPower };
        var c = GwNesPad.FromNesPads(q, 1);
        Check(c.Pad1 == GwInputLayout.Alarm && c.Pad2 == GwInputLayout.Action >> 8 && c.Flags == PortInput.FlagPower && c.Turbo == 0,
            $"{sys}: the core's frame (Action in byte 1, Alarm, power kept, no turbo left)");
    }

    /// <summary>A 4 KiB SM510 program (encodings from Sharp's SM510 instruction table, along the page counter's step order): from
    /// the ACL address it sets the S1 strobe (WS) and then forever reads K (KTA), adds the word at 05h (ADD) and exchanges it back
    /// (EXC), and tests the BA input (TAL) so the Action key changes the sums too.</summary>
    static byte[] GwPadProgram()
    {
        var rom = new byte[Gw.Sm510RomSize];
        const int page = (3 * 16) + 7;
        int pl = 0;
        void B(params int[] bytes) { foreach (int v in bytes) { rom[(page * 64) + pl] = (byte)v; pl = GwCpu.NextStep(pl); } }
        B(0x63);                 // WS: W = 1 (strobe S1: the movement keys)
        B(0x5F, 0x05);           // LBL 05h
        int loop = pl;
        B(0x6A);                 // KTA
        B(0x08);                 // ADD: Acc + M
        B(0x10);                 // EXC 0: M <-> Acc
        B(0x5E);                 // TAL: the jump back is skipped while BA reads 1 (Action up: the input idles high)
        B(0x80 | loop);          // T loop
        B(0x08);                 // ADD (a second time while Action is up)
        B(0x10);                 // EXC 0
        B(0x80 | loop);          // T loop
        for (int p = 0; p < rom.Length / 64; p++) rom[(p * 64) + 63] = 0x80; // the dumps' filler at every page's 64th byte
        return rom;
    }
}
