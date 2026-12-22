using MsxCore;
using NesCore;
using NesCore.Achievements;
using NesCore.Systems;

/// <summary>
/// coretest on the MSX and the MSX2 (MsxCore, BeamRacer's BIOS, msxtest's cartridge that echoes keys and reads the joystick):
/// determinism, rewind, run-ahead, rollback netplay, movies with a power cycle (with keys in the frames' keyboard bytes), RAM
/// search and the achievements map, through <see cref="IConsoleCore"/> only.
/// </summary>
static partial class CoreTest
{
    static void MsxCores()
    {
        foreach (var model in new[] { MsxModel.Msx1, MsxModel.Msx2 })
        {
            Func<IConsoleCore?> make = () =>
            {
                var m = new Msx(model, MsxRegion.Japan, false) { SampleRate = 48000, FirmwareChoice = MsxFirmwareChoice.BuiltIn };
                m.Load("test.rom", MsxTest.TestCartridge());
                for (int i = 0; i < 60; i++) m.RunFrame();
                return m;
            };
            var probe = (Msx)make()!;
            string sys = ConsoleSystems.Name(probe.System);
            Check(probe.System == (model == MsxModel.Msx1 ? ConsoleSystem.Msx : ConsoleSystem.Msx2) && probe.FrameWidth >= 256
                && probe.FrameHeight is >= 192 and <= 480 && probe.Input.Ports.Count == 2 && probe.Input.FlagsOffset == 11 && probe.Input.Keyboard != null
                && probe.Input.Keyboard.Offset == 12,
                $"{sys}: system, {probe.FrameRate:F4} fps, {probe.FrameWidth}x{probe.FrameHeight}, 2 joystick ports, a keyboard of {probe.Input.Keyboard?.Keys.Count} keys at byte 12");
            GbDeterminism(make, sys);
            GbRewind(make, sys);
            GbRunAhead(make, sys);
            GbNetplay(make, sys);
            GbMovies(make, sys);
            var core = make()!;
            var ram = core.Memory.First(m => m.Name == "ram");
            var ach = core.FindMemory(MemoryKind.Achievements)!;
            ach.Poke(0xE000, 0x5A); // page 3's RAM through the CPU's view
            var rs = RamSearch.ForCore(core);
            rs.FirstScan(RamFormat.U8, ScanCompare.Equal, 0x5A);
            Check(rs.Count > 0 && ach.Peek(0xE000) == 0x5A, $"{sys}: ram search finds a value poked through the achievements map ({rs.Count} results)");
            Check(ach.Size == AchievementSession.MemoryMapSize(core.System) && AchievementSession.ConsoleId(core.System) == 29u,
                $"{sys}: achievements map (64 KB) and console id {AchievementSession.ConsoleId(core.System)}");
            Check(core is IBiosCore { BiosId: BiosIds.BuiltIn } bc && bc.UseBios(BiosIds.BuiltIn) && !bc.UseBios(0x12345678), $"{sys}: firmware identity (built-in) for states and netplay");
        }
    }
}
