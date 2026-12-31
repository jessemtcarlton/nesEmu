using MdCore;
using NesCore;
using NesCore.Achievements;
using NesCore.Systems;

/// <summary>
/// coretest on the 32X (the Mega Drive core with the adapter), running BeamRacer's own 32X test program
/// (tools/NesTest/MarsDemo/demo.s, assembled here) on the built-in boot ROMs: the boot hand-off, determinism, rewind, run-ahead,
/// rollback netplay, movies, state round trips, damaged and foreign states refused with the console unchanged, the boot ROMs'
/// identity in states, RAM search over the SDRAM and the achievements map, through <see cref="IConsoleCore"/>.
/// </summary>
static partial class CoreTest
{
    static void MarsCore()
    {
        byte[] data = MarsBootTest.Demo();
        Func<IConsoleCore?> make = () =>
        {
            var m = new Md { SampleRate = 48000, MarsBiosOverride = MarsBios.BuiltIn };
            m.Load(data, "demo.32x");
            return m;
        };
        var md = (Md)make()!;
        IConsoleCore probe = md;
        const string sys = "32X";
        for (int i = 0; i < 120; i++) probe.RunFrame();
        int count = md.Mars!.Comm[6];
        Check(probe.System == ConsoleSystem.Sega32X && probe.FrameWidth == 320 && probe.FrameHeight is 224 or 240 && probe.AudioChannels == 2
            && probe.Input.Ports.Count == 8 && count > 60, // eight pads: a Team Player in each port (MdInputLayout)
            $"{sys}: system {probe.System}, {probe.FrameWidth}x{probe.FrameHeight}, {probe.AudioChannels} channels, {probe.Input.Ports.Count} pads, the master SH-2 drew {count} frames in 120");
        var colours = new HashSet<uint>(probe.FrameBuffer.Take(probe.FrameWidth * probe.FrameHeight));
        Check(colours.Count > 100, $"{sys}: the 32X picture shows the pattern ({colours.Count} colours)");
        GbDeterminism(make, sys);
        MarsRewind(make, sys);
        GbRunAhead(make, sys);
        GbNetplay(make, sys);
        GbMovies(make, sys);
        MarsStates(make, sys);
        MarsMemory(make()!, sys);
    }

    /// <summary>Rewind as the Game Boy check does it, with the memory a 32X history needs (a state is ~680 KB: the hosts keep
    /// every second or third frame in 128 / 48 MB; here every frame for 120 steps).</summary>
    static void MarsRewind(Func<IConsoleCore?> make, string sys)
    {
        var core = make()!;
        var rw = new RewindBuffer(seconds: 10, interval: 1, memoryBudgetBytes: 160L * 1024 * 1024);
        var hash = new uint[301]; var pic = new uint[301];
        for (int k = 1; k <= 300; k++)
        {
            core.ApplyInput(GbScript(k)); core.RunFrame();
            hash[k] = core.StateHash(); pic[k] = FbHash(core);
            rw.Capture(core);
        }
        bool ok = true;
        for (int k = 300; k > 200; k--)
            if (!rw.StepBack(core) || core.StateHash() != hash[k - 1] || FbHash(core) != pic[k]) { ok = false; Console.WriteLine($"      step back to {k - 1} differs"); break; }
        Check(ok, $"{sys}: rewind 100 steps back, every state and re-rendered picture equals the original frame");
        var coarse = make()!;
        var rw3 = new RewindBuffer(30, 3, 48L * 1024 * 1024);
        for (int k = 1; k <= 600; k++) { coarse.ApplyInput(GbScript(k)); coarse.RunFrame(); rw3.Capture(coarse); }
        Check(rw3.SecondsAvailable >= 3, $"{sys}: the phones' history (every third frame in 48 MB) holds {rw3.SecondsAvailable:0.0} s");
    }

    static void MarsStates(Func<IConsoleCore?> make, string sys)
    {
        var a = (Md)make()!;
        for (int i = 0; i < 90; i++) a.RunFrame();
        byte[] st = a.SaveState();
        uint hash = a.StateHash();
        for (int i = 0; i < 60; i++) a.RunFrame();
        uint later = a.StateHash();
        var b = (Md)make()!;
        b.LoadState(st);
        Check(b.StateHash() == hash, $"{sys}: a state loads into a fresh console with the same hash");
        for (int i = 0; i < 60; i++) b.RunFrame();
        Check(b.StateHash() == later && b.FrameBuffer.AsSpan().SequenceEqual(a.FrameBuffer), $"{sys}: and runs on to the same frames");

        // damaged: a flipped byte inside the compressed body, a cut-off file, another game's state, a Mega Drive state
        uint before = b.StateHash();
        bool Refused(byte[] bad)
        {
            try { b.LoadState(bad); return false; }
            catch (InvalidDataException) { return b.StateHash() == before; }
        }
        var flipped = (byte[])st.Clone();
        for (int i = 40; i < flipped.Length; i += 97) flipped[i] ^= 0xA5;
        Check(Refused(flipped), $"{sys}: a damaged state is refused, the console unchanged");
        Check(Refused(st[..(st.Length / 2)]), $"{sys}: a cut-off state is refused, the console unchanged");
        var other = (byte[])st.Clone();
        other[8] ^= 1;
        Check(Refused(other), $"{sys}: another game's state is refused");
        var mdState = (byte[])st.Clone();
        mdState[0] ^= 0xFF;
        Check(Refused(mdState), $"{sys}: a state that is not a 32X state is refused");

        // the boot ROMs' identity: a state naming boot ROMs that are not here is refused, and says which
        var foreign = (byte[])st.Clone();
        BitConverter.TryWriteBytes(foreign.AsSpan(20), 0x12345678u);
        string msg = "";
        try { b.LoadState(foreign); }
        catch (InvalidDataException e) { msg = e.Message; }
        Check(msg.Length > 0 && b.StateHash() == before && b.BiosId == BiosIds.BuiltIn,
            $"{sys}: a state made with other boot ROMs (not here) is refused: \"{msg}\"");
    }

    static void MarsMemory(IConsoleCore core, string sys)
    {
        for (int k = 0; k < 30; k++) { core.ApplyInput(GbScript(k)); core.RunFrame(); }
        var sdram = core.Memory.First(m => m.Name == "sdram");
        sdram.Poke(0x2345, 0x77);
        var rs = RamSearch.ForCore(core);
        rs.FirstScan(RamFormat.U8, ScanCompare.Equal, 0x77);
        bool found = Enumerable.Range(0, rs.Count).Any(i => rs.Address(i) == 0x06002345);
        Check(found, $"{sys}: ram search finds a value poked in SDRAM at 06002345h ({rs.Count} results)");
        var ach = core.FindMemory(MemoryKind.Achievements)!;
        core.Memory.First(m => m.Name == "ram").Poke(0x1235, 0x99);
        Check(ach.Peek(0x1234) == 0x99 && ach.Peek(0x10000 + 0x2344) == 0x77 && ach.Size == AchievementSession.MemoryMapSize(core.System) && ach.Size == 0x50000,
            $"{sys}: achievements map: 68000 RAM then SDRAM at 10000h, each word's bytes swapped, {ach.Size:X} bytes");
        Check(AchievementSession.ConsoleId(core.System) == 10u, $"{sys}: RetroAchievements console id 10");
    }
}
