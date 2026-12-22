using CommodoreCore;
using NesCore;
using NesCore.Achievements;
using NesCore.Systems;

/// <summary>
/// coretest on the VIC-20 and the C64 (CommodoreCore, BeamRacer's firmware, a BASIC program that keeps drawing random characters
/// and reads the keyboard and joystick): determinism, rewind, run-ahead, rollback netplay, movies with a power cycle (with keys in
/// the frames' keyboard bytes), RAM search and the achievements map, through <see cref="IConsoleCore"/> only.
/// </summary>
static partial class CoreTest
{
    static void CommodoreCores()
    {
        foreach (var kind in new[] { CbmKind.C64, CbmKind.Vic20 })
        {
            int start = kind == CbmKind.C64 ? 0x0801 : 0x1001;
            int screen = kind == CbmKind.C64 ? 1024 : 7680;
            // a BASIC loop typed in: random characters on the screen, GET and print keys, the current key (C5h) into 830
            Func<IConsoleCore?> make = () =>
            {
                CbmMachine m = kind == CbmKind.C64 ? new C64() : new Vic20();
                m.SampleRate = 48000;
                m.FirmwareChoice = CbmFirmwareChoice.BuiltIn;
                m.Load("empty.prg", [(byte)start, (byte)(start >> 8), 0, 0]);
                for (int i = 0; i < 100; i++) m.RunFrame();
                m.AutoType($"10 POKE {screen}+RND(1)*400,RND(1)*255:GET A$:IF A$<>\"\" THEN PRINT A$;\r20 POKE 830,PEEK(197):GOTO 10\rRUN\r");
                for (int i = 0; i < 60; i++) m.RunFrame();
                return m;
            };
            var probe = (CbmMachine)make()!;
            string sys = ConsoleSystems.Name(probe.System);
            Check(probe.System == (kind == CbmKind.C64 ? ConsoleSystem.Commodore64 : ConsoleSystem.Vic20) && probe.FrameWidth > 0
                && probe.FrameHeight is > 0 and <= 240 && probe.Input.Ports.Count == 2 && probe.Input.FlagsOffset == 11 && probe.Input.Keyboard != null
                && probe.Input.Keyboard.Offset == 12 && probe.Input.Keyboard.Keys.Count == 66,
                $"{sys}: system, {probe.FrameRate:F4} fps, {probe.FrameWidth}x{probe.FrameHeight}, 2 joystick ports, a keyboard of {probe.Input.Keyboard?.Keys.Count} keys at byte 12");
            GbDeterminism(make, sys);
            GbRewind(make, sys);
            GbRunAhead(make, sys);
            GbNetplay(make, sys);
            GbMovies(make, sys);
            var core = make()!;
            var ram = core.Memory.First(m => m.Name == "ram");
            ram.Poke(0x033C, 0x5A);
            var rs = RamSearch.ForCore(core);
            rs.FirstScan(RamFormat.U8, ScanCompare.Equal, 0x5A);
            Check(Enumerable.Range(0, rs.Count).Any(i => rs.Address(i) == 0x033C), $"{sys}: ram search finds a value poked at 033Ch ({rs.Count} results)");
            var ach = core.FindMemory(MemoryKind.Achievements)!;
            Check(ach.Peek(0x033C) == 0x5A && ach.Size == AchievementSession.MemoryMapSize(core.System) && AchievementSession.ConsoleId(core.System) == (kind == CbmKind.C64 ? 30u : 34u),
                $"{sys}: achievements map (64 KB of RAM) and console id {AchievementSession.ConsoleId(core.System)}");
            Check(core is IBiosCore { BiosId: BiosIds.BuiltIn } bc && bc.UseBios(BiosIds.BuiltIn) && !bc.UseBios(0x12345678), $"{sys}: firmware identity (built-in) for states and netplay");
        }
    }
}
