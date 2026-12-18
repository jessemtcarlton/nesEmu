using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using NesCore;

// scoreboard [--root <dir containing testroms/>] [--out docs/accuracy/scoreboard.md] [--mesen <Mesen.exe> [--mesen-what auto|manual|all]]
//            [--only <suite name text>]
//
// Runs every test ROM of the catalogue below (every suite in testroms/, see testroms/SOURCES.md) and writes a Markdown scoreboard:
// our result per ROM, MesenCE's result for the machine-checkable ROMs (run here through Mesen's Lua test runner with --mesen, otherwise
// taken from the cached docs/accuracy/scoreboard-mesence.tsv), and the published results of other emulators and of real hardware from
// the TASVideos "NES Accuracy Tests" table (docs/accuracy/tasvideos-nes-accuracy-tests.tsv).
//
// Result detection per suite (Kind):
//   Blargg       blargg's $6000 status protocol, or the on-screen "Passed"/"Failed"/"$01" result of the older ROMs (Program.RunBlargg)
//   Screen       the ROM's documented on-screen result, read from the nametable (per-suite decoder and rule)
//   HolyMapperel the board report of Holy Mapperel, checked against the configuration in the ROM's NES 2.0 header
//   NesTestLog   nestest.nes against nestest.log; AccuracyCoin: every test of the cartridge
//   Manual       no machine-readable result (audio, interactive or picture tests): listed with what to check, not scored
static class Scoreboard
{
    public enum Kind { Blargg, Screen, HolyMapperel, NesTestLog, AccuracyCoin, Manual }

    public sealed record Suite(string Name, string Category, string Path, Kind Kind, string Source, string Notes = "")
    {
        public bool Pal { get; init; }
        public int Frames { get; init; } = 60 * 60;
        /// <summary>Screen kind: (rom file name, decoded nametable text) -> true/false when the result is on screen, null while running.</summary>
        public Func<string, string, bool?>? Check { get; init; }
        /// <summary>Screen kind: nametable byte -> character (default: ASCII 0x20-0x7E).</summary>
        public Func<int, char>? Charset { get; init; }
        /// <summary>Only these files (relative to Path); default every .nes below Path except source folders.</summary>
        public string[]? Files { get; init; }
    }

    const string CN = "christopherpow/nes-test-roms";
    /// <summary>Frames compared with MesenCE for the ROMs without a machine-readable result.</summary>
    const int DiffFrames = 600;

