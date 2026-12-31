using System.Diagnostics;
using System.Globalization;
using NesCore.Systems;

// hiresshot <rom|zip> <frames> <out-prefix> [--scale 2|3|4] [--smooth] [--press frame:hex]... [--bench N]
//   High-resolution Mode 7 / rotation (Enhancements.HiResAffine) on a Super NES or GBA game: runs <frames> frames with the
//   switch on (pad 1 held at each --press for 6 frames), then writes <out-prefix>-before.png (the console's picture, each pixel
//   repeated to the same size) and <out-prefix>-after.png (the high-resolution picture). --bench N: the speed of N more frames
//   with the switches off, then N with them on.
static class HiResShot
{
    public static int Run(string[] a)
    {
        if (a.Length < 4) { Console.WriteLine("hiresshot <rom|zip> <frames> <out-prefix> [--scale 2|3|4] [--smooth] [--press frame:hex]... [--bench N]"); return 1; }
        int scale = 4, bench = 0;
        bool smooth = false;
        var presses = new List<(int Frame, uint Buttons)>();
        for (int i = 4; i < a.Length; i++)
        {
            if (a[i] == "--scale") scale = int.Parse(a[++i], CultureInfo.InvariantCulture);
            else if (a[i] == "--smooth") smooth = true;
            else if (a[i] == "--bench") bench = int.Parse(a[++i], CultureInfo.InvariantCulture);
            else if (a[i] == "--press")
            {
                var p = a[++i].Split(':');
                presses.Add((int.Parse(p[0], CultureInfo.InvariantCulture), Convert.ToUInt32(p[1], 16)));
            }
        }
        var core = EnhanceTest.Open(a[1], out string why);
        if (core is not IEnhancedCore ec || core is not IHiResPictureCore hr) { Console.WriteLine($"FAIL {a[1]}: {(why.Length > 0 ? why : "no high-resolution picture for this system")}"); return 1; }
        var on = new Enhancements(false, 0, false, scale, smooth);
        ec.Enhancements = on;
        int frames = int.Parse(a[2], CultureInfo.InvariantCulture);
        for (int f = 0; f < frames; f++)
        {
            uint b = 0;
            foreach (var (pf, pb) in presses) if (f >= pf && f < pf + 6) b |= pb;
            core.SetPortButtons(0, b);
            core.RunFrame();
        }
        core.SetPortButtons(0, 0);
        int w = core.FrameWidth, h = core.FrameHeight;
        var before = new uint[w * scale * h * scale];
        for (int y = 0; y < h * scale; y++)
            for (int x = 0; x < w * scale; x++) before[y * w * scale + x] = core.FrameBuffer[y / scale * w + x / scale];
        CompatTest.Png.Save(before, a[3] + "-before.png", w * scale, h * scale);
        if (hr.HiResFrame is { } hi)
        {
            CompatTest.Png.Save(hi, a[3] + "-after.png", hr.HiResWidth, hr.HiResHeight);
            Console.WriteLine($"{Path.GetFileName(a[1])}: {w}x{h} -> {hr.HiResWidth}x{hr.HiResHeight}, saved {a[3]}-before.png and -after.png");
        }
        else Console.WriteLine($"{Path.GetFileName(a[1])}: {w}x{h}, no high-resolution picture this frame (saved {a[3]}-before.png only)");
        if (bench > 0)
        {
            double Ms(Enhancements e)
            {
                ec.Enhancements = e;
                core.RunFrame();
                var sw = Stopwatch.StartNew();
                for (int f = 0; f < bench; f++) core.RunFrame();
                return sw.Elapsed.TotalMilliseconds / bench;
            }
            var state = core.SaveState();
            double off = Ms(Enhancements.Off);
            core.LoadState(state);
            double onMs = Ms(on);
            core.LoadState(state);
            double off2 = Ms(Enhancements.Off);
            Console.WriteLine($"speed over {bench} frames: off {off:F2} / {off2:F2} ms a frame, {scale}x{(smooth ? " smooth" : "")} {onMs:F2} ms a frame");
        }
        return 0;
    }
}
