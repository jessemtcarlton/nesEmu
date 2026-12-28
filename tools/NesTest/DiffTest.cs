using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using NesCore;

/// <summary>
/// Differential testing against Mesen 2 (the accuracy reference):
///   NesTest diff &lt;dir|rom|@list&gt;... --mesen &lt;Mesen.exe&gt; [--frames N] [--out dir] [--jobs N] [--trace] [--timeout secs] [--press hex@a-b ... | --input file] [--no-oam-corruption] [--rows a-b]
/// Per ROM, Mesen 2 runs headless (<c>Mesen.exe --testrunner script.lua rom</c>) with a generated Lua script that feeds the same
/// scripted pad-1 input and writes, at every endFrame event (scanline 240 dot 0), an FNV-1a hash of CPU RAM ($0000-$07FF) and of
/// the screen as 9-bit PPU color indices (emphasis&lt;&lt;6 | palette value). Mesen is configured (portable settings.json next to the
/// exe, written by this tool) with a 512-entry identity palette so its RGB screen buffer *is* the index buffer, no overscan crop,
/// all-zero power-on RAM, no randomized CPU/PPU alignment or mapper state, plain controllers, no input auto-config.
/// We run the same ROM with the region Mesen chose, capture the same two hashes at the same PPU position (Ppu.FrameEndHook), and
/// report the first diverging frame. For diverging ROMs a second pass dumps RAM + screen at that frame from both emulators:
/// out/&lt;rom&gt;.png (ours | Mesen | diff), out/&lt;rom&gt;.txt (RAM bytes that differ, and with --trace a CPU trace of that frame).
/// Results: out/diff.csv plus a bucketed summary on stdout.
/// </summary>
static class DiffTest
{
    public const uint FnvBasis = 2166136261, FnvPrime = 16777619;

    // ------------------------------------------------------------------ shared: scripted input + our run

    /// <summary>Default scripted pad-1 input: Start taps at 120/300/480, then from frame 600 hold Right with A tapped every 48 frames.</summary>
    public static byte DefaultInput(int f)
    {
        byte b = 0;
        if (f is >= 120 and < 126 or >= 300 and < 306 or >= 480 and < 486) b |= Controller.Start;
        if (f >= 600) { b |= Controller.Right; if (f % 48 < 6) b |= Controller.A; }
        return b;
    }

    /// <summary>Per-frame pad-1 bytes for frames 0..n: the default script, or --press options (InputOpts syntax, pad 1 only) when given.</summary>
    public static byte[] BuildInput(string[] a, int n)
    {
        // --input <file>: one pad-1 byte per frame (gamerig writes input.bin), the last byte repeats past its end
        int fi = Array.IndexOf(a, "--input");
        if (fi >= 0 && fi + 1 < a.Length)
        {
            var bytes = File.ReadAllBytes(a[fi + 1]);
            var fr = new byte[n + 1];
            for (int f = 0; f <= n; f++) fr[f] = bytes.Length == 0 ? (byte)0 : bytes[Math.Min(f, bytes.Length - 1)];
            return fr;
        }
        bool custom = a.Any(x => x == "--press");
        var s = custom ? InputOpts.Parse(a, 1) : null;
        var r = new byte[n + 1];
        for (int f = 0; f <= n; f++) r[f] = custom ? s!.At(f)[0] : DefaultInput(f);
        return r;
    }

    /// <summary>
    /// Mesen 2 starts the CPU master clock at one CPU cycle (12/16 master clocks) and runs 8 reset cycles before the first opcode,
    /// with the PPU at scanline -1 dot 340; we start at master clock 0, run 7 reset cycles, PPU at scanline 0 dot 0. Both report the
    /// same CPU cycle count at the first instruction, but Mesen's PPU is (2 CPU cycles - 1 dot) further along: 5 dots NTSC, 5.4 PAL.
    /// Lowering our PpuOffset (master clocks the PPU lags the CPU; Mesen's own default is also 1) by that amount reproduces Mesen's phase.
    /// </summary>
    public static int MesenPpuOffset(Region r) => r == Region.Pal ? 1 - (2 * 16 - 5) : 1 - (2 * 12 - 4);

    public static uint HashRam(byte[] ram)
    {
        uint h = FnvBasis;
        for (int i = 0; i < ram.Length; i += 4)
            h = (h ^ (uint)(ram[i] | ram[i + 1] << 8 | ram[i + 2] << 16 | ram[i + 3] << 24)) * FnvPrime;
        return h;
    }

    public static uint HashScreen(ushort[] idx)
    {
        uint h = FnvBasis;
        for (int i = _rowFrom * 256; i < (_rowTo + 1) * 256 && i < idx.Length; i++) h = (h ^ (uint)(idx[i] & 0x1FF)) * FnvPrime;
        return h;
    }

    /// <summary>--rows a-b: compare only these picture rows (e.g. 8-231, what a TV shows), so differences hidden in the overscan
    /// don't mask the ones that can be seen.</summary>
    static int _rowFrom, _rowTo = 239;

    public sealed class OurRun
    {
        public uint[] Ram = Array.Empty<uint>(), Scr = Array.Empty<uint>(), Oam = Array.Empty<uint>();
        public byte[]? DumpRam, DumpOam, DumpPal; public ushort[]? DumpScr;
        /// <summary>The layer check's flags when the run asked for it (null otherwise; "" for none).</summary>
        public string? Flags;
        public List<string>? Trace, Regs;
        public int Mapper, SubMapper; public Region Region; public bool Jammed;
        /// <summary>CRC32 of the ROM without its iNES header (<see cref="Cartridge.Crc"/>).</summary>
        public uint Crc;
    }

