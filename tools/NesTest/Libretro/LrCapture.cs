using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using BeamRacer.Libretro.Abi;
using NesCore.Systems;

/// <summary>
/// One side of a comparison, run in its own process (a reference core can crash or keep global state; a process per run keeps
/// that away from the other runs): "lrcompare capture" plays a game for N frames with the scripted input and writes to a folder
///   meta.json   what ran (core, version, timing, sizes, memory layout, options, input mapping, log, errors)
///   ram.bin     system RAM after every frame (fixed record size)
///   video.bin   every frame: int32 deflated length, int32 width, int32 height, deflated RGB24
///   audio.raw   16-bit stereo samples at the core's rate
///   end-*.bin   the last frame's save RAM and video RAM
/// The reference side is any libretro core (<see cref="LrHost"/>); "ours" is the BeamRacer core driven directly (<see cref="LrOurs"/>).
/// </summary>
static class LrCapture
{
    public static int Run(string[] a)
    {
        string side = Arg(a, "--side") ?? "ours", rom = Arg(a, "--rom")!, outDir = Arg(a, "--out")!;
        string? dll = Arg(a, "--core"), sysDir = Arg(a, "--sysdir");
        int frames = int.Parse(Arg(a, "--frames") ?? "1800", System.Globalization.CultureInfo.InvariantCulture);
        string names = Arg(a, "--names") ?? "";
        var opts = new Dictionary<string, string>();
        for (int i = 0; i < a.Length - 1; i++)
            if (a[i] == "--opt" && a[i + 1].Split('=', 2) is [var k, var v]) opts[k] = v;
        LrCompare.NoInput = a.Contains("--idle");
        Directory.CreateDirectory(outDir);
        var meta = new JsonObject { ["side"] = side, ["rom"] = Path.GetFileName(rom), ["frames"] = frames };
        try
        {
            var (entry, data) = LrCompare.Extract(rom);
            if (data == null) throw new InvalidDataException("no game in the zip");
            meta["entry"] = entry;
            if (side == "ref") CaptureRef(dll!, entry, data, NesCore.Systems.RomFiles.IsCdName(rom) ? rom : null, frames, outDir, sysDir ?? Path.Combine(outDir, "system"), names, opts, meta);
            else CaptureOurs(entry, data, frames, outDir, sysDir, opts, NesCore.Systems.RomFiles.IsCdName(rom) ? rom : null, meta);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            meta["error"] = e.GetType().Name + ": " + e.Message;
        }
        File.WriteAllText(Path.Combine(outDir, "meta.json"), meta.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        return meta["error"] == null ? 0 : 1;
    }

    static string? Arg(string[] a, string n) { int i = Array.IndexOf(a, n); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }

    sealed class Writers : IDisposable
    {
        public readonly FileStream Ram, Video, Audio;
        readonly MemoryStream _z = new();
        byte[] _rgb = [];
        public Writers(string dir)
        {
            Ram = File.Create(Path.Combine(dir, "ram.bin"));
            Video = File.Create(Path.Combine(dir, "video.bin"));
            Audio = File.Create(Path.Combine(dir, "audio.raw"));
        }
        public void Frame(uint[] argb, int w, int h)
        {
            if (_rgb.Length < w * h * 3) _rgb = new byte[w * h * 3];
            for (int i = 0, o = 0; i < w * h; i++) { uint c = argb[i]; _rgb[o++] = (byte)(c >> 16); _rgb[o++] = (byte)(c >> 8); _rgb[o++] = (byte)c; }
            _z.SetLength(0);
            using (var z = new ZLibStream(_z, CompressionLevel.Fastest, true)) z.Write(_rgb, 0, w * h * 3);
            Span<byte> hdr = stackalloc byte[12];
            BitConverter.TryWriteBytes(hdr, (int)_z.Length); BitConverter.TryWriteBytes(hdr[4..], w); BitConverter.TryWriteBytes(hdr[8..], h);
            Video.Write(hdr);
            Video.Write(_z.GetBuffer(), 0, (int)_z.Length);
        }
        public void Sound(List<short> s)
        {
            var b = new byte[s.Count * 2];
            for (int i = 0; i < s.Count; i++) BitConverter.TryWriteBytes(b.AsSpan(2 * i), s[i]);
            Audio.Write(b);
        }
        public void Dispose() { Ram.Dispose(); Video.Dispose(); Audio.Dispose(); _z.Dispose(); }
    }

    static void CaptureRef(string dll, string entry, byte[] data, string? disc, int frames, string outDir, string sysDir, string names, Dictionary<string, string> opts, JsonObject meta)
    {
        // VICE takes PAL or NTSC from region words in the file name, over its model option: with an NTSC model asked for, the
        // copy it loads is named without them ("(USA, Europe)" -> "(USA)")
        string staged = opts.Any(kv => kv.Key.StartsWith("vice_", StringComparison.Ordinal) && kv.Value.Contains("NTSC", StringComparison.Ordinal))
            ? NtscName(entry) : entry;
        string content = disc ?? Path.Combine(outDir, "content", staged); // a disc stays beside its track files
        if (disc == null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(content)!);
            File.WriteAllBytes(content, data);
        }
        using var host = new LrHost(dll, sysDir, Path.Combine(outDir, "saves"));
        foreach (var (k, v) in opts) host.OptionOverrides[k] = v;
        meta["core"] = host.Name; meta["version"] = host.Version; meta["dll"] = Path.GetFileName(dll);
        bool ok = host.LoadGame(content, data);
        meta["options"] = new JsonArray([.. host.Options.Select(o => (JsonNode)$"{o.Key} = {(host.OptionOverrides.TryGetValue(o.Key, out var ov) ? ov : o.Values.FirstOrDefault())} ({string.Join('|', o.Values)})")]);
        meta["descriptors"] = new JsonArray([.. host.Descriptors.Where(d => d.Port == 0).Select(d => (JsonNode)$"{d.Device}:{d.Id} {d.Text}")]);
        if (!ok) { meta["error"] = "retro_load_game failed"; meta["log"] = Log(host.Log); return; }
        // our button name per RetroPad id (passed by the parent) -> the reference core's id with that name, by its descriptors
        var remap = Enumerable.Range(0, 16).ToArray();
        var mapping = new JsonArray();
        foreach (var part in names.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2);
            if (kv.Length != 2 || !int.TryParse(kv[0], out int id) || id is < 0 or > 15) continue;
            var hit = host.Descriptors.FirstOrDefault(d => d.Port == 0 && (d.Device & RetroDevice.Mask) == RetroDevice.Joypad && d.Id < 16 && SameButton(d.Text, kv[1]));
            if (hit.Text != null) remap[id] = (int)hit.Id;
            mapping.Add($"{RetroDevice.ButtonNames[id]} ({kv[1]}) -> {RetroDevice.ButtonNames[remap[id]]}{(hit.Text != null ? $" \"{hit.Text}\"" : " (no descriptor; same id)")}");
        }
        meta["inputMap"] = mapping;
        int ramSize = host.MemorySize(RetroMemory.SystemRam);
        var mapped = ramSize == 0 ? host.MemoryMap.Where(d => (d.Flags & RetroMemory.DescSystemRam) != 0 && d.Ptr != 0).ToList() : [];
        if (ramSize == 0) ramSize = (int)Math.Min(mapped.Sum(d => (long)d.Len), 16 << 20);
        meta["ramSize"] = ramSize;
        meta["ramSource"] = host.MemorySize(RetroMemory.SystemRam) > 0 ? "retro_get_memory_data(SYSTEM_RAM)" : mapped.Count > 0 ? "memory map SYSTEM_RAM descriptors" : "none";
        meta["memoryMap"] = new JsonArray([.. host.MemoryMap.Select(d => (JsonNode)FormattableString.Invariant($"flags {d.Flags:X} start {d.Start:X} len {d.Len:X} select {d.Select:X}"))]);
        meta["fps"] = host.Av.Fps; meta["sampleRate"] = host.Av.SampleRate;
        meta["pixelFormat"] = host.PixelFormat.ToString();
        var ram = new byte[ramSize];
        using (var w = new Writers(outDir))
        {
            for (int f = 0; f < frames; f++)
            {
                uint pad = LrCompare.ScriptPad(f), refPad = 0;
                for (int id = 0; id < 16; id++) if ((pad & (1u << id)) != 0) refPad |= 1u << remap[id];
                host.Pads[0] = refPad;
                ApplyKeys(host.Keys, f);
                host.Audio.Clear();
                host.RunFrame();
                if (ramSize > 0)
                {
                    if (mapped.Count == 0) host.MemoryInto(RetroMemory.SystemRam, ram);
                    else unsafe
                    {
                        int o = 0;
                        foreach (var d in mapped)
                        {
                            int n = (int)Math.Min((long)d.Len, ramSize - o);
                            new ReadOnlySpan<byte>((byte*)d.Ptr + (long)d.Offset, n).CopyTo(ram.AsSpan(o));
                            o += n;
                        }
                    }
                    w.Ram.Write(ram);
                }
                w.Frame(host.Frame, Math.Max(1, host.Width), Math.Max(1, host.Height));
                w.Sound(host.Audio);
            }
        }
        meta["width"] = host.Width; meta["height"] = host.Height;
        File.WriteAllBytes(Path.Combine(outDir, "end-save.bin"), host.Memory(RetroMemory.SaveRam));
        File.WriteAllBytes(Path.Combine(outDir, "end-vram.bin"), host.Memory(RetroMemory.VideoRam));
        meta["inputPolls"] = host.InputPolls;
        meta["unhandledEnv"] = string.Join(' ', host.Unhandled.Select(kv => $"{kv.Key & 0xFFFF}{((kv.Key & 0x10000) != 0 ? "x" : "")}"));
        meta["log"] = Log(host.Log);
    }

    /// <summary>The name without PAL region words, and with "(USA)" added where none of USA / Japan / NTSC is left (VICE ran
    /// "Titan (World)" at 50 Hz).</summary>
    static string NtscName(string name)
    {
        string n = System.Text.RegularExpressions.Regex.Replace(name, @", ?(Europe|PAL)|(Europe|PAL), ?|\s?\((Europe|PAL)\)", "");
        if (!System.Text.RegularExpressions.Regex.IsMatch(n, "USA|Japan|NTSC")) n = Path.GetFileNameWithoutExtension(n) + " (USA)" + Path.GetExtension(n);
        return n;
    }

    static JsonArray Log(List<string> log) => new([.. log.Take(40).Select(l => (JsonNode)l)]);

    /// <summary>A computer's keys from the script: Return where the pad script presses Start, Space for Select.</summary>
    static void ApplyKeys(HashSet<int> keys, int f)
    {
        keys.Clear();
        uint pad = LrCompare.ScriptPad(f);
        if ((pad & (1u << (int)RetroDevice.Start)) != 0) keys.Add(13);
        if ((pad & (1u << (int)RetroDevice.Select)) != 0) keys.Add(32);
    }

    /// <summary>A reference core's descriptor names our button (case and "Button" / "(...)" ignored).</summary>
    static bool SameButton(string desc, string ours)
    {
        static string N(string s)
        {
            s = s.ToLowerInvariant();
            int p = s.IndexOf('(', StringComparison.Ordinal);
            if (p > 0) s = s[..p];
            // blueMSX: "1 / Coleco but.1" is the MSX joystick's trigger 1 (A), "Joy Up" its Up
            p = s.IndexOf('/', StringComparison.Ordinal);
            if (p > 0) s = s[..p];
            s = s.Trim();
            if (s.StartsWith("joy ", StringComparison.Ordinal)) s = s[4..];
            s = s switch { "trigger a" => "1", "trigger b" => "2", _ => s };
            // "Console Reset" (ProSystem) is the console's Reset switch
            return s.Replace("button", "", StringComparison.Ordinal).Replace("d-pad", "", StringComparison.Ordinal).Replace("console ", "", StringComparison.Ordinal).Trim();
        }
        // "Left button" (the 7800's left fire button) is a button, not the d-pad's Left
        static bool Direction(string s) => s is "up" or "down" or "left" or "right";
        static bool Button(string s) => s.Contains("button", StringComparison.OrdinalIgnoreCase);
        return ours.Split('|').Any(o => N(desc) == N(o) && !(Direction(N(o)) && Button(o) != Button(desc)));
    }

    static void CaptureOurs(string entry, byte[] data, int frames, string outDir, string? sysDir, Dictionary<string, string> opts, string? disc, JsonObject meta)
    {
        var ours = LrOurs.Load(data, entry, sysDir, opts, disc) ?? throw new NotSupportedException("no BeamRacer core runs " + entry);
        var core = ours.Core;
        meta["core"] = "BeamRacer"; meta["version"] = BeamRacer.Libretro.RetroCore.Version;
        meta["system"] = ConsoleSystems.Name(core.System);
        meta["fps"] = core.FrameRate; meta["sampleRate"] = BeamRacer.Libretro.CoreFactory.SampleRate;
        var spaces = core.Memory.Where(s => s.Kind == MemoryKind.WorkRam).ToList();
        meta["ramLayout"] = new JsonArray([.. spaces.Select(s => (JsonNode)new JsonObject { ["name"] = s.Name, ["size"] = s.Size, ["base"] = s.BaseAddress })]);
        meta["names"] = string.Join(';', Enumerable.Range(0, 16).Where(id => ours.PadMaps.Count > 0 && ours.PadMaps[0].Names[id].Length > 0)
            .Select(id => $"{id}={ours.PadMaps[0].Names[id]}"));
        int ramSize = spaces.Sum(s => s.Size);
        meta["ramSize"] = ramSize;
        var ram = new byte[ramSize];
        using (var w = new Writers(outDir))
        {
            for (int f = 0; f < frames; f++)
            {
                ours.Pads[0] = LrCompare.ScriptPad(f);
                ApplyKeys(ours.Keys, f);
                ours.Audio.Clear();
                ours.RunFrame();
                int o = 0;
                foreach (var s in spaces) o += s.PeekBlock(0, ram.AsSpan(o, s.Size));
                w.Ram.Write(ram);
                w.Frame(ours.Frame, ours.Width, ours.Height);
                w.Sound(ours.Audio);
            }
        }
        meta["width"] = ours.Width; meta["height"] = ours.Height;
        File.WriteAllBytes(Path.Combine(outDir, "end-save.bin"), core.BatteryRam ?? []);
        File.WriteAllBytes(Path.Combine(outDir, "end-vram.bin"), core.Memory.FirstOrDefault(s => s.Kind == MemoryKind.VideoRam)?.Snapshot() ?? []);
    }
}
