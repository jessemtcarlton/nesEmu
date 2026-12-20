using System.Collections.Concurrent;

// fdsbiostest compat: every disk with the original BIOS and with ours, the same scripted player counted from the moment
// each BIOS hands over to the game, the pictures compared.
static partial class FdsBiosTest
{
    sealed class Play
    {
        public long Entry = -1;              // frame the game's reset vector was entered
        public ulong[] Hashes = [];          // one per frame after the entry
        public int Distinct;                 // distinct non-blank pictures among the samples
        public List<string> Errors = new();
        public int Swaps;
        public string? Crash;
    }

    /// <summary>The player counted from the game's start: Start for 6 frames every 150 frames from 120, A half-way.</summary>
    static byte GameScript(long r)
    {
        if (r < 120) return 0;
        long k = (r - 120) % 150;
        return k < 6 ? (byte)0x08 : k is >= 75 and < 79 ? (byte)0x01 : (byte)0;
    }

    static ulong FrameHash(uint[] fb, out bool blank)
    {
        ulong h = 14695981039346656037UL;
        blank = true;
        uint first = fb[0];
        for (int i = 0; i < fb.Length; i++)
        {
            h = (h ^ fb[i]) * 1099511628211UL;
            if (fb[i] != first) blank = false;
        }
        return h;
    }

    static Play PlayDisk(byte[] disk, byte[] bios, int bootLimit, int frames)
    {
        var p = new Play();
        try
        {
            var nes = Boot(disk, bios);
            var w = new Watcher(nes, true);
            nes.Hooks = w;
            int f = 0;
            while (w.GameEntryFrame < 0 && f < bootLimit) { nes.RunFrame(); f++; }
            w.NarrowToDiskCalls();
            p.Entry = w.GameEntryFrame;
            if (p.Entry >= 0)
            {
                p.Hashes = new ulong[frames];
                var distinct = new HashSet<ulong>();
                for (int r = 0; r < frames; r++)
                {
                    nes.Pads[0].Buttons = GameScript(r);
                    nes.RunFrame();
                    p.Hashes[r] = FrameHash(nes.Ppu.FrameBuffer, out bool blank);
                    if (r % 30 == 29 && !blank) distinct.Add(p.Hashes[r]);
                }
                p.Distinct = distinct.Count;
            }
            p.Errors = w.DiskErrors.Select(e => $"{e.call:X4}:{e.code:X2}").Distinct().ToList();
            p.Swaps = w.SideSwaps;
        }
        catch (Exception e) when (e is InvalidDataException or NotSupportedException or InvalidOperationException or IndexOutOfRangeException)
        {
            p.Crash = e.GetType().Name + ": " + e.Message;
        }
        return p;
    }

    /// <summary>Share of the original's sampled pictures that ours shows within 3 frames of the same moment.</summary>
    static double Matching(Play s, Play o)
    {
        int n = 0, hit = 0;
        for (int r = 29; r < s.Hashes.Length; r += 30)
        {
            n++;
            for (int d = -3; d <= 3; d++)
                if (r + d >= 0 && r + d < o.Hashes.Length && o.Hashes[r + d] == s.Hashes[r]) { hit++; break; }
        }
        return n == 0 ? 0 : (double)hit / n;
    }

    static int Compat(string[] a)
    {
        var original = OriginalBios(a);
        var ours = Ours();
        int frames = int.Parse(Opt(a, "--frames") ?? "1800");
        int bootLimit = int.Parse(Opt(a, "--boot") ?? "2400");
        string? only = Opt(a, "--only");
        var files = DiskFiles(a).Where(f => only == null || Path.GetFileName(f).Contains(only, StringComparison.OrdinalIgnoreCase)).ToList();
        var lines = new ConcurrentBag<(string name, string verdict, string line)>();
        Limits.ForEach(files, Limits.Jobs(2), f =>
        {
            var (disk, name) = ReadDisk(f);
            var s = PlayDisk(disk, original, bootLimit, frames);
            var o = PlayDisk(disk, ours, bootLimit, frames);
            double m = s.Entry >= 0 && o.Entry >= 0 ? Matching(s, o) : 0;
            bool sPlays = s.Entry >= 0 && s.Distinct >= 3, oPlays = o.Entry >= 0 && o.Distinct >= 3;
            var newErrors = o.Errors.Except(s.Errors).ToList();
            string verdict =
                s.Crash != null || o.Crash != null ? "crash" :
                s.Entry < 0 && o.Entry < 0 ? "neither starts" :
                o.Entry < 0 ? "ours fails" :
                sPlays && !oPlays ? "ours fails" :
                newErrors.Count > 0 ? "ours fails" :
                m >= 0.9 ? "same" : "differs";
            string line = $"{verdict,-14} {name,-75} entry {s.Entry}/{o.Entry} match {m:P0} pictures {s.Distinct}/{o.Distinct}"
                + $" swaps {s.Swaps}/{o.Swaps}"
                + (s.Errors.Count + o.Errors.Count > 0 ? $" errors [{string.Join(",", s.Errors)}]/[{string.Join(",", o.Errors)}]" : "")
                + ((s.Crash ?? o.Crash) is { } c ? " " + c : "");
            Console.WriteLine(line);
            lines.Add((name, verdict, line));
        });
        var sorted = lines.OrderBy(l => l.name, StringComparer.Ordinal).ToList();
        Console.WriteLine("\n== summary");
        foreach (var g in sorted.GroupBy(l => l.verdict).OrderBy(g => g.Key)) Console.WriteLine($"  {g.Key,-14} {g.Count()}");
        if (Opt(a, "--out") is { } path) File.WriteAllLines(path, sorted.Select(l => l.line));
        return 0;
    }
}
