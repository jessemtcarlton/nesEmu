using System.Globalization;

/// <summary>
/// NesTest lrcompare replay &lt;core.dll|ours&gt; &lt;rom&gt; &lt;inputs&gt; [--frames N] [--words 16,5A] [--opt key=value ...]
/// [--sysdir dir] [--dump-ram file --at F] [--locate file --at F] [--dump-at G]: runs one game in a libretro core (a reference core as a black box, or "ours", BeamRacer's own export) with a
/// recorded pad, and prints after every frame "REC n mask w1 w2 ..." with the 16-bit little-endian words of system RAM (work RAM
/// on the Super NES) at the given hex offsets. The inputs file has one line per frame, "frame mask ..." (the first two fields;
/// the mask's bits are B, Y, Select, Start, Up, Down, Left, Right, A, X, L, R, as RETRO_DEVICE_ID_JOYPAD_*); frame n runs with
/// the mask of line n. Used to compare how often a game finishes a piece of work (a redraw counter) between emulators with the
/// same presses (docs/cleanroom/SNESCORE.md, "Super FX timing against other emulators"). A core that names no system RAM
/// (bsnes) is read through its save state: --dump-ram writes a core's system RAM after frame F (run it with a core that has
/// one, "ours"), and --locate finds where that RAM sits in the other core's state after frame F (the offset most 32-byte
/// pieces of the dump agree on, reported with its votes); from frame F on the words are read from a state taken every frame,
/// before F they print -1; with both, --dump-ram writes the RAM found in the state after frame G (--dump-at). The dump stays in the given file (game RAM: keep it out of the repository).
/// </summary>
static class LrReplay
{
    public static int Run(string[] a)
    {
        if (a.Length < 5)
        {
            Console.WriteLine("usage: lrcompare replay <core.dll|ours> <rom> <inputs> [--frames N] [--words 16,5A] [--opt key=value ...] [--sysdir dir]");
            return 2;
        }
        string core = a[2], rom = a[3], inputs = a[4];
        int frames = int.Parse(Arg(a, "--frames") ?? "2400", CultureInfo.InvariantCulture);
        int[] words = (Arg(a, "--words") ?? "16").Split(',').Select(s => int.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToArray();
        string sysDir = Arg(a, "--sysdir") ?? Path.Combine(Path.GetTempPath(), "beamracer-lrreplay-" + Environment.ProcessId);
        var masks = new Dictionary<int, uint>();
        foreach (string line in File.ReadLines(inputs))
        {
            string[] t = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (t.Length > 0 && t[0] == "REC") t = t[1..];
            if (t.Length >= 2 && int.TryParse(t[0], CultureInfo.InvariantCulture, out int f)
                && uint.TryParse(t[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint m))
                masks[f] = m;
        }
        if (Arg(a, "--superfx-timing") is { } timing) SnesCore.SnesSuperFx.DefaultTiming = LuaRun.SuperFxTimingArg(timing); // ours only
        using var host = new LrHost(core == "ours" ? null : core, sysDir, Path.Combine(sysDir, "saves"));
        for (int i = 0; i < a.Length - 1; i++)
            if (a[i] == "--opt" && a[i + 1].Split('=', 2) is [var k, var v]) host.OptionOverrides[k] = v;
        if (!host.LoadGame(rom, File.ReadAllBytes(rom))) { Console.WriteLine($"replay: {core} did not load {rom}"); return 1; }
        Console.WriteLine($"# {host.Name} {host.Version}, system RAM {host.MemorySize(2)} bytes, {host.MemoryMap.Count} memory descriptors");
        var ram = new byte[0x20000];
        var sb = new System.Text.StringBuilder();
        string? dump = Arg(a, "--dump-ram"), locate = Arg(a, "--locate");
        int at = int.Parse(Arg(a, "--at") ?? "90", CultureInfo.InvariantCulture);
        int dumpAt = int.Parse(Arg(a, "--dump-at") ?? at.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        long stateBase = -1;
        byte[]? lastState = null;
        for (int n = 0; n < frames; n++)
        {
            uint mask = masks.GetValueOrDefault(n);
            host.Pads[0] = mask;
            host.RunFrame();
            int size = host.MemoryInto(2, ram); // RETRO_MEMORY_SYSTEM_RAM
            if (n == dumpAt && dump != null && size > 0) File.WriteAllBytes(dump, ram[..Math.Min(size, ram.Length)]);
            byte[]? state = null;
            if (locate != null && n >= at)
            {
                state = host.Serialize() ?? lastState; // bsnes refuses a save state now and then: the frame before's values
                lastState = state;
                if (n == at && state != null)
                {
                    var (b, votes, of) = Locate(File.ReadAllBytes(locate), state);
                    stateBase = b;
                    Console.WriteLine($"# system RAM found in the state at {b} ({votes} of {of} pieces agree; state {state.Length} bytes)");
                }
            }
            if (n == dumpAt && dump != null && size == 0 && state != null && stateBase >= 0)
                File.WriteAllBytes(dump, state.AsSpan((int)stateBase, (int)Math.Min(0x20000, state.Length - stateBase)).ToArray());
            sb.Clear().Append(CultureInfo.InvariantCulture, $"REC {n} {mask:x}");
            foreach (int w in words)
            {
                int v = w + 1 < size ? ram[w] | ram[w + 1] << 8
                    : state != null && stateBase >= 0 && stateBase + w + 1 < state.Length ? state[stateBase + w] | state[stateBase + w + 1] << 8
                    : Mapped(host, 0x7E0000u + (uint)w);
                sb.Append(' ').Append(v);
            }
            Console.WriteLine(sb.ToString());
        }
        return 0;
    }

    /// <summary>A 16-bit word through the core's memory map (for a core that names no system RAM): the first descriptor whose
    /// select bits match the address, indexed by the address bits the select leaves free (libretro.h's rule without disconnect
    /// bits); -1 when none maps it.</summary>
    static unsafe int Mapped(LrHost host, uint address)
    {
        int Byte(uint a)
        {
            foreach (var d in host.MemoryMap)
            {
                if (d.Ptr == 0) continue;
                ulong sel = d.Select != 0 ? d.Select : ~(ulong)0 & 0xFFFFFF & ~(NextPow2(d.Len) - 1);
                if ((a & sel) != (d.Start & sel)) continue;
                ulong i = (a - (ulong)d.Start) & ~sel & 0xFFFFFF;
                if (d.Len != 0) i %= d.Len;
                return ((byte*)d.Ptr)[(long)d.Offset + (long)i];
            }
            return -1;
        }
        int lo = Byte(address), hi = Byte(address + 1);
        return lo < 0 || hi < 0 ? -1 : lo | hi << 8;
    }

    /// <summary>Where <paramref name="ram"/> starts in <paramref name="state"/>: every 32-byte piece at a 256-byte step that has at
    /// least 8 different values is looked for in the state, and the offset (state position minus RAM position) most of them give
    /// wins.</summary>
    static (long Base, int Votes, int Pieces) Locate(byte[] ram, byte[] state)
    {
        var votes = new Dictionary<long, int>();
        int pieces = 0;
        for (int p = 0; p + 32 <= ram.Length; p += 256)
        {
            var piece = ram.AsSpan(p, 32);
            if (piece.ToArray().Distinct().Count() < 8) continue;
            pieces++;
            int from = 0;
            while (from < state.Length)
            {
                int i = state.AsSpan(from).IndexOf(piece);
                if (i < 0) break;
                long b = from + i - p;
                votes[b] = votes.GetValueOrDefault(b) + 1;
                from += i + 1;
            }
        }
        if (votes.Count == 0) return (-1, 0, pieces);
        var best = votes.MaxBy(kv => kv.Value);
        return (best.Key, best.Value, pieces);
    }

    static ulong NextPow2(ulong v)
    {
        ulong p = 1;
        while (p < v) p <<= 1;
        return p;
    }

    static string? Arg(string[] a, string n) { int i = Array.IndexOf(a, n); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }
}
