using Android.OS;

namespace Feasibility;

/// <summary>
/// Runs the feasibility benchmarks (the CPU kernels on the interpreter, the decode cache and the IL recompiler, the
/// scheduler, CPU render and MPEG-1 kernels) on a background thread at low priority, shows the lines and writes each to
/// logcat (tag Feasibility). Intent extras: "part" (all, selftest, cpu, sched, raster, mpeg; default all) and "quick"
/// (true: fewer, shorter runs; default true).
/// </summary>
[Activity(Label = "BeamRacer feasibility", MainLauncher = true, Name = "io.github.jessemtcarlton.beamracer.feasibility.MainActivity")]
public sealed class MainActivity : Activity
{
    ScrollView? _scroll;
    TextView? _text;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _scroll = new ScrollView(this);
        _text = new TextView(this) { TextSize = 10 };
        _text.SetTypeface(Android.Graphics.Typeface.Monospace, Android.Graphics.TypefaceStyle.Normal);
        _scroll.AddView(_text);
        SetContentView(_scroll);
        string part = Intent?.GetStringExtra("part") ?? "all";
        bool quick = Intent?.GetStringExtra("quick") != "false";
        var t = new Thread(() => Bench(part, quick)) { IsBackground = true, Name = "feasibility" };
        t.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _text?.Dispose();
            _scroll?.Dispose();
        }
        base.Dispose(disposing);
    }

    void Log(string line)
    {
        Android.Util.Log.Info("Feasibility", line);
        RunOnUiThread(() => _text?.Append(line + "\n"));
    }

    void Bench(string part, bool quick)
    {
        Process.SetThreadPriority(Android.OS.ThreadPriority.Background);
        try
        {
            Log($"device: {Build.Manufacturer} {Build.Model}, Android {Build.VERSION.Release}, ABI {string.Join(",", Build.SupportedAbis ?? [])}, {System.Environment.ProcessorCount} CPUs");
            Log("probe: " + Recompiler.Probe());
            var suite = new Suite(Log);
            suite.RunAll(quick, part == "all" ? null : part);
            string json = suite.Json($"{Build.Manufacturer} {Build.Model}, Android {Build.VERSION.Release}", quick ? "Android, quick runs" : "Android");
            string path = Path.Combine(FilesDir!.AbsolutePath, "feasibility.json");
            File.WriteAllText(path, json);
            Log("wrote " + path);
            Log("FEASIBILITY DONE");
        }
        catch (Exception e)
        {
            Log("FEASIBILITY FAILED: " + e);
        }
    }
}
