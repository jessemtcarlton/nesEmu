using BeamRacer.Libretro;
using NesCore;
using NesCore.Media;
using NesCore.Systems;
using NesEmu;
using SaturnCore;

/// <summary>
/// saturntest: what the apps need of the core (no Sega code: BeamRacer's own test BIOS and disc, SaturnTestImages). A disc whose
/// first sector starts "SEGA SEGASATURN " is a Saturn disc; the region of a disc by its IP's area symbols and the setting; which
/// BIOS suits a region; the chosen BIOS file first; the host's frame (two 16-bit pads, the reset and power flags in byte 11)
/// reaching the pads and the power switch; the controller rows giving the Saturn's buttons in PadButtons' order; the libretro
/// core's buttons by name and its console from the disc; a state of the named format (version 2) round trip, and a later
/// version, a version 1 state and a state of another game refused with the console unchanged.
/// </summary>
static partial class SaturnTest
{
    static CdImage TestDisc(string areas = "JTUE")
    {
        var iso = SaturnTestImages.DiscIso();
        System.Text.Encoding.ASCII.GetBytes(areas.PadRight(10)).CopyTo(iso, 0x40);
        return CdImage.FromIso("apps.iso", new MemoryStream(iso, false));
    }

    static void AppChecks()
    {
        // the disc's console and region
        using (var d = TestDisc()) Check(RomFiles.DetectCd(d) == ConsoleSystem.Saturn, "apps: a disc starting \"SEGA SEGASATURN \" is a Saturn disc");
        char Area(string areas, string setting = "auto") { using var d = TestDisc(areas); return SaturnRegion.For(setting, d); }
        Check(Area("JTUE") == 'U' && Area("J") == 'J' && Area("E") == 'E' && Area("JE") == 'J' && Area("") == 'U' && Area("J", "eu") == 'E' && Area("U", "jp") == 'J',
            "apps: the region is the disc's (U first, then J, then E; none: U) unless the setting names one");
        Check(SaturnRegion.AreaCode('J') == 1 && SaturnRegion.AreaCode('U') == 4 && SaturnRegion.AreaCode('E') == 0x0C, "apps: the SMPC area codes 1, 4 and 0Ch");
        // the BIOS for a region: the usual image first, another of the region, another region's, an unknown image last
        const uint J101 = 0x224B752C, J100 = 0x2ABA43C2, U101a = 0x4AFCF0FA;
        Check(SaturnBiosFile.Rank(J101, 'J') == 0 && SaturnBiosFile.Rank(J100, 'J') == 1 && SaturnBiosFile.Rank(U101a, 'J') == 2
              && SaturnBiosFile.Rank(U101a, 'E') == 0 && SaturnBiosFile.Rank(U101a, 'U') == 0 && SaturnBiosFile.Rank(J101, 'U') == 2
              && SaturnBiosFile.Rank(0x12345678, 'U') == 3, "apps: the BIOS ranks (1.01 for Japan, 1.01a for North America and Europe, then the region's, then any known)");
        string dir = Path.Combine(Path.GetTempPath(), "brsaturnapps-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        string? chosen = SaturnBiosFile.Chosen;
        try
        {
            string file = Path.Combine(dir, "test-bios.bin");
            File.WriteAllBytes(file, SaturnTestImages.Bios());
            SaturnBiosFile.Chosen = file;
            var found = SaturnBiosFile.Find('J', null);
            Check(found != null && found.Crc == SaturnBios.FromImage(SaturnTestImages.Bios()).Crc, "apps: the chosen BIOS file is used for every region, known or not");
        }
        finally
        {
            SaturnBiosFile.Chosen = chosen;
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        // the host's frame: pad 1 in bytes 0-1, pad 2 in 2-3, the flags in byte 11
        var sat = AppConsole();
        var frame = new PortInput { Pad1 = 0x10, Pad2 = 0x10, Pad3 = 0x01, Pad4 = 0x00 }.ToFrame(); // pad 1: A and Start; pad 2: Up
        sat.ApplyInput(frame);
        Check(sat.GetPortButtons(0) == 0x1010 && sat.GetPortButtons(1) == 0x0001 && sat.Machine.Smpc.Pads[1] == 0x0001,
            $"apps: the host's frame gives pad 1 bytes 0-1 and pad 2 bytes 2-3 (pads {sat.GetPortButtons(0):X4} {sat.GetPortButtons(1):X4})");
        for (int f = 0; f < 20; f++) sat.RunFrame();
        uint counted = SaturnTestImages.Counter(sat);
        sat.ApplyInput(new PortInput { Flags = PortInput.FlagPower }.ToFrame());
        Check(Saturn.FlagsByte == 11 && sat.Frames == 0 && SaturnTestImages.Counter(sat) < counted,
            $"apps: the host's power flag (byte 11) starts the console again (frames {sat.Frames}, counter {counted} before)");

        // the controller rows: each Saturn row gives its button's bit in Saturn.PadButtons' order, with its name
        var rows = InputMap.RowsFor(ConsoleSystem.Saturn);
        bool named = rows.Count == Saturn.PadButtons.Length;
        for (int i = 0; named && i < rows.Count; i++)
            named = string.Equals(InputMap.ButtonLabel(rows[i], ConsoleSystem.Saturn), Saturn.PadButtons[i], StringComparison.Ordinal)
                && InputResolver.Clean(1 << i, ConsoleSystem.Saturn) == 1 << i;
        Check(named && ControllersEditor.Consoles.Any(c => c.System == ConsoleSystem.Saturn),
            "apps: the Saturn's controller rows are its 13 buttons in the pad's order, shown in the controller settings");
        var r = new InputResolver(InputMap.Defaults());
        ulong P(int e) => 1UL << e;
        int Pad(int e) => r.Resolve(0, null, P(e), false, ConsoleSystem.Saturn);
        Check(Pad(PadElem.A) == 1 << 4 && Pad(PadElem.B) == 1 << 5 && Pad(PadElem.RB) == 1 << 6 && Pad(PadElem.X) == 1 << 7 && Pad(PadElem.Y) == 1 << 8
              && Pad(PadElem.LB) == 1 << 9 && Pad(PadElem.LT) == 1 << 10 && Pad(PadElem.RT) == 1 << 11 && Pad(PadElem.DUp) == 1,
            "apps: a controller's A B / RB, X Y / LB and LT RT are the Saturn's A B C, X Y Z and L R");
        Check(InputResolver.Clean(0x3 | 0x10, ConsoleSystem.Saturn) == 0x10, "apps: opposite directions cancel on the Saturn pad");

        // libretro: the buttons by name, the console from a disc
        var map = PadMap.For(sat, 0);
        Check(map.Buttons[0] == 1u << 5 && map.Buttons[1] == 1u << 4 && map.Buttons[8] == 1u << 6 && map.Buttons[9] == 1u << 8 && map.Buttons[10] == 1u << 7
              && map.Buttons[11] == 1u << 9 && map.Buttons[12] == 1u << 10 && map.Buttons[13] == 1u << 11 && map.Buttons[3] == 1u << 12,
            "apps: libretro's RetroPad gives the Saturn's buttons as the Mega Drive's (Y B A = A B C, L X R = X Y Z), L2 / R2 = L / R");
        Check(CoreFactory.SystemOf([], "game.cue", CoreFamily.Find("saturn")) == ConsoleSystem.Saturn && CoreFamily.Find("saturn")!.Firmware.Contains("sega_101.bin"),
            "apps: the libretro Saturn core takes a disc and looks for the BIOS by its usual names");

        // the named state format
        for (int f = 0; f < 10; f++) sat.RunFrame();
        var state = sat.SaveState();
        uint at = sat.StateHash();
        for (int f = 0; f < 10; f++) sat.RunFrame();
        sat.LoadState(state);
        Check(BitConverter.ToInt32(state, 4) == 2 && sat.StateHash() == at, $"apps: a state (named format, version 2, {state.Length} bytes) loads back to the same machine");
        string? Refused(byte[] bad)
        {
            uint before = sat.StateHash();
            try { sat.LoadState(bad); return "loaded"; }
            catch (InvalidDataException e) { return sat.StateHash() == before ? e.Message : "changed: " + e.Message; }
        }
        var newer = (byte[])state.Clone(); newer[4] = 3;
        var v1 = (byte[])state.Clone(); v1[4] = 1;
        var other = (byte[])state.Clone(); other[8] ^= 1;
        string? n = Refused(newer), o1 = Refused(v1), g = Refused(other), cut = Refused(state[..^9]);
        Check(n!.Contains("newer", StringComparison.Ordinal) && o1!.Contains("incompatible", StringComparison.Ordinal) && g!.Contains("another game", StringComparison.Ordinal)
              && !cut!.StartsWith("loaded", StringComparison.Ordinal) && !cut.StartsWith("changed", StringComparison.Ordinal),
            $"apps: a later version, a version 1 state, another game's and a cut state are refused, the console unchanged ({n}; {o1}; {g}; {cut})");
        sat.CloseDiscs();
    }

    /// <summary>The Saturn on the test BIOS with the test disc, as the apps start it.</summary>
    static Saturn AppConsole()
    {
        var bios = SaturnBios.FromImage(SaturnTestImages.Bios());
        var s = new Saturn { BiosProvider = () => bios };
        s.LoadDiscs([TestDisc()], [("apps", "apps.iso")], 0);
        return s;
    }
}
