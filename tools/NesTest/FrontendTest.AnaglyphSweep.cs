using System.Collections.Concurrent;
using NesCore;
using NesCore.Display;

/// <summary>
/// anaglyphsweep: the Auto list's guard (NesCore.Display.AnaglyphGames). Plays a sample of NES games from a folder (read only;
/// the same pad script as anaglyphprobe, Select at frame 2400) and fails when the red / blue detector turns on for a game that is
/// not on the list: Auto never splits such a game, but a detector that fires on ordinary pictures is the bug this catches.
/// "anaglyphsweep &lt;folder&gt; [--count n] [--frames n] [--jobs n]" (defaults: 50 games, 3600 frames, 2 workers).
/// </summary>
static partial class FrontendTest
{
    /// <summary>anaglyphsweep: see the class summary.</summary>
    public static int AnaglyphSweep(string[] a)
    {
        if (a.Length < 2) { Console.WriteLine("usage: anaglyphsweep <folder> [--count n] [--frames n] [--jobs n]"); return 2; }
        string dir = a[1];
        int Opt(string name, int dflt) { int i = Array.IndexOf(a, name); return i >= 0 && i + 1 < a.Length ? int.Parse(a[i + 1], System.Globalization.CultureInfo.InvariantCulture) : dflt; }
        int count = Opt("--count", 50), frames = Opt("--frames", 3600), jobs = Opt("--jobs", 2);
        if (!Directory.Exists(dir)) { Console.WriteLine($"anaglyphsweep: no folder {dir}"); return 2; }
        // a sample spread over the folder in name order: every (files / count)th game, so the same folder gives the same games
        var files = Directory.GetFiles(dir).Where(f => f.EndsWith(".nes", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.Ordinal).ToList();
        if (files.Count == 0) { Console.WriteLine($"anaglyphsweep: no NES games in {dir}"); return 2; }
        count = Math.Min(count, files.Count);
        var sample = Enumerable.Range(0, count).Select(i => files[(int)((long)i * files.Count / count)]).ToList();

        var results = new ConcurrentBag<string>();
        int fail = 0, ran = 0, skipped = 0, listed = 0;
        var sync = new object();
        Limits.ForEach(sample, jobs, path =>
        {
            string name = Path.GetFileName(path);
            try
            {
                var nes = new Nes();
                var cart = Cartridge.Load(nes, path);
                nes.LoadCartridge(cart);
                var game = AnaglyphGames.Find(cart.Crc);
                var det = new AnaglyphDetector();
                int onFrames = 0;
                var selects = new HashSet<int> { 2400 }; // a Select press, as the probe does
                for (int f = 0; f < frames; f++)
                {
                    nes.Pads[0].Buttons = Inputs(f, selects);
                    nes.RunFrame();
                    if (det.Feed(nes.Ppu.FrameBuffer, 256, 240)) onFrames++;
                }
                lock (sync)
                {
                    ran++;
                    if (game != null) listed++;
                    if (game == null && onFrames > 0)
                    {
                        fail++;
                        results.Add($"FAIL  {name} (crc {cart.Crc:X8}): the red / blue detector is on for {onFrames} of {frames} frames; the game is not on the Auto list");
                    }
                    else results.Add($"ok    {name} (crc {cart.Crc:X8}{(game != null ? ", listed as " + game.Mode : "")}): detector on for {onFrames} frames");
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or NotImplementedException or IOException)
            {
                lock (sync) { skipped++; results.Add($"skip  {name}: {ex.GetType().Name}: {ex.Message}"); }
            }
        });
        foreach (var line in results.OrderBy(x => x, StringComparer.Ordinal)) Console.WriteLine(line);
        Console.WriteLine($"anaglyphsweep: {ran} games played ({listed} on the list), {skipped} skipped, {frames} frames each, {Limits.Jobs(jobs)} workers");
        Console.WriteLine(fail == 0 ? "anaglyphsweep: all passed" : $"anaglyphsweep: {fail} FAILED");
        return fail == 0 ? 0 : 1;
    }
}
