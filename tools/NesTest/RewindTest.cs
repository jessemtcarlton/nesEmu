using System.Diagnostics;
using NesCore;

static class RewindTest
{
    public static int Bench(string[] a)
    {
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, a[1]));
        for (int i = 0; i < 120; i++) nes.RunFrame();
        for (int w = 0; w < 3; w++) { var s = nes.SaveState(); nes.LoadState(s); }
        var sw = Stopwatch.StartNew();
        byte[] st = null!;
        for (int i = 0; i < 50; i++) st = nes.SaveState();
        double save = sw.Elapsed.TotalMilliseconds / 50; sw.Restart();
        for (int i = 0; i < 50; i++) nes.LoadState(st);
        double load = sw.Elapsed.TotalMilliseconds / 50; sw.Restart();
        var ms = new MemoryStream();
        for (int w = 0; w < 5; w++) nes.SaveStateRaw(ms);
        sw.Restart();
        for (int i = 0; i < 50; i++) nes.SaveStateRaw(ms);
        double rsave = sw.Elapsed.TotalMilliseconds / 50; sw.Restart();
        var raw = ms.ToArray();
        for (int i = 0; i < 50; i++) nes.LoadStateRaw(raw);
        double rload = sw.Elapsed.TotalMilliseconds / 50; sw.Restart();
        Console.WriteLine($"Raw save {rsave:F3} ms, load {rload:F3} ms, size {raw.Length}");
        for (int i = 0; i < 50; i++) nes.RunFrame();
        double frame = sw.Elapsed.TotalMilliseconds / 50;
        Console.WriteLine($"SaveState {save:F3} ms, LoadState {load:F3} ms, RunFrame {frame:F3} ms, size {st.Length}");
        return 0;
    }

    static uint FbHash(Nes nes)
    {
        uint h = 2166136261;
        foreach (var px in nes.Ppu.FrameBuffer) h = (h ^ px) * 16777619;
        return h;
    }

    static void PadFrame(Nes nes)
    {
        uint x = (uint)(nes.Ppu.FrameCount / 4) * 2654435761u;
        nes.Pads[0].Buttons = (byte)((x >> 13) & 0xFF & (x >> 5));
        nes.RunFrame();
    }

    // rewindtest <rom>... [--n N] [--k K] [--seconds S] [--interval I]
    public static int Run(string[] a)
    {
        int n = 600, k = 200, seconds = 30, interval = 1;
        var roms = new List<string>();
        for (int i = 1; i < a.Length; i++)
        {
            if (a[i] == "--n") n = int.Parse(a[++i]);
            else if (a[i] == "--k") k = int.Parse(a[++i]);
            else if (a[i] == "--seconds") seconds = int.Parse(a[++i]);
            else if (a[i] == "--interval") interval = int.Parse(a[++i]);
            else roms.Add(a[i]);
        }
        int fails = 0;
        foreach (var rom in roms)
        {
            try
            {
                var nes = new Nes();
                nes.LoadCartridge(Cartridge.Load(nes, rom));
                var rb = new RewindBuffer(seconds, interval);
                bool ok = true; string why = "";
                var h = new uint[n + 1];
                long capTicks = 0, runTicks = 0;
                for (int f = 1; f <= n; f++)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    PadFrame(nes);
                    long t1 = Stopwatch.GetTimestamp();
                    rb.Capture(nes);
                    capTicks += Stopwatch.GetTimestamp() - t1; runTicks += t1 - t0;
                    h[f] = FbHash(nes);
                }
                var endState = nes.SaveState();
                int held = rb.Count;
                long perSnap = rb.HistoryBytes / Math.Max(1, held - 1); // a difference's size (the newest snapshot is whole)
                // a save state with the history (RewindPlan.StateFile): into a fresh console, 90 steps past the save point, at 4x
                string hist = "";
                {
                    var file = RewindPlan.StateFile(endState, nes, rb, true);
                    StateHistoryChunk.Split(file, out var st, out var section, out int ver);
                    var fresh = new Nes();
                    fresh.LoadCartridge(Cartridge.Load(fresh, rom));
                    fresh.LoadState(st);
                    var rb2 = RewindPlan.AfterLoad(fresh, section, ver, seconds, 64L << 20, out var note);
                    bool hok = rb2 != null && rb2.Count == rb.Count;
                    int at = (n / interval) * interval;
                    for (int s = 0; s < 30 && hok && at - 4 * interval >= 1; s++)
                    {
                        at -= 4 * interval;
                        hok = rb2!.StepBack(fresh, false, 4) && FbHash(fresh) == h[at + 1];
                    }
                    hist = $"history={(file.Length - endState.Length) / 1024}KB({(hok ? "ok" : "BAD " + note)})";
                    if (!hok) { ok = false; why = "state with history: rewinding the loaded state differs"; }
                }
                // history available in frames; go back at most k (limited by buffer)
                int shown = 0, picMiss = 0; int steps = 0; long stepTicks = 0;
                for (int j = 0; j < k; j++)
                {
                    long t = Stopwatch.GetTimestamp();
                    if (!rb.StepBack(nes)) break;
                    stepTicks += Stopwatch.GetTimestamp() - t;
                    steps++;
                    // displayed frame = frame after the restored snapshot: (n - steps*interval) + 1 ... frame index of top snapshot is
                    // the last multiple of interval <= n, minus (steps)*interval
                    int topFrame = (n / interval) * interval - steps * interval;
                    if (topFrame + 1 <= n) { shown++; if (FbHash(nes) != h[topFrame + 1]) picMiss++; }
                }
                int cur = (n / interval) * interval - steps * interval;
                if (ok)
                {
                    // replay forward from the restored point and compare to the original run
                    for (int f = cur + 1; f <= n; f++)
                    {
                        PadFrame(nes);
                        if (FbHash(nes) != h[f]) { ok = false; why = $"replay mismatch at frame {f} (restored at {cur})"; break; }
                    }
                    if (ok && !nes.SaveState().AsSpan().SequenceEqual(endState)) { ok = false; why = "final state differs"; }
                }
                // continue capture after rewinding, rewind again (checks 'future discarded' bookkeeping)
                if (ok)
                {
                    for (int f = 0; f < 30; f++) { PadFrame(nes); rb.Capture(nes); }
                    int s2 = 0; while (s2 < 10 && rb.StepBack(nes)) s2++;
                    if (s2 != 10 && rb.Count >= 12) { ok = false; why = "second rewind failed"; }
                }
                Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {rom}  steps={steps} held={held} ({rb.SecondsAvailable + steps * interval / 60.0:F1}s) mem={rb.MemoryUsed / 1048576.0:F1}MB diff={perSnap}B/snapshot {hist} " +
                    $"capture={capTicks * 1000.0 / Stopwatch.Frequency / n:F3}ms/frame frame={runTicks * 1000.0 / Stopwatch.Frequency / n:F3}ms pictureDiff={picMiss}/{shown} stepback={(steps > 0 ? stepTicks * 1000.0 / Stopwatch.Frequency / steps : 0):F3}ms {why}");
                if (!ok) fails++;
            }
            catch (Exception e) { fails++; Console.WriteLine($"FAIL  {rom}  {e.GetType().Name}: {e.Message}"); }
        }
        int stereo = StereoTest.Run("rewind"); // the reversed sound of a stereo console keeps its sides
        fails += stereo;
        Console.WriteLine($"{roms.Count - fails + stereo} passed, {fails} failed");
        return fails == 0 ? 0 : 1;
    }
}
