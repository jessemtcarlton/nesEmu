using System.Diagnostics;
using NesCore.Systems;

/// <summary>
/// "consolebench &lt;rom|zip&gt;... [--frames N] [--warmup N] [--enhance "sprites oc=50"] [--no-input]": how fast the cores other than the NES
/// run a game the way the apps run it (sound made and read every frame at 48 kHz, the picture left in the core, the compat sweep's
/// scripted input), one game after another on one thread. Prints the frames per second, the share of the frame's time budget each
/// game needs and the bytes allocated a frame (the last 300 measured frames must be 0: a one-off allocation is printed apart). A game
/// whose frames allocate counts as a failure: the exit code is 1 then, as it is for a game that does not load. The input's share (the
/// scripted pad) is printed apart, to tell it from the core's.
/// <c>--no-input</c> presses nothing (warm-up and measured frames alike), as the bench on main does: runs with it compare with main's
/// bench. Runs without it press the scripted pad, so their numbers are not comparable with main's bench.
/// </summary>
static class ConsoleBench
{
    public static int Run(string[] a)
    {
        int frames = 1200;
        string? enhance = null;
        int warmup = 120;
        bool noInput = false;
        var roms = new List<string>();
        for (int i = 1; i < a.Length; i++)
        {
            if (a[i] == "--frames") frames = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--enhance") enhance = a[++i];
            else if (a[i] == "--warmup") warmup = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--no-input") noInput = true;
            else roms.Add(a[i]);
        }
        if (roms.Count == 0) { Console.WriteLine("usage: consolebench <rom|zip>... [--frames N] [--no-input]"); return 2; }
        // the pad of a frame: the scripted one, or none (--no-input, the bench on main)
        uint Pad(IConsoleCore c, int f) => noInput ? 0 : EnhanceTest.Script(c, f);
        CoreTest.AtariEntry(AtariCore.Atari2600Platform.Id); // the platforms built in from source, registered as the apps do
        var samples = new float[16384];
        int bad = 0;
        foreach (var path in roms)
        {
            var system = RomFiles.Detect(path);
            var core = EnhanceTest.Open(path, out string why);
            if (core == null)
            {
                Console.WriteLine($"{Path.GetFileName(path)}: not loaded: {why}");
                bad++;
                continue;
            }
            core.SampleRate = 48000;
            if (core is IEnhancedCore ec && enhance != null) ec.Enhancements = Enhancements.Parse(enhance);
            for (int f = 0; f < warmup; f++) { core.SetPortButtons(0, Pad(core, f)); core.RunFrame(); core.ReadSamples(samples); } // past the boot
            var sw = Stopwatch.StartNew(); // made before the count: the timer's own object is not the core's allocation
            long alloc0 = GC.GetAllocatedBytesForCurrentThread();
            long inputBytes = 0, steadyFrom = -1;
            const int steadyFrames = 300; // the gate: the last of the measured frames (a one-off, such as a buffer filled once, is reported apart)
            for (int f = 0; f < frames; f++)
            {
                if (f == Math.Max(0, frames - steadyFrames)) steadyFrom = GC.GetAllocatedBytesForCurrentThread();
                long before = GC.GetAllocatedBytesForCurrentThread();
                uint pad = Pad(core, warmup + f);
                core.SetPortButtons(0, pad);
                inputBytes += GC.GetAllocatedBytesForCurrentThread() - before;
                core.RunFrame();
                core.ReadSamples(samples);
            }
            double fps = frames / sw.Elapsed.TotalSeconds;
            long allocated = GC.GetAllocatedBytesForCurrentThread() - alloc0;
            double allocPerFrame = allocated / (double)frames;
            long steady = GC.GetAllocatedBytesForCurrentThread() - steadyFrom;
            // the gate covers the last steadyFrames measured frames, or all of them when the run is shorter
            double steadyPerFrame = steady / (double)Math.Min(frames, steadyFrames);
            if (steady > 0) bad++;
            uint pic = 2166136261;
            for (int i = 0; i < core.FrameWidth * core.FrameHeight; i++) pic = (pic ^ core.FrameBuffer[i]) * 16777619;
            Console.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{ConsoleSystems.Name(system)}: {Path.GetFileNameWithoutExtension(path)}: {fps:F0} fps ({1000 / fps:F2} ms a frame, {100 * core.FrameRate / fps:F0}% of real time, {steadyPerFrame:F2} bytes allocated a frame in the last {steadyFrames} ({allocated - steady} bytes one-off in all, {allocPerFrame:F2} a frame over the run; {inputBytes / (double)frames:F0} a frame of them in the input); state {core.StateHash():X8}, picture {pic:X8})"));
        }
        return bad == 0 ? 0 : 1;
    }
}
