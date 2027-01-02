using System.Runtime.InteropServices;
using BeamRacer.Libretro;
using BeamRacer.Libretro.Abi;
using NesCore.Systems;

/// <summary>
/// lrtest [--dll &lt;dir&gt;] [--frames N] [--sets &lt;ROM-set root&gt;] [--only fam,fam]: the libretro binding, host and exported cores.
///   1. The C structs have the sizes and offsets of libretro.h on x64; the key table round-trips.
///   2. Memory mirrors hand frontend writes to the core and pull the core's memory back.
///   3. Per core family, one game (the Atari fixtures of tools/NesTest/fixtures/atari, else the first loadable game of the
///      family's set under --sets, default X:\Emulators\Roms): loaded through the libretro API (BeamRacer's exports in-process,
///      or with --dll the published beamracer_&lt;family&gt;_libretro.dll) and directly (<see cref="LrOurs"/>), the same scripted
///      input; every frame's picture, the sound and system RAM must be identical. Then states: retro_serialize_size is the same
///      before and after running, a state saved, 60 frames run, loaded and run again gives the same frames; a hand-made bad state
///      is refused.
/// One libretro host per process, so the families run one after another.
/// </summary>
static class LrTest
{
    static int _fail;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) _fail++; }

    /// <summary>Default game sets per family: folder names under the sets root (the first entry that loads is used).</summary>
    internal static readonly Dictionary<string, string[]> SetFolders = new()
    {
        ["nes"] = ["Nintendo - Nintendo Entertainment System (Headered)"],
        ["gb"] = ["Nintendo - Game Boy", "Nintendo - Game Boy Color"],
        ["snes"] = ["Nintendo - Super Nintendo Entertainment System"],
        ["gba"] = ["Nintendo - Game Boy Advance"],
        ["sms"] = ["Sega - Master System - Mark III", "Sega - Game Gear", "Sega - SG-1000"],
        ["md"] = ["Sega - Mega Drive - Genesis", "Sega - 32X"],
        ["pce"] = ["NEC - PC Engine - TurboGrafx-16", "NEC - PC Engine SuperGrafx"],
        ["vb"] = ["Nintendo - Virtual Boy"],
        ["pm"] = ["Nintendo - Pokemon Mini"],
        ["gw"] = ["Nintendo - Game & Watch"],
        ["cbm"] = [@"X:\Emulators\Roms\Commodore - Commodore 64", @"X:\Emulators\Roms\Commodore - VIC-20"],
        ["msx"] = [@"F:\beamracer_tmp\lrsets\Microsoft - MSX", @"F:\beamracer_tmp\lrsets\Microsoft - MSX2"],
        ["atari"] = [],
    };

    /// <summary>Disc images (cue sheets) a family is tested with, outside the ROM sets: discs made for testing on this machine.</summary>
    internal static readonly Dictionary<string, string[]> DiscFiles = new()
    {
        ["md"] = [@"F:\beamracer_tmp\lrdiscs\Time Gal\Time Gal.cue"],
    };

    public static int Run(string[] a)
    {
        string? dllDir = Arg(a, "--dll");
        string sets = Arg(a, "--sets") ?? @"X:\Emulators\Roms";
        int frames = int.Parse(Arg(a, "--frames") ?? "240", System.Globalization.CultureInfo.InvariantCulture);
        var only = Arg(a, "--only")?.Split(',');
        CoreFactory.RegisterPlugins();
        Abi();
        Mirrors();
        string tmp = Path.Combine(Path.GetTempPath(), "beamracer-lrtest-" + Environment.ProcessId);
        try
        {
            foreach (var fam in CoreFamily.All)
            {
                if (only != null && !only.Contains(fam.Id)) continue;
                foreach (var (name, data, disc) in Games(fam, sets))
                {
                    string? dll = dllDir == null ? null : Path.Combine(dllDir, $"beamracer_{fam.Id}_libretro.dll");
                    if (dll != null && !File.Exists(dll)) { Console.WriteLine($"SKIP  {fam.Id}: {dll} not built"); break; }
                    Identity(fam, name, data, disc, dll, frames, tmp);
                }
            }
        }
        finally
        {
            try { Directory.Delete(tmp, true); } catch (IOException) { } // best-effort cleanup of the temp system dir
        }
        Console.WriteLine(_fail == 0 ? "lrtest: all passed" : $"lrtest: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    static string? Arg(string[] a, string n) { int i = Array.IndexOf(a, n); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }

    /// <summary>The games a family is tested with: fixtures for the Atari systems, else the first loadable game of each set.</summary>
    static IEnumerable<(string Name, byte[] Data, string? Disc)> Games(CoreFamily fam, string sets)
    {
        foreach (var cue in DiscFiles.GetValueOrDefault(fam.Id, []))
        {
            if (!File.Exists(cue)) { Console.WriteLine($"SKIP  {fam.Id}: no disc at {cue}"); continue; }
            yield return (Path.GetFileName(cue), File.ReadAllBytes(cue), cue);
        }
        if (fam.Id == "atari")
        {
            foreach (var f in new[] { "bars2600.a26", "box7800.a78", "box5200.a52", "box_lynx.lnx" })
                yield return (f, File.ReadAllBytes(Path.Combine("tools", "NesTest", "fixtures", "atari", f)), null);
            yield break;
        }
        if (!SetFolders.TryGetValue(fam.Id, out var folders)) { Console.WriteLine($"SKIP  {fam.Id}: no test set for this family (SetFolders)"); yield break; }
        foreach (var folder in folders)
        {
            string dir = Path.Combine(sets, folder);
            if (!Directory.Exists(dir)) { Console.WriteLine($"SKIP  {fam.Id}: no set at {dir}"); continue; }
            foreach (var f in Directory.EnumerateFiles(dir, "*.zip").Order(StringComparer.OrdinalIgnoreCase).Take(12))
            {
                if (Path.GetFileName(f).StartsWith('[')) continue; // [BIOS] entries
                var (entry, bytes) = LrCompare.Extract(f);
                if (bytes == null) continue;
                try { if (LrOurs.Load(bytes, entry, null) == null) continue; }
                catch (Exception e) when (e is InvalidDataException or NotSupportedException) { continue; }
                yield return (entry, bytes, null);
                break;
            }
        }
    }

    static unsafe void Abi()
    {
        Check(sizeof(RetroSystemInfo) == 32 && sizeof(RetroGameInfo) == 32 && sizeof(RetroGameGeometry) == 20 && sizeof(RetroSystemAvInfo) == 40
            && sizeof(RetroVariable) == 16 && sizeof(RetroInputDescriptor) == 24 && sizeof(RetroMemoryDescriptor) == 64 && sizeof(RetroMemoryMap) == 16,
            "abi: struct sizes as libretro.h on x64 (system info 32, game info 32, geometry 20, av info 40, variable 16, descriptor 24, memory descriptor 64, map 16)");
        Check(Marshal.OffsetOf<RetroSystemAvInfo>(nameof(RetroSystemAvInfo.Fps)) == 24 && Marshal.OffsetOf<RetroSystemAvInfo>(nameof(RetroSystemAvInfo.SampleRate)) == 32
            && Marshal.OffsetOf<RetroMemoryDescriptor>(nameof(RetroMemoryDescriptor.Len)) == 48 && Marshal.OffsetOf<RetroSystemInfo>(nameof(RetroSystemInfo.NeedFullpath)) == 24,
            "abi: field offsets (av timing at 24 / 32, descriptor len at 48, need_fullpath at 24)");
        bool keys = true;
        for (int hid = 4; hid <= 0x1D; hid++) keys &= RetroKeys.ToHid(RetroKeys.ToRetro(hid)) == hid && RetroKeys.ToRetro(hid) == 'a' + hid - 4;
        keys &= RetroKeys.ToRetro(HidKeys.Enter) == 13 && RetroKeys.ToRetro(HidKeys.Space) == 32 && RetroKeys.ToRetro(HidKeys.F1) == 282 && RetroKeys.ToRetro(HidKeys.LeftShift) == 304;
        Check(keys, "abi: RETROK_* <-> HID usage for letters, Return, Space, F1, left Shift");
    }

    static unsafe void Mirrors()
    {
        var ram = new byte[64];
        ram[5] = 7;
        using var m = new MemoryMirror("t", ram.Length, d => ram.AsSpan().CopyTo(d), (o, s) => s.CopyTo(ram.AsSpan(o)));
        m.Pull();
        var p = (byte*)m.Pointer;
        bool pulled = p[5] == 7;
        bool none = !m.Push();
        p[10] = 0x42; p[11] = 0x43; p[40] = 1;
        bool pushed = m.Push() && ram[10] == 0x42 && ram[11] == 0x43 && ram[40] == 1 && ram[5] == 7;
        ram[20] = 9; m.Pull();
        Check(pulled && none && pushed && p[20] == 9 && !m.Push(), "mirror: core memory pulled in, frontend writes pushed back (a cheat or loaded .srm), nothing pushed when unchanged");
    }

    static void Identity(CoreFamily fam, string name, byte[] data, string? disc, string? dll, int frames, string tmp)
    {
        string label = $"{fam.Id} ({(dll == null ? "in-process exports" : Path.GetFileName(dll))}) {name}";
        var ours = LrOurs.Load(data, name, null, path: disc);
        if (ours == null) { Check(false, label + ": loads directly"); return; }
        using var host = new LrHost(dll, Path.Combine(tmp, "system"), Path.Combine(tmp, "saves"));
        string path = disc ?? Path.Combine(tmp, "content", name); // a disc stays beside its track files
        if (disc == null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, data);
        }
        if (!host.LoadGame(path, data)) { Check(false, label + ": retro_load_game"); return; }
        Check(host.PixelFormat == RetroPixelFormat.Xrgb8888 && host.Name.StartsWith("BeamRacer", StringComparison.Ordinal) && host.Extensions.Length > 0
            && host.Descriptors.Count > 0 && Math.Abs(host.Av.Fps - ours.Core.FrameRate) < 1e-9 && host.Av.SampleRate == CoreFactory.SampleRate,
            $"{label}: system info, XRGB8888, {host.Descriptors.Count} input descriptors, {host.Av.Fps:F3} fps at {host.Av.SampleRate} Hz");
        long size0 = host.SerializeSize;
        int firstBad = -1; string why = "";
        byte[]? mid = null; int midFrame = frames / 2;
        var tail = new List<uint>();
        for (int f = 0; f < frames; f++)
        {
            uint pad = LrCompare.ScriptPad(f);
            host.Pads[0] = ours.Pads[0] = pad;
            host.Audio.Clear(); ours.Audio.Clear();
            host.RunFrame();
            ours.RunFrame();
            if (f == midFrame) mid = host.Serialize();
            if (firstBad >= 0) continue;
            int w = ours.Width, h = ours.Height;
            if (host.Width != w || host.Height != h) { firstBad = f; why = $"size {host.Width}x{host.Height} vs {w}x{h}"; continue; }
            for (int i = 0; i < w * h; i++)
                if ((host.Frame[i] & 0xFFFFFF) != (ours.Frame[i] & 0xFFFFFF)) { firstBad = f; why = $"pixel {i % w},{i / w}"; break; }
            if (firstBad < 0 && !host.Audio.SequenceEqual(ours.Audio)) { firstBad = f; why = $"audio {host.Audio.Count} vs {ours.Audio.Count} samples"; }
            var ram = host.Memory(RetroMemory.SystemRam);
            var space = ours.Core.Memory.FirstOrDefault(s => s.Kind == MemoryKind.WorkRam);
            if (firstBad < 0 && space != null && !ram.AsSpan().SequenceEqual(space.Snapshot())) { firstBad = f; why = "system RAM"; }
            if (f > midFrame && f <= midFrame + 60) tail.Add(Hash(host.Frame, w * h));
        }
        Check(firstBad < 0, $"{label}: {frames} frames identical to the direct core (picture, sound, system RAM){(firstBad >= 0 ? $": first difference at frame {firstBad}, {why}" : "")}");
        Check(host.SerializeSize == size0 && size0 > 0, $"{label}: retro_serialize_size stable ({size0} bytes)");
        if (mid == null) { Check(false, label + ": retro_serialize"); return; }
        bool loaded = host.Unserialize(mid);
        var again = new List<uint>();
        for (int f = midFrame + 1; f <= midFrame + 60 && f < frames; f++)
        {
            host.Pads[0] = LrCompare.ScriptPad(f);
            host.RunFrame();
            again.Add(Hash(host.Frame, host.Width * host.Height));
        }
        Check(loaded && again.SequenceEqual(tail.Take(again.Count)), $"{label}: state saved at frame {midFrame}, loaded after {frames - midFrame} more, replays the same {again.Count} frames");
        var bad = (byte[])mid.Clone();
        bad[0] ^= 0xFF;
        var trunc = mid.AsSpan(0, 16).ToArray();
        Check(!host.Unserialize(bad) && !host.Unserialize(trunc), $"{label}: a damaged or truncated state is refused");
        if (host.MemorySize(RetroMemory.SystemRam) > 0)
        {
            int before = host.Memory(RetroMemory.SystemRam)[0];
            host.PokeMemory(RetroMemory.SystemRam, 0, (byte)(before ^ 0x01));
            var space = RetroCore.Current?.Core.Memory.FirstOrDefault(s => s.Kind == MemoryKind.WorkRam);
            // the write reaches the core before the next frame (dll: checked through the pointer staying as written until then)
            if (dll == null && RetroCore.Current is { } rc)
            {
                foreach (var m in new[] { rc.Memory(RetroMemory.SystemRam) }) m?.Push();
                Check(space != null && space.Peek(0) == (byte)(before ^ 0x01), $"{label}: a write through retro_get_memory_data(SYSTEM_RAM) reaches the core");
            }
        }
    }

    static uint Hash(uint[] fb, int n)
    {
        uint h = 2166136261;
        for (int i = 0; i < n; i++) h = (h ^ (fb[i] & 0xFFFFFF)) * 16777619;
        return h;
    }
}