    /// <summary>--regs: logs CPU writes to the PPU registers, $4014 and the mapper ($4020-$5FFF, $8000-$FFFF) with the PPU position.</summary>
    sealed class RegHook : IBusHooks
    {
        readonly Nes _nes; public bool On; public readonly List<string> Lines = new();
        public RegHook(Nes nes) { _nes = nes; }
        public bool WantsAccess => true;
        public bool[]? ExecMask => null;
        public byte OnAccess(ushort addr, byte value, bool write)
        {
            if (!On || !write || !IsReg(addr)) return value;
            int sl = _nes.Ppu.Scanline; if (sl >= 261) sl = -1;
            Lines.Add($"W {addr:X4}={value:X2} SL:{sl} DOT:{_nes.Ppu.Dot}");
            return value;
        }
        public void OnExec(ushort pc) { }
    }
    public static bool IsReg(int a) => a is >= 0x2000 and < 0x4000 || a == 0x4014 || a is >= 0x4020 and < 0x6000 || a >= 0x8000;

    /// <summary>Runs <paramref name="frames"/> endFrame events (scanline 240 dot 0) and hashes RAM + screen indices at each one.
    /// Input for the frame after endFrame #k is input[k], applied at scanline 241 dot 0 (Mesen's inputPolled event, InputScanline 241).</summary>
    /// <param name="mesenAlign">Shift our PPU so its power-on phase relative to the CPU matches Mesen 2's (see <see cref="MesenPpuOffset"/>).</param>
    public static OurRun RunOurs(string rom, Region? region, byte[] input, int frames, int dumpFrame = -1, bool trace = false, bool mesenAlign = false, ISet<int>? only = null, bool layers = false)
    {
        var nes = new Nes();
        var cart = Cartridge.Load(nes, rom);
        if (region != null) cart.Region = region.Value;
        if (mesenAlign) nes.PpuOffset = MesenPpuOffset(cart.Region);
        if (_noOamCorruption) nes.Ppu.EmulateOamCorruption = false;
        nes.Ppu.PowerOnSecondaryOam = 0; // Mesen's RamPowerOnState = AllZeros also clears secondary OAM (drawn on line 0 since MesenCE 2.2)
        nes.LoadCartridge(cart);
        var r = new OurRun { Ram = new uint[frames + 1], Scr = new uint[frames + 1], Oam = new uint[frames + 1], Mapper = cart.MapperNumber, SubMapper = cart.SubMapper, Region = cart.Region, Crc = cart.Crc };
        nes.Ppu.CaptureIndices = true;
        var lc = layers ? LayerCheck.For(nes) : null;
        int n = 0;
        bool tracing = false;
        RegHook? rh = null;
        if (trace && _regLog) { rh = new RegHook(nes); nes.Hooks = rh; r.Regs = rh.Lines; rh.On = dumpFrame - _traceFrames <= 0; }
        if (trace) r.Trace = new List<string>();
        nes.Ppu.FrameEndHook = () =>
        {
            n++;
            if (n > frames) return;
            if (only != null && !only.Contains(n)) return;
            r.Ram[n] = HashRam(nes.Ram);
            r.Scr[n] = HashScreen(nes.Ppu.IndexBuffer);
            r.Oam[n] = HashRam(nes.Ppu.Oam);
            if (n == dumpFrame) { r.DumpRam = (byte[])nes.Ram.Clone(); r.DumpScr = (ushort[])nes.Ppu.IndexBuffer.Clone(); r.DumpOam = (byte[])nes.Ppu.Oam.Clone(); r.DumpPal = (byte[])nes.Ppu.PaletteRam.Clone(); }
            tracing = trace && n >= dumpFrame - _traceFrames && n < dumpFrame;
            if (rh != null) rh.On = tracing;
        };
        // Mesen applies the pad state for the frame after endFrame #k at scanline 241 dot 0; doing it between instructions
        // instead (after the NMI entry) let a $4016 strobe in the first ~10 dots of vblank latch a different state.
        nes.Pads[0].Buttons = input[0];
        nes.Ppu.InputPollHook = () => nes.Pads[0].Buttons = input[Math.Min(n, input.Length - 1)];
        var c = nes.Cpu;
        while (n < frames)
        {
            lc?.Before();
            long fc = nes.Ppu.FrameCount;
            if (trace)
                while (nes.Ppu.FrameCount == fc)
                {
                    if (tracing) r.Trace!.Add($"{c.PC:X4} A:{c.A:X2} X:{c.X:X2} Y:{c.Y:X2} P:{c.P & 0xCF:X2} SP:{c.SP:X2} CYC:{nes.CycleCount} SL:{nes.Ppu.Scanline} DOT:{nes.Ppu.Dot}  {Disassembler.Disassemble(nes.Peek, c.PC, out _)}");
                    c.Step();
                }
            else
                while (nes.Ppu.FrameCount == fc) c.Step();
            if (c.Jammed) r.Jammed = true;
            lc?.After();
        }
        r.Flags = lc?.FlagText();
        return r;
    }

    // ------------------------------------------------------------------ Mesen side

