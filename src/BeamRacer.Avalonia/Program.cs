using Avalonia;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// The cross-platform desktop app (preview, docs/AVALONIA.md). <c>BeamRacer.Avalonia [game]</c> opens the window (and the game);
/// <c>--selftest &lt;rom&gt; --out &lt;dir&gt; [--also &lt;rom&gt;]...</c> runs the headless check and exits (no window, no display needed).
/// </summary>
static class Program
{
    /// <summary>The game named on the command line, opened when the window appears.</summary>
    public static string? StartupGame { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        string? selfTest = null, outDir = null;
        var also = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--selftest" && i + 1 < args.Length) selfTest = args[++i];
            else if (args[i] == "--out" && i + 1 < args.Length) outDir = args[++i];
            else if (args[i] == "--also" && i + 1 < args.Length) also.Add(args[++i]);
            else if (!args[i].StartsWith("--", StringComparison.Ordinal)) StartupGame = args[i];
        }
        if (selfTest != null) return SelfTest.Run(selfTest, also, outDir ?? ".");
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    /// <summary>The Avalonia application (also used by Avalonia's design tools).</summary>
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