    public static readonly Suite[] Suites =
    {
        // ---------------------------------------------------------------- CPU
        new("instr_test-v5", "CPU", "instr_test-v5", Kind.Blargg, CN + " (blargg)") { Frames = 60 * 120 },
        new("instr_test-v3", "CPU", "instr_test-v3", Kind.Blargg, CN + " (blargg)") { Frames = 60 * 120 },
        new("nes_instr_test", "CPU", "nes_instr_test", Kind.Blargg, CN + " (blargg)"),
        new("instr_timing", "CPU", "instr_timing", Kind.Blargg, CN + " (blargg)") { Frames = 60 * 120 },
        new("instr_misc", "CPU", "instr_misc", Kind.Blargg, CN + " (blargg)"),
        new("cpu_interrupts_v2", "CPU", "cpu_interrupts_v2", Kind.Blargg, CN + " (blargg)"),
        new("cpu_dummy_reads", "CPU", "cpu_dummy_reads", Kind.Blargg, CN + " (blargg)"),
        new("cpu_dummy_writes", "CPU", "cpu_dummy_writes", Kind.Blargg, CN + " (bisqwit)"),
        new("cpu_exec_space", "CPU", "cpu_exec_space", Kind.Blargg, CN + " (bisqwit)"),
        new("cpu_flag_concurrency", "CPU", "cpu_flag_concurrency", Kind.Blargg, "bisqwit test1.zip",
            "The nesdev wiki lists the expected result as uncertain (never confirmed on hardware); scored by the ROM's own verdict."),
        new("cpu_reset", "CPU", "cpu_reset", Kind.Blargg, CN + " (blargg)"),
        new("cpu_timing_test6", "CPU", "cpu_timing_test6", Kind.Blargg, CN + " (blargg)"),
        new("branch_timing_tests", "CPU", "branch_timing_tests", Kind.Blargg, CN + " (blargg)"),
        new("blargg_nes_cpu_test5", "CPU", "blargg_nes_cpu_test5", Kind.Blargg, CN + " (blargg)"),
        new("nestest", "CPU", "other/nestest.nes", Kind.NesTestLog, CN + " (kevtris)", "Automation mode ($C000) compared line by line with nestest.log."),
        new("saxtest", "CPU", "heemin_famicom_tests/saxtest", Kind.Screen, "HeeminTV/Famicom-Tests")
        {
            Charset = HeeminChar,
            Check = (_, s) => s.Contains("FAILED") ? false : Regex.Count(s, @"- ?OK\b") >= 4 ? true : null,
            Notes = "All addressing modes of the unofficial SAX opcode; each of the 4 lines shows '- OK' or '- FAILED'.",
        },
        new("AccuracyCoin", "CPU/PPU/APU", "accuracycoin/AccuracyCoin.nes", Kind.AccuracyCoin, "100thCoin/AccuracyCoin", "Every test on the cartridge (one row per test is in the AccuracyCoin section)."),

        // ---------------------------------------------------------------- PPU
        new("ppu_vbl_nmi", "PPU", "ppu_vbl_nmi", Kind.Blargg, CN + " (blargg)"),
        new("vbl_nmi_timing", "PPU", "vbl_nmi_timing", Kind.Blargg, CN + " (blargg)"),
        new("ppu_open_bus", "PPU", "ppu_open_bus", Kind.Blargg, CN + " (blargg)"),
        new("ppu_read_buffer", "PPU", "ppu_read_buffer", Kind.Blargg, CN + " (bisqwit)"),
        new("blargg_ppu_tests_2005.09.15b", "PPU", "blargg_ppu_tests_2005.09.15b", Kind.Blargg, CN + " (blargg)"),
        new("oam_read", "PPU", "oam_read", Kind.Blargg, CN + " (blargg)"),
        new("oam_stress", "PPU", "oam_stress", Kind.Blargg, CN + " (blargg)"),
        new("sprite_hit_tests_2005.10.05", "PPU", "sprite_hit_tests_2005.10.05", Kind.Blargg, CN + " (blargg)"),
        new("ppu_sprite_hit", "PPU", "ppu_sprite_hit", Kind.Blargg, "blargg (2010, archived blargg.8bitalley.com)", "Successor of sprite_hit_tests_2005.10.05."),
        new("sprite_overflow_tests", "PPU", "sprite_overflow_tests", Kind.Blargg, CN + " (blargg)"),
        new("ppu_sprite_overflow", "PPU", "ppu_sprite_overflow", Kind.Blargg, "blargg (2010, archived blargg.8bitalley.com)", "Successor of sprite_overflow_tests."),
        new("nmi_sync", "PPU", "nmi_sync", Kind.Manual, CN + " (blargg)", "Picture test: the demo's vertical lines must stay perfectly still (readme.txt)."),
        new("scanline", "PPU", "scanline", Kind.Manual, CN + " (Quietust)", "Picture test: the split must be on the marked scanline without jitter."),
        new("scanline-a1", "PPU", "scanline-a1", Kind.Manual, CN + " (Quietust)", "Picture test (variant of scanline)."),
        new("scrolltest", "PPU", "scrolltest", Kind.Manual, CN, "Picture test: scrolling split."),
        new("full_palette", "PPU", "full_palette", Kind.Manual, CN + " (blargg)", "Picture test: all 512 colours via mid-frame palette writes."),
        new("tvpassfail", "PPU", "tvpassfail", Kind.Manual, CN + " (tepples)", "Picture test: needs an NTSC composite filter to show PASS."),
        new("window5", "PPU", "window5", Kind.Manual, CN, "Picture test: raster window effect."),
        new("blargg_litewall", "PPU", "blargg_litewall", Kind.Manual, CN + " (blargg)", "Picture demos."),

        // ---------------------------------------------------------------- APU
        new("apu_test", "APU", "apu_test", Kind.Blargg, CN + " (blargg)"),
        new("apu_reset", "APU", "apu_reset", Kind.Blargg, CN + " (blargg)"),
        new("blargg_apu_2005.07.30", "APU", "blargg_apu_2005.07.30", Kind.Blargg, CN + " (blargg)"),
        new("pal_apu_tests", "APU (PAL)", "pal_apu_tests", Kind.Blargg, CN + " (blargg)", "Run with the region forced to PAL.") { Pal = true },
        new("dmc_dma_during_read4", "APU", "dmc_dma_during_read4", Kind.Blargg, CN + " (blargg)"),
        new("sprdma_and_dmc_dma", "APU", "sprdma_and_dmc_dma", Kind.Blargg, CN + " (blargg)"),
        new("apu_mixer", "APU", "apu_mixer", Kind.Manual, CN + " (blargg)", "Audio test: the reference tone and the channel under test must cancel (silence)."),
        new("dmc_tests", "APU", "dmc_tests", Kind.Manual, CN + " (blargg)", "Audio-only tests, no picture and no $6000 result."),
        new("blargg_apu_older", "APU", "blargg_apu_older", Kind.Manual, "blargg (archived blargg.8bitalley.com/parodius/nes-tests/older)",
            "Audio tests with reference recordings (<name>.wav, square_timer_div2: correct.wav)."),
        new("volume_tests", "APU", "volume_tests", Kind.Manual, CN + " (tepples)", "Audio test with reference recordings."),
        new("dpcmletterbox", "APU", "dpcmletterbox", Kind.Manual, CN + " (tepples)", "Picture test: DMC IRQ split; the letterbox must be stable."),
        new("soundtest", "APU", "soundtest", Kind.Manual, CN, "Interactive sound test."),

        // ---------------------------------------------------------------- mappers
        new("mmc3_test_2", "Mapper", "mmc3_test_2", Kind.Blargg, CN + " (blargg)"),
        new("mmc3_test", "Mapper", "mmc3_test", Kind.Blargg, CN + " (blargg)"),
        new("mmc3_irq_tests", "Mapper", "mmc3_irq_tests", Kind.Blargg, CN + " (blargg)"),
        new("holy_mapperel", "Mapper", "holy_mapperel", Kind.HolyMapperel, "pinobatch/holy-mapperel v0.02 (tepples)",
            "Board report (mapper, PRG/CHR/WRAM size and test, 4-digit detailed result) checked against the ROM's NES 2.0 header.") { Frames = 60 * 30 },
        new("n163_rammirroringtest", "Mapper", "heemin_famicom_tests/n163_rammirroringtest", Kind.Screen, "HeeminTV/Famicom-Tests")
        {
            Check = (_, s) => s.Contains("WRAM IS NOT MIRRORED") ? true : s.Contains("WRAM IS MIRRORED") ? false : null,
            Notes = "Mapper 19 with an iNES 1 header: $6000-$7FFF must be one 8 KiB RAM, not a mirrored 2 KiB chunk.",
        },
        new("test28", "Mapper", "other/test28.nes", Kind.Manual, CN + " (tepples, 2012)",
            "Interactive Action 53 test (2012 version, before the final mapper 28 spec): ours and MesenCE both stop at 'Fail! 2 ... bus conflict' (MesenCE draws the text in another colour); "
            + "Holy Mapperel's mapper 28 ROMs (which reproduce test28's bank logic) pass."),
        new("exram", "Mapper", "exram", Kind.Manual, CN + " (Quietust)", "Picture test: copper bars run from MMC5 ExRAM."),
        new("mmc5test", "Mapper", "mmc5test", Kind.Manual, CN + " (Drag)", "Interactive MMC5 test."),
        new("mmc5test_v2", "Mapper", "mmc5test_v2", Kind.Manual, CN + " (AWJ)", "Interactive MMC5 test."),
        new("mmc5 split", "Mapper", "mmc5", Kind.Manual, "local (provenance not recorded)", "Picture test: MMC5 vertical split."),
        new("MMC1_A12", "Mapper", "MMC1_A12", Kind.Manual, CN, "Picture test: MMC1 CHR bank switching on A12."),
        new("m22chrbankingtest", "Mapper", "m22chrbankingtest", Kind.Manual, CN, "Picture test: VRC2a CHR banking (0-127.png is the CHR sheet)."),
        new("nrom368", "Mapper", "nrom368", Kind.Manual, CN, "NROM-368 (PRG at $4800): test1 runs, fail368 shows the failure screen on NROM-256-only emulators."),
        new("fdsirqtests", "Mapper", "fdsirqtests", Kind.Manual, CN + " (Sour)", "FDS timer IRQ tests: need the FDS BIOS (not in testroms/).") { Files = new[] { "fdsirqtests.fds", "fdsirqtestsV7_patched.fds" } },

        // ---------------------------------------------------------------- input
        new("read_joy3", "Input", "read_joy3", Kind.Blargg, CN + " (blargg)", "thorough_test is automatic; test_buttons and count_errors* are interactive.")
            { Files = new[] { "thorough_test.nes" } },
        new("read_joy3 (interactive)", "Input", "read_joy3", Kind.Manual, CN + " (blargg)", "Interactive.") { Files = new[] { "test_buttons.nes", "count_errors.nes", "count_errors_fast.nes" } },
        new("allpads", "Input", "allpads", Kind.Manual, "pinobatch/allpads-nes v0.09 (tepples)", "Interactive controller identification."),
        new("PaddleTest3", "Input", "PaddleTest3", Kind.Manual, CN, "Interactive Arkanoid paddle test."),
        new("vaus-test", "Input", "vaus-test", Kind.Manual, CN + " (tepples)", "Interactive Arkanoid paddle test."),
        new("time_nes_latency", "Input", "time_nes_latency", Kind.Manual, "blargg (archived blargg.8bitalley.com)", "Interactive latency measurement."),

        // ---------------------------------------------------------------- misc / demos
        new("stress", "Misc", "stress", Kind.Manual, CN + " (Flubba)", "NEStress: interactive menu; known to report failures on real hardware too."),
        new("240pee", "Misc", "240pee", Kind.Manual, CN + " (tepples)", "240p test suite: interactive."),
        new("demos", "Demo", "other", Kind.Manual, CN, "Demos and homebrew without a pass/fail result."),
        new("demos (more)", "Demo", "", Kind.Manual, CN, "Demos and homebrew without a pass/fail result.")
            { Files = new[] { "nes15-1.0.0/nes15-NTSC.nes", "nes15-1.0.0/nes15-PAL.nes", "ny2011/ny2011.nes", "spritecans-2011/spritecans.nes", "stars_se/starsse.nes", "stomper/smwstomp.nes", "tutor/tutor.nes" } },
    };