        /// <summary>Writes (or verifies) the portable settings.json next to Mesen.exe that makes it comparable (see class summary).</summary>
    public static void EnsureMesenConfig(string exe, bool force)
    {
        string path = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(exe))!, "settings.json");
        if (File.Exists(path) && !force)
        {
            var j = JsonNode.Parse(File.ReadAllText(path));
            var pal = j?["Nes"]?["UserPalette"]?.AsArray();
            bool ok = pal != null && pal.Count == 512 && (uint)pal[300]! == 0xFF00012Cu
                && (string?)j!["Nes"]!["RamPowerOnState"] == "AllZeros" && j["Debug"]?["ScriptWindow"]?["AllowIoOsAccess"]?.GetValue<bool>() == true;
            if (!ok) throw new InvalidOperationException($"{path} exists but is not the diff harness config; use a dedicated Mesen folder or pass --force-config to overwrite it");
            return;
        }
        var cfg = new JsonObject
        {
            ["Version"] = "2.1.1",
            ["ConfigUpgrade"] = 5,
            ["Nes"] = new JsonObject
            {
                ["UserPalette"] = new JsonArray(Enumerable.Range(0, 512).Select(i => (JsonNode)JsonValue.Create(0xFF000000u | (uint)i)).ToArray()),
                ["RamPowerOnState"] = "AllZeros",
                ["RandomizeCpuPpuAlignment"] = false,
                ["RandomizeMapperPowerOnState"] = false,
                ["AutoConfigureInput"] = false,
                ["Region"] = "Auto",
                ["Port1"] = new JsonObject { ["Type"] = "NesController" },
                ["Port2"] = new JsonObject { ["Type"] = "NesController" },
                ["ExpPort"] = new JsonObject { ["Type"] = "None" },
                ["NtscOverscan"] = new JsonObject { ["Left"] = 0, ["Right"] = 0, ["Top"] = 0, ["Bottom"] = 0 },
                ["PalOverscan"] = new JsonObject { ["Left"] = 0, ["Right"] = 0, ["Top"] = 0, ["Bottom"] = 0 },
                ["EnableHdPacks"] = false,
            },
            ["Audio"] = new JsonObject { ["EnableAudio"] = false },
            ["Debug"] = new JsonObject { ["ScriptWindow"] = new JsonObject { ["AllowIoOsAccess"] = true } },
        };
        File.WriteAllText(path, cfg.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    static string LuaStr(string s) => "\"" + s.Replace("\\", "/").Replace("\"", "\\\"") + "\"";

    /// <summary>The generated Lua script: per-frame hashes to <paramref name="outFile"/>; at <paramref name="dumpFrame"/> also full RAM + screen
    /// (and with <paramref name="trace"/> the CPU trace of that frame) to <paramref name="dumpFile"/>.</summary>
    static string Script(string outFile, int frames, byte[] input, int dumpFrame, string? dumpFile, bool trace)
    {
        var inp = Convert.ToHexString(input);
        return $$"""
local OUT, FRAMES, INPUT, DUMP, DUMPOUT, TRACE = {{LuaStr(outFile)}}, {{frames}}, "{{inp}}", {{dumpFrame}}, {{(dumpFile == null ? "nil" : LuaStr(dumpFile))}}, {{(trace ? "true" : "false")}}
local REGS = {{(_regLog ? "true" : "false")}}
local f = io.open(OUT, "w")
local n = 0
local rt = emu.memType.nesInternalRam
local df, cbref = nil, nil
local function inp(k) local i = k * 2 + 1; if i + 1 > #INPUT then i = #INPUT - 1 end; return tonumber(INPUT:sub(i, i + 1), 16) end
emu.addEventCallback(function()
  local m = inp(n)
  emu.setInput({a = (m & 1) ~= 0, b = (m & 2) ~= 0, select = (m & 4) ~= 0, start = (m & 8) ~= 0,
    up = (m & 16) ~= 0, down = (m & 32) ~= 0, left = (m & 64) ~= 0, right = (m & 128) ~= 0}, 0)
end, emu.eventType.inputPolled)
local function regcb(addr, value)
  local s = emu.getState()
  df:write(string.format("W %04X=%02X SL:%d DOT:%d\n", addr, value, s["ppu.scanline"], s["ppu.cycle"]))
end
local function tracecb(addr, value)
  local s = emu.getState()
  df:write(string.format("T %04X A:%02X X:%02X Y:%02X P:%02X SP:%02X CYC:%d SL:%d DOT:%d\n", s["cpu.pc"], s["cpu.a"], s["cpu.x"], s["cpu.y"], s["cpu.ps"] & 0xCF, s["cpu.sp"], s["cpu.cycleCount"], s["ppu.scanline"], s["ppu.cycle"]))
end
emu.addEventCallback(function()
  n = n + 1
  if n == 1 then f:write("#region " .. tostring(emu.getState()["region"]) .. "\n") end
  local h = 2166136261
  for a = 0, 2047, 4 do h = ((h ~ emu.read32(a, rt)) * 16777619) & 0xFFFFFFFF end
  local buf = emu.getScreenBuffer()
  local s = 2166136261
  for i = {{_rowFrom * 256 + 1}}, math.min(#buf, {{(_rowTo + 1) * 256}}) do s = ((s ~ (buf[i] & 0x1FF)) * 16777619) & 0xFFFFFFFF end
  local o = 2166136261
  for a = 0, 255, 4 do o = ((o ~ (emu.read(a, emu.memType.nesSpriteRam) | (emu.read(a + 1, emu.memType.nesSpriteRam) << 8) | (emu.read(a + 2, emu.memType.nesSpriteRam) << 16) | (emu.read(a + 3, emu.memType.nesSpriteRam) << 24))) * 16777619) & 0xFFFFFFFF end
  f:write(string.format("%d %08x %08x %08x\n", n, h, s, o))
  if DUMPOUT ~= nil and TRACE and n == DUMP - {{_traceFrames}} then
    df = io.open(DUMPOUT, "w")
    if not REGS then cbref = emu.addMemoryCallback(tracecb, emu.callbackType.exec, 0, 0xFFFF) end
    if REGS then
      emu.addMemoryCallback(regcb, emu.callbackType.write, 0x2000, 0x3FFF)
      emu.addMemoryCallback(regcb, emu.callbackType.write, 0x4014, 0x4014)
      emu.addMemoryCallback(regcb, emu.callbackType.write, 0x4020, 0x5FFF)
      emu.addMemoryCallback(regcb, emu.callbackType.write, 0x8000, 0xFFFF)
    end
  end
  if DUMPOUT ~= nil and n == DUMP then
    if cbref ~= nil then emu.removeMemoryCallback(cbref, emu.callbackType.exec, 0, 0xFFFF) end
    if df == nil then df = io.open(DUMPOUT, "w") end
    local t = {}
    for a = 0, 2047 do t[#t + 1] = string.format("%02X", emu.read(a, rt)) end
    df:write("RAM " .. table.concat(t) .. "\n")
    t = {}
    for a = 0, 255 do t[#t + 1] = string.format("%02X", emu.read(a, emu.memType.nesSpriteRam)) end
    df:write("OAM " .. table.concat(t) .. "\n")
    t = {}
    for a = 0, 31 do t[#t + 1] = string.format("%02X", emu.read(a, emu.memType.nesPaletteRam)) end
    df:write("PAL " .. table.concat(t) .. "\n")
    t = {}
    for i = 1, #buf do t[#t + 1] = string.format("%03X", buf[i] & 0x1FF) end
    df:write("SCR " .. table.concat(t) .. "\n")
    df:close()
  end
  if n >= FRAMES then f:close(); emu.stop(0) end
end, emu.eventType.endFrame)
""";
    }

    public sealed class MesenRun
    {
        public uint[] Ram = Array.Empty<uint>(), Scr = Array.Empty<uint>(), Oam = Array.Empty<uint>();
        public int Frames; public string Region = "?"; public string Mapper = "?"; public int Exit; public string Log = "";
        public byte[]? DumpRam, DumpOam, DumpPal; public ushort[]? DumpScr; public List<string>? Trace;
    }

    /// <summary>Picks the ROM entry the same way Cartridge.ExtractZip does (first .nes/.fds/.unf/.unif, else the largest file).</summary>
    public static (byte[] data, string name, bool hasPatch) ReadRomBytes(string path)
    {
        var data = File.ReadAllBytes(path);
        if (!(data.Length >= 4 && data[0] == 'P' && data[1] == 'K')) return (data, Path.GetFileName(path), false);
        using var za = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read);
        ZipArchiveEntry? best = null; bool patch = false;
        foreach (var e in za.Entries)
        {
            var x = Path.GetExtension(e.Name).ToLowerInvariant();
            if (x is ".ips" or ".ups" or ".bps") { patch = true; continue; }
            if (e.Length > 0 && best == null && x is ".nes" or ".fds" or ".unf" or ".unif") best = e;
        }
        best ??= za.Entries.Where(e => e.Length > 0).OrderByDescending(e => e.Length).FirstOrDefault();
        if (best == null) throw new InvalidDataException("empty zip");
        using var s = best.Open(); var ms = new MemoryStream(); s.CopyTo(ms);
        return (ms.ToArray(), best.Name, patch);
    }

    /// <summary>Runs Mesen on <paramref name="romFile"/> (an extracted, uniquely named ROM in the work dir: Mesen's test runner does not
    /// open zips, and the unique name keeps a battery save written by one run from being loaded by the next).</summary>
    public static MesenRun RunMesen(string exe, string romFile, string work, string tag, byte[] input, int frames, int timeout, int dumpFrame = -1, bool trace = false)
    {
        string outFile = Path.Combine(work, tag + ".hashes"), lua = Path.Combine(work, tag + ".lua");
        string? dumpFile = dumpFrame > 0 ? Path.Combine(work, tag + ".dump") : null;
        File.WriteAllText(lua, Script(outFile, frames, input, dumpFrame, dumpFile, trace));
        // Mesen (portable) keeps battery saves in Saves/<rom name>.sav next to the exe; the ROM names are reused by later runs (and by
        // concurrent diff processes), so a stale save from another game would be loaded. Start every run with none and leave none behind.
        string sav = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(exe))!, "Saves", Path.GetFileNameWithoutExtension(romFile) + ".sav");
        TryDelete(sav);
        var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var x in new[] { "--testrunner", lua, romFile, "--timeout=" + timeout, "--enablestdout" }) psi.ArgumentList.Add(x);
        var r = new MesenRun();
        using (var p = Process.Start(psi)!)
        {
            var so = p.StandardOutput.ReadToEndAsync(); var se = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit((timeout + 30) * 1000)) { try { p.Kill(true); } catch { } r.Exit = -999; }
            else r.Exit = p.ExitCode;
            r.Log = so.Result + se.Result;
        }
        foreach (var l in r.Log.Replace("\r", "").Split('\n'))
        {
            int i = l.IndexOf("Mapper:", StringComparison.Ordinal);
            if (i >= 0 && (l.StartsWith("[iNes]") || l.StartsWith("[DB]") || l.StartsWith("[NES2"))) r.Mapper = string.Join('.', l[(i + 7)..].Replace("Sub:", "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
            else if (l.StartsWith("[UNIF]") && l.Contains("Board")) r.Mapper = "unif:" + l[(l.IndexOf(':') + 1)..].Trim();
        }
        r.Ram = new uint[frames + 1]; r.Scr = new uint[frames + 1]; r.Oam = new uint[frames + 1];
        if (File.Exists(outFile))
            foreach (var l in File.ReadLines(outFile))
            {
                if (l.StartsWith("#region ")) { r.Region = l[8..].Trim(); continue; }
                var q = l.Split(' ');
                if (q.Length < 3 || !int.TryParse(q[0], out int k) || k > frames) continue;
                r.Ram[k] = Convert.ToUInt32(q[1], 16); r.Scr[k] = Convert.ToUInt32(q[2], 16); r.Frames = Math.Max(r.Frames, k);
                if (q.Length > 3) r.Oam[k] = Convert.ToUInt32(q[3], 16);
            }
        if (dumpFile != null && File.Exists(dumpFile))
        {
            foreach (var l in File.ReadLines(dumpFile))
            {
                if (l.StartsWith("RAM ")) r.DumpRam = Convert.FromHexString(l[4..]);
                else if (l.StartsWith("OAM ")) r.DumpOam = Convert.FromHexString(l[4..]);
                else if (l.StartsWith("PAL ")) r.DumpPal = Convert.FromHexString(l[4..]);
                else if (l.StartsWith("SCR ")) { var s = l[4..]; r.DumpScr = new ushort[s.Length / 3]; for (int i = 0; i < r.DumpScr.Length; i++) r.DumpScr[i] = Convert.ToUInt16(s.Substring(i * 3, 3), 16); }
                else if (l.StartsWith("T ")) (r.Trace ??= new()).Add(l[2..]);
                else if (l.StartsWith("W ")) (r.Trace ??= new()).Add(l);
            }
        }
        TryDelete(sav);
        if (!_keepFiles) { TryDelete(outFile); TryDelete(lua); if (dumpFile != null) TryDelete(dumpFile); }
        return r;
    }

    static bool _keepFiles;
    /// <summary>--regs: instead of the CPU trace, log register writes (PPU, $4014, mapper) with the PPU position in the traced frames.</summary>
    static bool _regLog, _atOam;
    /// <summary>--trace covers this many frames before the first diverging endFrame (--trace-frames N).</summary>
    static int _traceFrames = 1;
    /// <summary>--ram-only: ignore screen hashes (find and dump the first CPU RAM divergence).</summary>
    static bool _ramOnly;
    /// <summary>First endFrame compared (default 2: on frame 1 our first ~25 pixels of scanline 0 are never written, a power-on artifact).</summary>
    static int _compareFrom = 2;
    /// <summary>--no-oam-corruption: ours without OAM row corruption, as Mesen runs by default (and as the apps' setting defaults).</summary>
    static bool _noOamCorruption;
    /// <summary>Primary comparison uses Mesen's power-on CPU/PPU phase (--align mesen, default) or ours (--align native).</summary>
    static bool _alignMesen = true;
    static void TryDelete(string f) { try { File.Delete(f); } catch { } }

    // ------------------------------------------------------------------ the diff command

    internal sealed record Row(string Rom, string Status, string Mapper, string MesenMapper, string Region, string OurRegion,
        int FirstRam, int FirstScr, int RamBytes, int Pixels, int Frames, double Secs, string Detail, int OtherFirst = -1)
    {
        public int First => FirstRam < 0 ? FirstScr : FirstScr < 0 ? FirstRam : Math.Min(FirstRam, FirstScr);
        public string Kind => FirstRam < 0 && FirstScr < 0 ? "" : FirstRam == FirstScr ? "both" : FirstScr < 0 || (FirstRam >= 0 && FirstRam < FirstScr) ? "ram" : "screen";
    }

    public static int Run(string[] a)
    {
        string? mesen = null; int frames = 3000, jobs = Math.Max(1, Environment.ProcessorCount - 2), timeout = 600;
        string outDir = "diffout"; bool trace = false, force = false;
        string? work = null;
        var inputs = new List<string>();
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--mesen": mesen = a[++i]; break;
                case "--frames": frames = int.Parse(a[++i]); break;
                case "--out": outDir = a[++i]; break;
                case "--work": work = a[++i]; break;
                case "--jobs": jobs = int.Parse(a[++i]); break;
                case "--timeout": timeout = int.Parse(a[++i]); break;
                case "--trace": trace = true; break;
                case "--trace-frames": trace = true; _traceFrames = int.Parse(a[++i]); break;
                case "--keep": _keepFiles = true; break;
                case "--regs": trace = true; _regLog = true; break;
                case "--at-oam": _atOam = true; break;
                case "--ram-only": _ramOnly = true; break;
                case "--from": _compareFrom = int.Parse(a[++i]); break;
                case "--align": _alignMesen = a[++i] != "native"; break;
                case "--force-config": force = true; break;
                case "--press": i++; break;
                case "--input": i++; break;
                case "--no-oam-corruption": _noOamCorruption = true; break;
                case "--rows": { var r = a[++i].Split('-'); _rowFrom = Math.Clamp(int.Parse(r[0]), 0, 239); _rowTo = Math.Clamp(int.Parse(r[1]), _rowFrom, 239); break; }
                default:
                    if (a[i].StartsWith('@')) inputs.AddRange(File.ReadAllLines(a[i][1..]).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')));
                    else inputs.Add(a[i]);
                    break;
            }
        }
        if (mesen == null || !File.Exists(mesen)) { Console.WriteLine("diff: --mesen <path to Mesen.exe> is required"); return 2; }
        EnsureMesenConfig(mesen, force);
        var roms = new List<string>();
        foreach (var p in inputs)
        {
            if (File.Exists(p)) { roms.Add(p); continue; }
            foreach (var f in Directory.EnumerateFiles(p, "*", SearchOption.TopDirectoryOnly))
                if (Path.GetExtension(f).ToLowerInvariant() is ".nes" or ".zip" or ".fds" or ".unf") roms.Add(f);
        }
        roms.Sort(StringComparer.OrdinalIgnoreCase);
        Directory.CreateDirectory(outDir);
        work ??= Path.Combine(Path.GetTempPath(), "nesdiff-" + Environment.ProcessId);
        Directory.CreateDirectory(work);
        var input = BuildInput(a, frames + 2);
        Console.WriteLine($"diff: {roms.Count} ROMs, {frames} frames, {jobs} jobs, work {work}");

        var rows = new ConcurrentBag<Row>();
        int done = 0, idx = 0;
        Limits.ForEach(roms, jobs, rom =>
        {
            int id = Interlocked.Increment(ref idx);
            Row row;
            try { row = DiffOne(rom, id, mesen, work, input, frames, timeout, outDir, trace); }
            catch (Exception ex) { row = new Row(rom, "error", "?", "?", "?", "?", -1, -1, 0, 0, 0, 0, ex.GetType().Name + ": " + ex.Message); }
            rows.Add(row);
            int n = Interlocked.Increment(ref done);
            lock (rows) Console.WriteLine($"[{n}/{roms.Count}] {row.Status,-17} m{row.Mapper,-6} {row.Region,-5} first={row.First,5} {row.Kind,-6} {Path.GetFileName(rom)} {row.Detail}");
        });
        try { Directory.Delete(work, true); } catch { }

        var list = rows.OrderBy(r => r.Rom, StringComparer.OrdinalIgnoreCase).ToList();
        var sb = new StringBuilder($"rom,status,mapper,mesen_mapper,region,our_region,first_diff,kind,first_ram,first_screen,ram_bytes,pixels,frames,secs,{(_alignMesen ? "native" : "mesen")}_align_first_diff,detail\n");
        foreach (var r in list)
            sb.Append($"\"{Path.GetFileName(r.Rom)}\",{r.Status},{r.Mapper},{r.MesenMapper},{r.Region},{r.OurRegion},{r.First},{r.Kind},{r.FirstRam},{r.FirstScr},{r.RamBytes},{r.Pixels},{r.Frames},{r.Secs:F1},{r.OtherFirst},\"{r.Detail.Replace('"', '\'')}\"\n");
        File.WriteAllText(Path.Combine(outDir, "diff.csv"), sb.ToString());
        Summary(list, frames);
        return 0;
    }

    static void Summary(List<Row> list, int frames)
    {
        Console.WriteLine();
        foreach (var g in list.GroupBy(r => r.Status).OrderBy(g => g.Key)) Console.WriteLine($"{g.Key,-18} {g.Count()}");
        var div = list.Where(r => r.Status == "diverged").ToList();
        if (div.Count == 0) return;
        Console.WriteLine("\ndiverged by mapper (count, median first frame):");
        foreach (var g in div.GroupBy(r => r.Mapper).OrderByDescending(g => g.Count()))
            Console.WriteLine($"  m{g.Key,-6} {g.Count(),4}  {g.Select(r => r.First).OrderBy(x => x).ElementAt(g.Count() / 2),5}   / {list.Count(r => r.Mapper == g.Key && r.Status is "identical" or "diverged")} compared");
        Console.WriteLine("diverged by first-diff frame:");
        foreach (var (lo, hi) in new[] { (1, 1), (2, 10), (11, 60), (61, 300), (301, 1000), (1001, frames) })
            Console.WriteLine($"  {lo,4}-{hi,-5} {div.Count(r => r.First >= lo && r.First <= hi)}");
        Console.WriteLine("diverged by kind: " + string.Join(", ", div.GroupBy(r => r.Kind).Select(g => $"{g.Key} {g.Count()}")));
        Console.WriteLine("diverged by region: " + string.Join(", ", div.GroupBy(r => r.Region).Select(g => $"{g.Key} {g.Count()}")));
    }

    internal static Row DiffOne(string rom, int id, string mesen, string work, byte[] input, int frames, int timeout, string outDir, bool trace)
    {
        var sw = Stopwatch.StartNew();
        string name = Path.GetFileName(rom);
        // our side first: unsupported mapper / load failure = skip
        int mapper = -1, sub = 0; Region ourRegion;
        try { var probe = new Nes(); var c = Cartridge.Load(probe, rom); mapper = c.MapperNumber; sub = c.SubMapper; ourRegion = c.Region; if (c.IsFds) return Skip("skip-fds"); }
        catch (NotSupportedException ex) { return Skip("skip-ours", ex.Message); }
        catch (Exception ex) { return Skip("skip-ours", ex.GetType().Name + ": " + ex.Message); }
        string m = sub != 0 ? $"{mapper}.{sub}" : mapper.ToString();
        var (data, entry, patched) = ReadRomBytes(rom);
        if (patched) return Skip("skip-patched");
        string ext = Path.GetExtension(entry).ToLowerInvariant();
        if (ext is not (".nes" or ".unf" or ".unif")) ext = ".nes";
        string romFile = Path.Combine(work, $"p{Environment.ProcessId}r{id}a{ext}");
        File.WriteAllBytes(romFile, data);
        var me = RunMesen(mesen, romFile, work, $"p{Environment.ProcessId}r{id}a", input, frames, timeout);
        TryDelete(romFile);
        if (me.Frames == 0)
            return Skip(me.Exit == -999 ? "skip-mesen-timeout" : "skip-mesen", $"exit {me.Exit} " + me.Log.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0));
        if (me.Region == "Dendy") return Skip("skip-dendy");
        Region reg = me.Region == "Pal" ? Region.Pal : Region.Ntsc;
        int n = Math.Min(frames, me.Frames);
        var ours1 = RunOurs(rom, reg, input, frames, mesenAlign: _alignMesen);
        var (fr, fs) = FirstDiff(ours1, me, n);
        int fo = -1;
        for (int k = _compareFrom; k <= n; k++) if (ours1.Oam[k] != me.Oam[k]) { fo = k; break; }
        var (or, os) = FirstDiff(RunOurs(rom, reg, input, frames, mesenAlign: !_alignMesen), me, n);
        int other = or < 0 ? os : os < 0 ? or : Math.Min(or, os);
        string detail = me.Frames < frames ? $"mesen stopped at frame {me.Frames}" : "";
        if (ourRegion != reg) detail += $" region: ours {ourRegion} / Mesen {me.Region}";
        if (fr < 0 && fs < 0)
            return new Row(rom, "identical", m, me.Mapper, me.Region, ourRegion.ToString(), -1, -1, 0, 0, n, sw.Elapsed.TotalSeconds, detail.Trim(), other);

        // pass 2: dump RAM + screen at the first diverging frame from both
        int F = fr < 0 ? fs : fs < 0 ? fr : Math.Min(fr, fs);
        if (_atOam && fo > 0) F = fo; // --at-oam: dump/trace the frame where OAM first differs instead
        File.WriteAllBytes(romFile = Path.Combine(work, $"p{Environment.ProcessId}r{id}b{ext}"), data);
        var md = RunMesen(mesen, romFile, work, $"p{Environment.ProcessId}r{id}b", input, F, timeout, F, trace);
        TryDelete(romFile);
        var od = RunOurs(rom, reg, input, F, F, trace, _alignMesen);
        int ramBytes = 0, pixels = 0;
        string stem = Sanitize(Path.GetFileNameWithoutExtension(rom));
        var rep = new StringBuilder($"{name}: mapper {m} (Mesen {me.Mapper}), region {me.Region}, first RAM diff frame {fr}, first screen diff frame {fs}, first OAM diff frame {fo}\n");
        if (md.DumpRam != null && od.DumpRam != null)
        {
            rep.Append($"RAM at frame {F} (addr: ours mesen):\n");
            for (int i = 0; i < 0x800; i++)
                if (md.DumpRam[i] != od.DumpRam[i]) { if (ramBytes++ < 64) rep.Append($"  ${i:X4}: {od.DumpRam[i]:X2} {md.DumpRam[i]:X2}\n"); }
            rep.Append($"  {ramBytes} bytes differ\n");
        }
        foreach (var (nm, o, mm) in new[] { ("OAM", od.DumpOam, md.DumpOam), ("palette", od.DumpPal, md.DumpPal) })
            if (o != null && mm != null && o.Length == mm.Length && Enumerable.Range(0, o.Length).Any(i => o[i] != mm[i] && !(nm == "palette" && (i & 0x13) == 0x10)))
            {
                rep.Append($"{nm} differs (addr: ours mesen):");
                for (int i = 0, k = 0; i < o.Length && k < 32; i++) if (o[i] != mm[i] && !(nm == "palette" && (i & 0x13) == 0x10)) { k++; rep.Append($" {i:X2}:{o[i]:X2}/{mm[i]:X2}"); }
                rep.Append('\n');
            }
        if (md.DumpScr != null && od.DumpScr != null && md.DumpScr.Length == od.DumpScr.Length)
        {
            int minY = 999, maxY = -1;
            for (int i = 0; i < od.DumpScr.Length; i++) if (od.DumpScr[i] != md.DumpScr[i]) { pixels++; minY = Math.Min(minY, i / 256); maxY = Math.Max(maxY, i / 256); }
            rep.Append($"screen at frame {F}: {pixels} pixels differ" + (pixels > 0 ? $" (rows {minY}-{maxY})" : "") + "\n");
            for (int i = 0, k = 0; i < od.DumpScr.Length && k < 24; i++)
                if (od.DumpScr[i] != md.DumpScr[i]) { k++; rep.Append($"  ({i % 256,3},{i / 256,3}) ours {od.DumpScr[i]:X3} mesen {md.DumpScr[i]:X3}\n"); }
            SideBySide(od.DumpScr, md.DumpScr, Path.Combine(outDir, stem + ".png"));
        }
        if (_regLog && od.Regs != null && md.Trace != null) od.Trace = od.Regs;
        if (od.Trace != null && md.Trace != null)
        {
            rep.Append(CompareTraces(od.Trace, md.Trace));
            // NESDIFF_TRACE_DIR: also keep both full traces (<stem>.ours.trace / <stem>.mesen.trace) for offline comparison
            var td = Environment.GetEnvironmentVariable("NESDIFF_TRACE_DIR");
            if (!string.IsNullOrEmpty(td))
            {
                Directory.CreateDirectory(td);
                File.WriteAllLines(Path.Combine(td, stem + ".ours.trace"), od.Trace);
                File.WriteAllLines(Path.Combine(td, stem + ".mesen.trace"), md.Trace);
            }
        }
        rep.Append(DiffRanges(ours1, me, n));
        File.WriteAllText(Path.Combine(outDir, stem + ".txt"), rep.ToString());
        return new Row(rom, "diverged", m, me.Mapper, me.Region, ourRegion.ToString(), fr, fs, ramBytes, pixels, n, sw.Elapsed.TotalSeconds, detail.Trim(), other);

        Row Skip(string st, string d = "") => new Row(rom, st, mapper < 0 ? "?" : (sub != 0 ? $"{mapper}.{sub}" : mapper.ToString()), "?", "?", "?", -1, -1, 0, 0, 0, sw.Elapsed.TotalSeconds, d);
    }

    /// <summary>Every run of frames whose screen hash differs (the first diff alone hides whether a game differs once or keeps
    /// differing, e.g. a long run with a game rig): "screen differs on N frames: a-b c ...", at most 200 runs listed.</summary>
    static string DiffRanges(OurRun ours, MesenRun me, int n)
    {
        var sb = new StringBuilder();
        int count = 0, runs = 0, startRun = -1;
        for (int k = _compareFrom; k <= n + 1; k++)
        {
            bool d = k <= n && ours.Scr[k] != me.Scr[k];
            if (d) { count++; if (startRun < 0) startRun = k; }
            else if (startRun >= 0)
            {
                if (runs++ < 200) sb.Append(startRun == k - 1 ? $" {startRun}" : $" {startRun}-{k - 1}");
                startRun = -1;
            }
        }
        return $"screen differs on {count} frames in {runs} runs:{sb}{(runs > 200 ? " ..." : "")}\n";
    }

    static (int ram, int scr) FirstDiff(OurRun ours, MesenRun me, int n)
    {
        int fr = -1, fs = -1;
        for (int k = _compareFrom; k <= n && (fr < 0 || fs < 0); k++)
        {
            if (fr < 0 && ours.Ram[k] != me.Ram[k]) fr = k;
            if (fs < 0 && !_ramOnly && ours.Scr[k] != me.Scr[k]) fs = k;
        }
        return (fr, fs);
    }

    /// <summary>First instruction where the two traces of the diverging frame disagree (registers), with context.</summary>
    public static string CompareTraces(List<string> ours, List<string> mesen)
    {
        static string Regs(string l) { int i = l.IndexOf(" CYC:"); return i < 0 ? l : l[..i]; }
        // registers + CPU cycle + PPU position (our line also carries the disassembly after two spaces)
        // (Mesen numbers the pre-render line -1, we use 261/311: compare it as -1)
        static string Full(string l) { int i = l.IndexOf("  "); l = i < 0 ? l : l[..i]; return l.Replace("SL:261 ", "SL:-1 ").Replace("SL:311 ", "SL:-1 "); }
        var sb = new StringBuilder($"trace of the {_traceFrames} frame(s) before the diverging endFrame: ours {ours.Count} instructions, Mesen {mesen.Count}\n");
        int n = Math.Min(ours.Count, mesen.Count), k = 0, kc = 0;
        while (k < n && Regs(ours[k]) == Regs(mesen[k])) k++;
        while (kc < n && Full(ours[kc]) == Full(mesen[kc])) kc++;
        if (kc == n && ours.Count == mesen.Count) { sb.Append("  traces identical (registers, cycles, PPU position)\n"); return sb.ToString(); }
        if (kc < k) { sb.Append($"  first timing mismatch (cycle count / PPU position) at instruction {kc}, first register mismatch at {k}\n"); k = kc; }
        else sb.Append($"  first register mismatch at instruction {k}\n");
        int ctx = int.TryParse(Environment.GetEnvironmentVariable("NESDIFF_TRACE_CONTEXT"), out int c) ? c : 12;
        for (int i = Math.Max(0, k - ctx); i < Math.Min(n, k + 4); i++)
            sb.Append($"  {(i == k ? ">" : " ")} ours  {ours[i]}\n  {(i == k ? ">" : " ")} mesen {mesen[i]}\n");
        return sb.ToString();
    }

    static string Sanitize(string s) { foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_'); return s; }

    /// <summary>768x240 PNG: ours | Mesen | difference (red where the color index differs, ours dimmed elsewhere).</summary>
    public static void SideBySide(ushort[] ours, ushort[] mesen, string path)
    {
        var img = new uint[768 * 240];
        for (int y = 0; y < 240; y++)
            for (int x = 0; x < 256; x++)
            {
                int i = y * 256 + x;
                uint a = Palettes.ActiveTable[ours[i] & 0x1FF], b = Palettes.ActiveTable[mesen[i] & 0x1FF];
                img[y * 768 + x] = a; img[y * 768 + 256 + x] = b;
                img[y * 768 + 512 + x] = ours[i] != mesen[i] ? 0xFFFF0000 : 0xFF000000 | ((a >> 2) & 0x3F3F3F);
            }
        CompatTest.Png.Save(img, path, 768, 240);
    }
}
