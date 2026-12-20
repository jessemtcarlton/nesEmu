using NesCore;
using NesCore.Achievements;
using NesCore.Systems;
using PmCore;

/// <summary>
/// coretest on the Pokémon Mini core (built-in BIOS), with a small program written here (no game needed): it reads the key pad over
/// and over and adds what it reads into RAM, so the state follows the input. Determinism, rewind, run-ahead, rollback netplay,
/// movies with a power cycle, RAM search, the achievements map and the NES pad conversion the apps use, through
/// <see cref="IConsoleCore"/> only; the Game Boy checks are system-neutral and are reused.
/// </summary>
static partial class CoreTest
{
    static void PokemonMiniCore()
    {
        byte[] rom = PmPadProgram();
        Func<IConsoleCore?> make = () =>
        {
            var p = new Pm { SampleRate = 48000 };
            p.Load(rom);
            return p;
        };
        var probe = make()!;
        const string sys = "Pokémon Mini";
        probe.RunFrame();
        Check(probe.System == ConsoleSystem.PokemonMini && Math.Abs(probe.FrameRate - 71.89) < 0.01 && probe.FrameWidth == 96
            && probe.FrameHeight == 64 && probe.Input.Ports.Count == 1 && probe.Input.Ports[0].Buttons.Count == 9 && probe.Input.FlagsOffset == 11
            && Math.Abs(ConsoleSystems.NominalFrameRate(ConsoleSystem.PokemonMini) - probe.FrameRate) < 1e-9,
            $"{sys}: system, {probe.FrameRate:F4} fps, {probe.FrameWidth}x{probe.FrameHeight}, {probe.Input.Ports.Count} port, 9 buttons, flags at byte 11");
        GbDeterminism(make, sys);
        GbRewind(make, sys);
        GbRunAhead(make, sys);
        GbNetplay(make, sys);
        GbMovies(make, sys);
        PmMemory(make()!, sys);
        PmPad(sys);
    }

    static void PmMemory(IConsoleCore core, string sys)
    {
        for (int k = 0; k < 30; k++) { core.ApplyInput(GbScript(k)); core.RunFrame(); }
        var ram = core.Memory.First(m => m.Name == "ram");
        ram.Poke(0x234, 0x99);
        var rs = RamSearch.ForCore(core);
        rs.FirstScan(RamFormat.U8, ScanCompare.Equal, 0x99);
        bool found = Enumerable.Range(0, rs.Count).Any(i => rs.Address(i) == 0x1234); // CPU addresses: RAM is at 1000h
        Check(found, $"{sys}: ram search finds a value poked into RAM ({rs.Count} results)");
        var ach = core.FindMemory(MemoryKind.Achievements)!;
        var pm = (Pm)core;
        Check(ach.Peek(0x1234) == 0x99 && ach.Peek(0x1500) == ram.Peek(0x500) && ach.Peek(0x0010) == pm.Peek(0x0010)
            && ach.Size == AchievementSession.MemoryMapSize(core.System) && ach.Size == 0x2000,
            $"{sys}: achievements map: the CPU's 0-1FFFh (BIOS, then RAM at 1000h), {ach.Size:X} bytes");
        Check(AchievementSession.ConsoleId(core.System) == 24u, $"{sys}: RetroAchievements console id");
        var eeprom = core.Memory.First(m => m.Name == "eeprom");
        Check(eeprom.Size == 8192 && ((ICartridgeCore)core).GetBatteryRam() is { Length: 8192 }, $"{sys}: the 8 KB EEPROM is the battery save");
    }

    /// <summary>The NES pad as the apps hand it to the core (PmNesPad): A, B, Select = C, Start = power, the d-pad; the microphone
    /// flag is the shake; reset / power flags carried, the rest dropped.</summary>
    static void PmPad(string sys)
    {
        Check(PmNesPad.FromNesPad(Controller.A, false) == PmInputLayout.A && PmNesPad.FromNesPad(Controller.B, false) == PmInputLayout.B
            && PmNesPad.FromNesPad(Controller.Select, false) == PmInputLayout.C && PmNesPad.FromNesPad(Controller.Start, false) == PmInputLayout.Power
            && PmNesPad.FromNesPad(Controller.Up | Controller.Right, false) == (PmInputLayout.Up | PmInputLayout.Right)
            && PmNesPad.FromNesPad(Controller.Down | Controller.Left, true) == (PmInputLayout.Down | PmInputLayout.Left | PmInputLayout.Shake),
            $"{sys}: NES pad A / B / Select / Start = A / B / C / power, the microphone = shake");
        var q = new PortInput { Pad1 = Controller.Select, Flags = PortInput.FlagMic | PortInput.FlagReset };
        var c = PmNesPad.FromNesPads(q, true);
        Check(c.Pad1 == PmInputLayout.C && c.Pad2 == PmInputLayout.Shake >> 8 && c.Flags == PortInput.FlagReset, $"{sys}: the core's frame (C, shake in byte 1, reset kept)");
    }

    /// <summary>A 16 KiB Pokémon Mini cartridge (S1C88 encodings from the Pokémon Mini instruction set tables): the header's
    /// reset entry jumps to 2300h, which then forever reads KEY_PAD (2052h) and adds it into RAM at 1500h.</summary>
    static byte[] PmPadProgram()
    {
        var rom = new byte[0x4000];
        Array.Fill(rom, (byte)0xFF);
        int at = 0x2300;
        void B(params int[] bytes) { foreach (int v in bytes) rom[at++] = (byte)v; }
        int loop = at;
        B(0xC5, 0x52, 0x20);      // ld hl, 2052h
        B(0x45);                  // ld a, [hl]
        B(0xC5, 0x00, 0x15);      // ld hl, 1500h
        B(0x03);                  // add a, [hl]
        B(0x68);                  // ld [hl], a
        B(0xF1, loop - (at + 1)); // jrs loop (the target is the address of the instruction's last byte + the displacement)
        rom[0x2100] = (byte)'M'; rom[0x2101] = (byte)'N';
        int d = 0x2300 - 0x2104;  // jrl from the reset entry
        rom[0x2102] = 0xF3; rom[0x2103] = (byte)d; rom[0x2104] = (byte)(d >> 8);
        return rom;
    }
}