    // ------------------------------------------------------------------ charsets / screen text

    static char Ascii(int t) => t >= 0x20 && t < 0x7F ? (char)t : ' ';

    /// <summary>Holy Mapperel writes (char &amp; $3F): '@'-'_' land on $00-$1F, ' '-'?' on $20-$3F.</summary>
    static char HolyChar(int t) => t < 0x20 ? (char)(t + 0x40) : t < 0x40 ? (char)t : ' ';

    /// <summary>saxtest.asm's tile enum: 0 = blank, 1-10 = digits, 11-36 = A-Z, then punctuation (44 = the dash before OK/FAILED).</summary>
    static char HeeminChar(int t) => t switch
    {
        0 => ' ',
        <= 10 => (char)('0' + t - 1),
        <= 36 => (char)('A' + t - 11),
        44 => '-',
        _ => '.',
    };

    static string ScreenText(Func<int, int> ntRead, Func<int, char> map)
    {
        var sb = new StringBuilder();
        for (int y = 0; y < 30; y++)
        {
            var line = new StringBuilder();
            for (int x = 0; x < 32; x++) line.Append(map(ntRead(0x2000 + y * 32 + x)));
            var l = line.ToString().TrimEnd();
            if (l.Length > 0) sb.AppendLine(l);
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------------ judges

    public sealed record Result(string Rom, string Status, string Detail)
    {
        public bool Pass => Status == "pass";
    }

    /// <summary>Holy Mapperel: expected configuration from the NES 2.0 header; the screen must report it with no problem.</summary>
    static bool? HolyCheck(string rom, string scr)
    {
        if (!scr.Contains("DETAILED TEST RESULT:")) return null;
        var h = File.ReadAllBytes(rom);
        int mapper = (h[6] >> 4) | (h[7] & 0xF0) | ((h[8] & 0x0F) << 8);
        int prgK = h[4] * 16, chrK = h[5] * 8;
        int chrRamK = (h[11] & 0x0F) == 0 ? 0 : (64 << (h[11] & 0x0F)) / 1024;
        if (mapper == 0) chrRamK = Math.Min(chrRamK, 8); // NROM cannot bank CHR: only 8 KiB of a larger CHR RAM is visible
        int wramK = Math.Max((h[10] & 0x0F) == 0 ? 0 : 64 << (h[10] & 0x0F), (h[10] >> 4) == 0 ? 0 : 64 << (h[10] >> 4)) / 1024;
        var lines = scr.Replace("\r", "").Split('\n').Select(l => l.Trim()).ToList();
        string mapLine = lines.FirstOrDefault() ?? "";
        // NROM and CNROM are reported as mapper 66 (README "Limits"): their board name is still right
        string[] okMappers = mapper is 0 or 3 ? new[] { $"{mapper:D3}", "066" } : new[] { $"{mapper:D3}" };
        bool ok = okMappers.Any(m => mapLine.StartsWith(m));
        ok &= lines.Contains($"{prgK}K PRG ROM");
        ok &= wramK > 0 ? lines.Any(l => l.StartsWith($"{wramK}K PRG RAM OK")) : lines.Contains("PRG RAM MISSING");
        ok &= chrK > 0 ? lines.Contains($"{chrK}K CHR ROM OK") : lines.Contains($"{chrRamK}K CHR RAM OK");
        ok &= lines.Any(l => l == "DETAILED TEST RESULT: 0000");
        return ok;
    }

    static Func<string, string, bool?>? CheckFor(Suite s) => s.Kind == Kind.HolyMapperel ? HolyCheck : s.Check;
    static Func<int, char> CharsetFor(Suite s) => s.Kind == Kind.HolyMapperel ? HolyChar : s.Charset ?? Ascii;

    /// <summary>Our core, Screen/HolyMapperel kinds: poll the nametable every 30 frames until the check decides.</summary>
    public static Result RunScreen(Suite s, string rom)
    {
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, rom));
        var check = CheckFor(s)!; var map = CharsetFor(s);
        string scr = "";
        for (int f = 0; f < s.Frames; f++)
        {
            nes.RunFrame();
            if (f % 30 != 29) continue;
            scr = ScreenText(a => nes.Mapper.PpuRead((ushort)a), map);
            if (check(rom, scr) is bool ok) return new(rom, ok ? "pass" : "fail", scr);
        }
        return new(rom, "fail", "TIMEOUT\n" + scr);
    }

