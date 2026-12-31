using NesCore;
using NesCore.Systems;
using SnesCore;

/// <summary>
/// coretest on the real Super NES core (a krom SPC700 music ROM when fetched, which plays audio, otherwise gilyon's spctest):
/// determinism, rewind, run-ahead with exact audio, rollback netplay, movies with a power cycle, RAM search and the achievements
/// map, through <see cref="IConsoleCore"/> only. The Game Boy checks are system-neutral and are reused.
/// </summary>
static partial class CoreTest
{
    static void SuperNesCore()
    {
        string music = Path.Combine("testroms", "snes", "peterlemon", "SPC700", "Twinkle", "Twinkle.sfc");
        string rom = File.Exists(music) ? music : Path.Combine("testroms", "snes", "gilyon", "spctest", "spctest.sfc");
        if (!File.Exists(rom)) { Check(false, $"super nes: missing {rom} (scripts/fetch-snes-testroms.sh)"); return; }
        byte[] data = File.ReadAllBytes(rom);
        Func<IConsoleCore?> make = () =>
        {
            var s = new Snes { SampleRate = 48000 };
            s.Load(data);
            return s;
        };
        var probe = make()!;
        string sys = ConsoleSystems.Name(probe.System);
        probe.RunFrame();
        Check(probe.System == ConsoleSystem.SuperNes && Math.Abs(probe.FrameRate - 60.0988) < 1e-4 && probe.FrameWidth == 256
            && probe.FrameHeight == 224 && probe.AudioChannels == 2 && probe.Input.Ports.Count == 5
            && probe.Input.Ports[0].Buttons.Count == 12 && probe.Input.Ports[0].Buttons[3] == "Start" && probe.Input.FlagsOffset == 11,
            $"{sys}: system, {probe.FrameRate:F4} fps, 256x224, stereo, five 12-button ports (the Multiplayer 5), flags at byte 11");
        GbDeterminism(make, sys);
        StateFileMutations(make, sys, 40);
        GbRewind(make, sys);
        RewindMemoryCap(make, sys); // CoreTest.RewindHistory.cs
        GbRunAhead(make, sys);
        GbNetplay(make, sys);
        SnesPowerCycle(make, sys);
        GbMovies(make, sys);
        SnesMemory(make()!, sys);
    }

    /// <summary>A power cycle leaves nothing of the run before it but the cartridge RAM: two cores of the same game that ran
    /// different frames save the same state right after it. The 65C816's A, X, Y and flags and the frame count used to survive,
    /// and a movie from power on replayed differently on spctest, which reads Y before writing it (the movie check below).
    /// Unlike that check, this one does not depend on what the ROM happens to read.</summary>
    static void SnesPowerCycle(Func<IConsoleCore?> make, string sys)
    {
        var a = make()!;
        for (int k = 0; k < 40; k++) { a.ApplyInput(GbScript(k)); a.RunFrame(); }
        var b = make()!;
        for (int k = 0; k < 17; k++) { b.ApplyInput(GbScript(k + 3)); b.RunFrame(); }
        var fresh = make()!;
        // the same pads held on all three (the buttons are the controller's, not the console's, and outlive a power cycle)
        foreach (var c in new[] { a, b, fresh }) { c.ApplyInput(default); c.PowerOn(); }
        byte[] sa = a.SaveState(), sb = b.SaveState(), sf = fresh.SaveState();
        Check(sa.AsSpan().SequenceEqual(sb) && sa.AsSpan().SequenceEqual(sf),
            $"{sys}: a power cycle leaves nothing of the run before it (cores after 40, 17 and 0 frames save the same state)");
    }

    static void SnesMemory(IConsoleCore core, string sys)
    {
        for (int k = 0; k < 30; k++) { core.ApplyInput(GbScript(k)); core.RunFrame(); }
        var bus = core.FindMemory(MemoryKind.Bus)!;
        bus.Poke(0x7E1042, 0x99);
        bus.Poke(0x7F0010, 0x5A);
        var rs = RamSearch.ForCore(core);
        rs.FirstScan(RamFormat.U8, ScanCompare.Equal, 0x99);
        bool found = Enumerable.Range(0, rs.Count).Any(i => rs.Address(i) == 0x7E1042);
        Check(found && bus.Peek(0x001042) == 0x99, $"{sys}: ram search finds a value poked at $7E1042, mirrored at $001042 ({rs.Count} results)");
        var ach = core.FindMemory(MemoryKind.Achievements)!;
        Check(ach.Peek(0x1042) == 0x99 && ach.Peek(0x10010) == 0x5A && ach.Size >= 0x20000,
            $"{sys}: achievements map: work RAM at 0 ({ach.Size:X} bytes)");
    }
}