    // ------------------------------------------------------------------ catalogue -> ROM list

    static readonly string[] RomExt = { ".nes", ".fds", ".unf", ".unif" };

    public static List<string> Roms(Suite s, string root)
    {
        string dir = Path.Combine(root, s.Path);
        if (s.Files != null) return s.Files.Select(f => Path.Combine(dir, f)).Where(File.Exists).ToList();
        if (File.Exists(dir)) return new() { dir };
        if (!Directory.Exists(dir)) return new();
        var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // a folder shared by several suites (read_joy3) lists its files explicitly; "other" holds nestest too
        foreach (var o in Suites) if (o != s && o.Path.Length > 0 && Path.GetFullPath(Path.Combine(root, o.Path)).StartsWith(Path.GetFullPath(dir) + Path.DirectorySeparatorChar)) foreach (var r in Roms(o, root)) claimed.Add(Path.GetFullPath(r));
        return Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
            .Where(f => RomExt.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .Where(f => !f.Replace('\\', '/').Contains("/source/") && !f.Replace('\\', '/').Contains("/obj/") && !claimed.Contains(Path.GetFullPath(f)))
            .Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    static string Rel(string root, string rom) => Path.GetRelativePath(root, rom).Replace('\\', '/');
    static string Key(string rel) => Regex.Replace(rel.ToLowerInvariant(), @"\.(nes|fds|unf|unif)$", "");

    // ------------------------------------------------------------------ Mesen (Lua test runner)

    static string LuaStr(string p) => "\"" + p.Replace("\\", "/").Replace("\"", "\\\"") + "\"";

    /// <summary>Lua for Mesen's --testrunner: follows blargg's $6000 protocol (including the reset request $81, like RunBlargg) and
    /// writes the final status/text ("F"), plus the nametables every 30 frames ("S") for the on-screen results; "T" = time-out.</summary>
    static string MesenScript(string outFile, int frames) => $$"""
local OUT, FRAMES = {{LuaStr(outFile)}}, {{frames}}
local f = io.open(OUT, "w")
local n, started, resetAt, stale = 0, false, -1, false
local cpu, ppu = emu.memType.nesMemory, emu.memType.nesPpuMemory
emu.addEventCallback(function()
  n = n + 1
  local sig = emu.read(0x6001, cpu) == 0xDE and emu.read(0x6002, cpu) == 0xB0 and emu.read(0x6003, cpu) == 0x61
  if sig then
    local st = emu.read(0x6000, cpu)
    if st == 0x80 then started = true; stale = false
    elseif st == 0x81 then
      if not stale then
        if resetAt < 0 then resetAt = n + 10
        elseif n >= resetAt then emu.reset(); resetAt = -1; stale = true end
      end
    elseif started then
      local t = {}
      for a = 0x6004, 0x6FFF do local b = emu.read(a, cpu); if b == 0 then break end; t[#t + 1] = string.format("%02X", b) end
      f:write(string.format("F %d %02X %s\n", n, st, table.concat(t))); f:close(); emu.stop(0); return
    end
  elseif n % 30 == 0 then
    local t = {}
    for a = 0x2000, 0x27FF do t[#t + 1] = string.format("%02X", emu.read(a, ppu)) end
    f:write(string.format("S %d %s\n", n, table.concat(t)))
  end
  if n >= FRAMES then f:write("T " .. n .. "\n"); f:close(); emu.stop(0) end
end, emu.eventType.endFrame)
""";

    /// <summary>Runs one ROM in Mesen and applies the same verdict rules as for our core.</summary>
    static Result RunMesen(string exe, Suite s, string rom, string work, int id)
    {
        string tag = $"sb{Environment.ProcessId}_{id}";
        string romFile = Path.Combine(work, tag + Path.GetExtension(rom));
        File.Copy(rom, romFile, true);
        string outFile = Path.Combine(work, tag + ".out"), lua = Path.Combine(work, tag + ".lua");
        File.WriteAllText(lua, MesenScript(outFile, s.Frames));
        var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        int timeout = Math.Max(60, s.Frames / 60);
        foreach (var x in new[] { "--testrunner", lua, romFile, "--timeout=" + timeout }) psi.ArgumentList.Add(x);
        using (var p = Process.Start(psi)!)
        {
            p.StandardOutput.ReadToEndAsync(); p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit((timeout + 30) * 1000)) { try { p.Kill(true); } catch { } }
        }
        string sav = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(exe))!, "Saves", tag + ".sav");
        var lines = File.Exists(outFile) ? File.ReadAllLines(outFile) : Array.Empty<string>();
        foreach (var x in new[] { romFile, outFile, lua, sav }) try { File.Delete(x); } catch { }
        if (lines.Length == 0) return new(rom, "error", "Mesen produced no output");

        var check = s.Kind == Kind.Blargg ? BlarggScreenCheck : CheckFor(s)!;
        var map = s.Kind == Kind.Blargg ? Ascii : CharsetFor(s);
        string last = "";
        foreach (var l in lines)
        {
            var q = l.Split(' ');
            if (q[0] == "F")
            {
                string text = q.Length > 3 ? Encoding.ASCII.GetString(Convert.FromHexString(q[3])) : "";
                byte st = Convert.ToByte(q[2], 16);
                return new(rom, st == 0 ? "pass" : "fail", $"status={st:X2}\n{text}");
            }
            if (q[0] == "S")
            {
                var nt = Convert.FromHexString(q[2]);
                last = ScreenText(a => nt[a - 0x2000], map);
                if (check(rom, last) is bool ok) return new(rom, ok ? "pass" : "fail", last);
            }
        }
        return new(rom, "fail", "TIMEOUT\n" + last);
    }

    /// <summary>The on-screen rules of Program.RunBlargg for ROMs without the $6000 protocol.</summary>
    static bool? BlarggScreenCheck(string rom, string scr)
    {
        if (scr.Contains("PASSED", StringComparison.OrdinalIgnoreCase)) return true;
        if (scr.Contains("FAILED", StringComparison.OrdinalIgnoreCase)) return false;
        if (scr.Contains("All tests complete")) return true;
        var code = Regex.Match(scr.Trim(), @"^\$([0-9A-F]{2})$");
        if (code.Success) return code.Groups[1].Value == "01";
        string[] crcs = Path.GetFileNameWithoutExtension(rom) switch
        {
            "dma_2007_read" => new[] { "159A7A8F", "5E3DF9C4" },
            "double_2007_read" => new[] { "85CFD627", "F018C287", "440EF923", "E52F41A5" },
            _ => Array.Empty<string>(),
        };
        return crcs.Any(c => scr.Contains(c)) ? true : null;
    }

    // ------------------------------------------------------------------ run + report

    public static int Run(string[] a, Func<string, int, (bool ok, string text)> runBlargg)
    {
        string root = "testroms", outMd = "docs/accuracy/scoreboard.md";
        string? mesen = null, only = null;
        string mesenWhat = "all", diffOut = Path.Combine(Path.GetTempPath(), "nes-scoreboard-diff");
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--root": root = Path.Combine(a[++i], "testroms"); break;
                case "--out": outMd = a[++i]; break;
                case "--mesen": mesen = a[++i]; break;
                case "--only": only = a[++i]; break;
                case "--mesen-what": mesenWhat = a[++i]; break; // auto | manual | all (default)
                case "--diff-out": diffOut = a[++i]; break;
            }
        }
        string docDir = Path.GetDirectoryName(Path.GetFullPath(outMd))!;
        string mesenCache = Path.Combine(docDir, "scoreboard-mesence.tsv"), tasFile = Path.Combine(docDir, "tasvideos-nes-accuracy-tests.tsv");
        var sw = Stopwatch.StartNew();

        var ours = new Dictionary<string, Result>(StringComparer.OrdinalIgnoreCase);
        var acRows = new List<(string name, bool pass, string status)>();
        var suites = Suites.Where(s => only == null || s.Name.Contains(only, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var s in suites)
        {
            var roms = Roms(s, root);
            if (s.Kind == Kind.Manual) { foreach (var r in roms) ours[Rel(root, r)] = new(r, "manual", s.Notes); continue; }
            if (s.Kind == Kind.AccuracyCoin)
            {
                foreach (var r in roms)
                {
                    var res = AccuracyCoinTest.RunAll(r, 60 * 120, null, out string err);
                    if (res == null) { ours[Rel(root, r)] = new(r, "fail", err); continue; }
                    foreach (var t in res.Where(t => !t.IsDraw)) acRows.Add((t.Name, t.Pass, t.Status));
                    int p = acRows.Count(x => x.pass);
                    ours[Rel(root, r)] = new(r, p == acRows.Count ? "pass" : "fail", $"{p}/{acRows.Count} tests pass");
                }
                continue;
            }
            if (s.Kind == Kind.NesTestLog)
            {
                foreach (var r in roms)
                {
                    bool ok = TestSuite.NesTestLog(r, Path.ChangeExtension(r, ".log"), out string why);
                    ours[Rel(root, r)] = new(r, ok ? "pass" : "fail", why);
                }
                continue;
            }
            var arr = new Result[roms.Count];
            Cartridge.ForceRegion = s.Pal ? Region.Pal : null;
            Limits.For(0, roms.Count, i =>
            {
                try
                {
                    if (s.Kind == Kind.Blargg) { var (ok, text) = runBlargg(roms[i], s.Frames); arr[i] = new(roms[i], ok ? "pass" : "fail", text); }
                    else arr[i] = RunScreen(s, roms[i]);
                }
                catch (Exception e) { arr[i] = new(roms[i], "fail", e.GetType().Name + ": " + e.Message); }
            });
            Cartridge.ForceRegion = null;
            foreach (var r in arr) ours[Rel(root, r.Rom)] = r;
            Console.WriteLine($"{s.Name,-30} {arr.Count(r => r.Pass),4}/{arr.Length}");
        }

        // MesenCE: run (and refresh the cache) or read the cache
        var mes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string mesenVersion = "MesenCE";
        if (File.Exists(mesenCache))
            foreach (var l in File.ReadLines(mesenCache))
            {
                if (l.StartsWith("# version ")) { mesenVersion = l[10..].Trim(); continue; }
                if (l.StartsWith('#')) continue;
                var q = l.Split('\t'); if (q.Length >= 2) mes[q[0]] = q[1];
            }
        if (mesen != null)
        {
            DiffTest.EnsureMesenConfig(mesen, false);
            mesenVersion = "MesenCE " + (FileVersionInfo.GetVersionInfo(mesen).ProductVersion ?? "?").Split('+')[0];
            string work = Path.Combine(Path.GetTempPath(), "nessb-" + Environment.ProcessId);
            Directory.CreateDirectory(work);
            int id = 0;
            foreach (var s in suites.Where(s => s.Kind is Kind.Blargg or Kind.Screen or Kind.HolyMapperel && !s.Pal && mesenWhat != "manual"))
                foreach (var r in Roms(s, root))
                {
                    var m = RunMesen(mesen, s, r, work, id++);
                    mes[Rel(root, r)] = m.Status;
                    Console.WriteLine($"  mesen {m.Status,-5} {Rel(root, r)}");
                }
            // picture / audio / interactive ROMs: is our picture at frame DiffFrames (no input) the same as Mesen's?
            Directory.CreateDirectory(diffOut); // ours | Mesen | difference for the ROMs whose picture differs
            foreach (var s in suites.Where(s => s.Kind == Kind.Manual && mesenWhat != "auto"))
                foreach (var r in Roms(s, root))
                {
                    string v;
                    try
                    {
                        bool loads = true;
                        try { var probe = new Nes(); Cartridge.Load(probe, r); } catch { loads = false; }
                        if (Path.GetExtension(r).Equals(".fds", StringComparison.OrdinalIgnoreCase)) v = "n/a (FDS BIOS)";
                        else if (!loads) v = "n/a (not loadable)";
                        else
                        {
                            var (op, mp2, ourReg, mesReg) = ComparePicture(mesen, r, DiffFrames, work);
                            int d = 0; for (int i = 0; i < op.Length; i++) if (op[i] != mp2[i]) d++;
                            v = d == 0 ? $"same picture @{DiffFrames}" : $"{d} px differ @{DiffFrames}";
                            if (!ourReg.Equals(mesReg, StringComparison.OrdinalIgnoreCase)) v += $" (region: ours {ourReg}, Mesen {mesReg})";
                            if (d > 0) DiffTest.SideBySide(op, mp2, Path.Combine(diffOut, Rel(root, r).Replace('/', '_') + ".png"));
                        }
                    }
                    catch (Exception e) { v = "error: " + e.GetType().Name; }
                    mes[Rel(root, r)] = v;
                    Console.WriteLine($"  mesen-pic {v,-22} {Rel(root, r)}");
                }
            try { Directory.Delete(work, true); } catch { }
            var sbm = new StringBuilder($"# version {mesenVersion}\n# rom\tresult (NesTest scoreboard --mesen; same verdict rules as for our core)\n");
            foreach (var kv in mes.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase)) sbm.Append($"{kv.Key}\t{kv.Value}\n");
            File.WriteAllText(mesenCache, sbm.ToString());
        }

        // TASVideos table
        var tas = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        string[] tasHdr = Array.Empty<string>();
        if (File.Exists(tasFile))
            foreach (var l in File.ReadLines(tasFile))
            {
                if (l.StartsWith('#')) continue;
                var q = l.Split('\t');
                if (q[0] == "Test ROM") { tasHdr = q; continue; }
                tas[q[0].ToLowerInvariant()] = q;
            }
        var tasAlias = new Dictionary<string, string> { ["full_palette/full_palette"] = "full_nes_palette" };
        string[] tasCols = { "Mesen", "Nestopia", "puNES", "Bizhawk (2.3)", "Nintendulator", "FCEUX(newPPU)", "NES (+PowerPak)", "Famicom AV (+EverDrive)" };
        string[] tasShort = { "Mesen", "Nestopia", "puNES", "BizHawk 2.3", "Nintendulator", "FCEUX (new PPU)", "NES + PowerPak", "Famicom AV + EverDrive" };
        string TasCell(string rel, int c)
        {
            string k = Key(rel);
            if (!tas.TryGetValue(k, out var row) && !(tasAlias.TryGetValue(k, out var al) && tas.TryGetValue(al, out row))) return "";
            int idx = Array.IndexOf(tasHdr, tasCols[c]);
            return idx >= 0 && idx < row.Length ? row[idx] : "";
        }

        var known = TestSuite.KnownFailures;
        string Cell(Result r)
        {
            string f = Path.GetFileName(r.Rom);
            return r.Status switch
            {
                "pass" => "pass",
                "manual" => "manual",
                _ => known.ContainsKey(f) ? "known fail" : "**FAIL**",
            };
        }
        static string Esc(string s) => s.Replace("|", "\\|").Replace("\r", "").Replace("\n", " / ").Trim();
        static string Short(string detail)
        {
            var d = detail.Replace("\r", "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
            return string.Join(" / ", d.Take(3));
        }

        // ---- Markdown
        var md = new StringBuilder();
        md.AppendLine("# Test ROM scoreboard");
        md.AppendLine();
        md.AppendLine("Generated by `NesTest scoreboard` (tools/NesTest/Scoreboard.cs); do not edit by hand. Regenerate from the repository root with");
        md.AppendLine();
        md.AppendLine("    NesTest scoreboard --root <folder containing testroms/> [--mesen <MesenCE Mesen.exe>]");
        md.AppendLine();
        md.AppendLine("Where every ROM comes from and under which licence: `testroms/SOURCES.md` (testroms/ itself is not in the repository).");
        md.AppendLine();
        md.AppendLine("Columns:");
        md.AppendLine();
        md.AppendLine("* **Ours**: `pass` / `**FAIL**` / `known fail` (expected, reason below) from the ROM's own machine-readable verdict; `manual` = the ROM has no");
        md.AppendLine("  machine-readable result (audio, interactive or picture test) and is not scored.");
        md.AppendLine($"* **{mesenVersion}**: the same ROM and the same verdict rules, run headless through Mesen's Lua test runner (`--mesen`; cached in");
        md.AppendLine("  `scoreboard-mesence.tsv`). PAL-only suites, nestest and AccuracyCoin are not run there (`n/a`). For `manual` ROMs the column");
        md.AppendLine($"  says instead whether our picture after {DiffFrames} frames without input is identical to MesenCE's (color indices, same power-on");
        md.AppendLine("  CPU/PPU phase as the `NesTest diff` harness): `same picture`, or how many pixels differ (`NesTest mesenshot` shows them). That is");
        md.AppendLine("  evidence, not a verdict: MesenCE is not hardware.");
        md.AppendLine("* **TASVideos** columns: results published on <https://tasvideos.org/EmulatorResources/NESAccuracyTests> (copied to");
        md.AppendLine("  `tasvideos-nes-accuracy-tests.tsv`; versions there are old and the page says it may be out of date). Empty = not listed there.");
        md.AppendLine();

        // summary
        int tp = 0, tf = 0, tk = 0, tm = 0, mp = 0, mt = 0;
        md.AppendLine("## Summary");
        md.AppendLine();
        md.AppendLine($"| Suite | Category | ROMs | Ours: pass | fail | known fail | manual | {mesenVersion}: pass | Source |");
        md.AppendLine("|---|---|---:|---:|---:|---:|---:|---:|---|");
        foreach (var s in suites)
        {
            var rels = Roms(s, root).Select(r => Rel(root, r)).ToList();
            if (rels.Count == 0) { md.AppendLine($"| {s.Name} | {s.Category} | 0 | | | | | | {Esc(s.Source)} (missing) |"); continue; }
            var rs = rels.Select(r => ours[r]).ToList();
            int p = rs.Count(r => r.Pass), m = rs.Count(r => r.Status == "manual");
            int k = rs.Count(r => !r.Pass && r.Status != "manual" && known.ContainsKey(Path.GetFileName(r.Rom)));
            int f = rs.Count - p - m - k;
            if (s.Kind == Kind.AccuracyCoin) { p = acRows.Count(x => x.pass); f = acRows.Count - p; }
            var mr = rels.Where(mes.ContainsKey).Select(r => mes[r]).ToList();
            string mcell = mr.Count == 0 ? (s.Kind == Kind.Manual ? "" : "n/a")
                : s.Kind == Kind.Manual ? $"{mr.Count(x => x.StartsWith("same"))}/{mr.Count} same picture" : $"{mr.Count(x => x == "pass")}/{mr.Count}";
            tp += p; tf += f; tk += k; tm += m;
            if (s.Kind != Kind.Manual) { mp += mr.Count(x => x == "pass"); mt += mr.Count; }
            md.AppendLine($"| {s.Name} | {s.Category} | {rs.Count} | {(s.Kind == Kind.Manual ? "" : p)} | {(f > 0 ? $"**{f}**" : s.Kind == Kind.Manual ? "" : "0")} | {(k > 0 ? k : "")} | {(m > 0 ? m : "")} | {mcell} | {Esc(s.Source)} |");
        }
        md.AppendLine($"| **total** | | | **{tp}** | **{tf}** | {tk} | {tm} | {mp}/{mt} | |");
        md.AppendLine();
        md.AppendLine("AccuracyCoin counts its individual tests (one ROM).");
        md.AppendLine();

        // known failures
        var kf = ours.Values.Where(r => !r.Pass && r.Status != "manual" && known.ContainsKey(Path.GetFileName(r.Rom))).ToList();
        var uf = ours.Values.Where(r => !r.Pass && r.Status != "manual" && !known.ContainsKey(Path.GetFileName(r.Rom))).ToList();
        md.AppendLine("## Failures");
        md.AppendLine();
        if (kf.Count + uf.Count == 0) md.AppendLine("None.");
        foreach (var r in kf) md.AppendLine($"* `{Rel(root, r.Rom)}` (known): {Esc(known[Path.GetFileName(r.Rom)])}. Output: {Esc(Short(r.Detail))}");
        foreach (var r in uf) md.AppendLine($"* `{Rel(root, r.Rom)}`: {Esc(Short(r.Detail))}");
        md.AppendLine();

        // per-ROM tables
        foreach (var cat in suites.Select(s => s.Category).Distinct())
        {
            md.AppendLine($"## {cat}");
            md.AppendLine();
            foreach (var s in suites.Where(s => s.Category == cat))
            {
                var rels = Roms(s, root).Select(r => Rel(root, r)).ToList();
                md.AppendLine($"### {s.Name}");
                md.AppendLine();
                md.AppendLine($"Source: {Esc(s.Source)}. Detection: {KindText(s.Kind)}.{(s.Notes.Length > 0 ? " " + Esc(s.Notes) : "")}");
                md.AppendLine();
                if (rels.Count == 0) { md.AppendLine("Not present in testroms/."); md.AppendLine(); continue; }
                if (s.Kind == Kind.AccuracyCoin)
                {
                    md.AppendLine("| Test | Ours | Result code |");
                    md.AppendLine("|---|---|---|");
                    foreach (var t in acRows) md.AppendLine($"| {Esc(t.name)} | {(t.pass ? "pass" : "**FAIL**")} | {Esc(t.status)} |");
                    md.AppendLine();
                    continue;
                }
                md.AppendLine($"| ROM | Ours | {mesenVersion} | " + string.Join(" | ", tasShort.Select(x => "TASVideos: " + x)) + " |");
                md.AppendLine("|---|---|---|" + string.Concat(Enumerable.Repeat("---|", tasShort.Length)));
                foreach (var rel in rels)
                {
                    var r = ours[rel];
                    string mc = mes.TryGetValue(rel, out var mv) ? mv : s.Kind is Kind.Manual ? "" : "n/a";
                    string oc = Cell(r);
                    md.AppendLine($"| `{rel}` | {oc} | {mc} | " + string.Join(" | ", Enumerable.Range(0, tasCols.Length).Select(c => Esc(TasCell(rel, c)))) + " |");
                }
                md.AppendLine();
            }
        }
        Directory.CreateDirectory(docDir);
        File.WriteAllText(outMd, md.ToString().Replace("\r\n", "\n"));

        Console.WriteLine($"\nours: {tp} pass, {tf} fail, {tk} known, {tm} manual; {mesenVersion}: {mp}/{mt}; wrote {outMd} ({sw.Elapsed.TotalSeconds:F0} s)");
        foreach (var r in uf) Console.WriteLine($"  FAIL {Rel(root, r.Rom)}:\n      " + string.Join("\n      ", r.Detail.Replace("\r", "").Split('\n').Where(x => x.Trim().Length > 0)));
        return uf.Count == 0 ? 0 : 1;
    }

    /// <summary>Screen color indices after <paramref name="frames"/> frames without input, ours and MesenCE's (same power-on CPU/PPU
    /// phase and settings as the diff harness, see DiffTest).</summary>
    static (ushort[] ours, ushort[] mesen, string ourRegion, string mesenRegion) ComparePicture(string exe, string rom, int frames, string work)
    {
        string tag = "pic" + Environment.ProcessId + "_" + Interlocked.Increment(ref _picId);
        string romFile = Path.Combine(work, tag + Path.GetExtension(rom));
        File.Copy(rom, romFile, true);
        try
        {
            var m = DiffTest.RunMesen(exe, romFile, work, tag, new byte[frames + 2], frames, Math.Max(60, frames / 30), dumpFrame: frames);
            if (m.DumpScr == null) throw new InvalidOperationException("Mesen produced no screen dump (exit " + m.Exit + ")");
            var nes = new Nes();
            var cart = Cartridge.Load(nes, rom);
            nes.LoadCartridge(cart);
            nes.PpuOffset = DiffTest.MesenPpuOffset(cart.Region);
            nes.Ppu.PowerOnSecondaryOam = 0;
            nes.Ppu.CaptureIndices = true;
            ushort[]? ours = null;
            int n = 0;
            nes.Ppu.FrameEndHook = () => { if (++n == frames) ours = (ushort[])nes.Ppu.IndexBuffer.Clone(); };
            while (ours == null && n < frames + 2) nes.RunFrame();
            return (ours!, m.DumpScr, cart.Region.ToString(), m.Region);
        }
        finally { try { File.Delete(romFile); } catch { } }
    }
    static int _picId;

    /// <summary>mesenshot &lt;rom&gt; &lt;frames&gt; &lt;out.png&gt; --mesen &lt;Mesen.exe&gt;: ours | MesenCE | difference after N frames (no input),
    /// the evidence for picture tests that have no machine-readable result.</summary>
    public static int MesenShot(string[] a)
    {
        string rom = a[1], outPng = a[3]; int frames = int.Parse(a[2]);
        string? exe = null;
        for (int i = 4; i < a.Length; i++) if (a[i] == "--mesen") exe = a[++i];
        if (exe == null) { Console.WriteLine("mesenshot: --mesen <Mesen.exe> is required"); return 2; }
        DiffTest.EnsureMesenConfig(exe, false);
        string work = Path.Combine(Path.GetTempPath(), "nesms-" + Environment.ProcessId);
        Directory.CreateDirectory(work);
        try
        {
            var (ours, theirs, ourReg, mesReg) = ComparePicture(exe, rom, frames, work);
            if (!ourReg.Equals(mesReg, StringComparison.OrdinalIgnoreCase)) Console.WriteLine($"note: region ours {ourReg}, Mesen {mesReg}");
            DiffTest.SideBySide(ours, theirs, outPng);
            int diff = 0; for (int i = 0; i < ours.Length; i++) if (ours[i] != theirs[i]) diff++;
            Console.WriteLine($"wrote {outPng}: ours | Mesen | difference at frame {frames}; {diff} pixels differ");
            return 0;
        }
        finally { try { Directory.Delete(work, true); } catch { } }
    }

    static string KindText(Kind k) => k switch
    {
        Kind.Blargg => "blargg $6000 protocol / on-screen result code",
        Kind.Screen => "on-screen result (nametable text)",
        Kind.HolyMapperel => "on-screen board report vs. NES 2.0 header",
        Kind.NesTestLog => "CPU trace vs. nestest.log",
        Kind.AccuracyCoin => "per-test result codes in RAM",
        _ => "none (manual)",
    };
}
