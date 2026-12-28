using System.Text;

namespace NesEmu;

/// <summary>
/// The Debug menu's IDE items, the same in the Windows app (MainForm.IdeDebug.cs, Viewers/StrictForm) and the cross-platform
/// app: the IDE debug server (Debug Adapter Protocol) and the GDB server, strict-hardware mode and its window (warnings and the
/// cycle profiler). The servers listen on 127.0.0.1 only and are off unless turned on; each toggle saves the choice.
/// </summary>
public static class IdeToolsModel
{
    public const string DapTip = "VS Code and other IDEs debug the game (this PC only). Off in hardcore mode and netplay.";
    public const string GdbTip = "GDB, Visual Studio and Ghidra attach (this PC only). Off in hardcore mode and netplay.";
    public const string StrictTip = "Warns of mistakes real hardware punishes. Off in hardcore mode and netplay.";
    public const string WindowTip = "Strict-hardware warnings, and where the game spends its clocks, by function.";
    public const string StatusTip = "A debug server is listening, for this PC only (127.0.0.1). Debug > IDE debug server or GDB server turns it off.";
    public const string WindowTitle = "Strict hardware warnings and profiler";
    public const string StrictOff = "Strict hardware mode is off. Turn it on to see warnings about what real hardware punishes.";
    public const string NoWarnings = "No warnings yet.";
    public const string ProfilerHelp = "Start counts every instruction's clocks; Report groups them by function (from the game's symbol file beside it, if there is one).";
    public const string OnTip = "Turn strict hardware mode on or off (the same as the Debug menu's item).";
    public const string ClearTip = "Forget the warnings shown so far.";
    public const string WarningsTip = "Each warning once, with how often it happened.";
    public const string ProfileTip = "The profiler's report: clocks by function.";

    /// <summary>The profiler's buttons: text, command, tip.</summary>
    public static readonly (string Text, string Command, string Tip)[] ProfileButtons =
    [
        ("Start", "start", "Start counting every instruction's clocks."),
        ("Stop", "stop", "Stop counting (the counts are kept)."),
        ("Reset", "reset", "Forget the counts."),
        ("Report", "report 60", "Show the counts by function, the 60 largest."),
    ];

    /// <summary>The IDE server item's text: its port, or the address it listens on.</summary>
    public static string DapText(EmulatorHost host, Settings settings) => "&IDE debug server" + Port(host.DapPort, settings.DebugServerPort);

    /// <summary>The GDB server item's text.</summary>
    public static string GdbText(EmulatorHost host, Settings settings) => "&GDB server" + Port(host.GdbPort, settings.GdbServerPort);

    static string Port(int running, int configured) => running != 0 ? $" (127.0.0.1:{running})" : $" (port {configured})";

    /// <summary>Starts or stops the IDE debug server and saves the choice; the status line to show.</summary>
    public static string ToggleDap(EmulatorHost host, Settings settings)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(settings);
        string text;
        if (host.DapPort != 0) { host.StopDebugServer(); settings.DebugServer = false; text = "IDE debug server off"; }
        else if (Refusal(host, "The IDE debug server") is { } no) return no;
        else if (host.StartDebugServer(settings.DebugServerPort, out string? error)) { settings.DebugServer = true; text = $"IDE debug server on 127.0.0.1:{host.DapPort}"; }
        else return "IDE debug server: " + error;
        settings.Save();
        return text;
    }

    /// <summary>Starts or stops the GDB server and saves the choice; the status line to show.</summary>
    public static string ToggleGdb(EmulatorHost host, Settings settings)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(settings);
        string text;
        if (host.GdbPort != 0) { host.StopGdbServer(); settings.GdbServer = false; text = "GDB server off"; }
        else if (Refusal(host, "The GDB server") is { } no) return no;
        else if (host.StartGdbServer(settings.GdbServerPort, out string? error)) { settings.GdbServer = true; text = $"GDB server on 127.0.0.1:{host.GdbPort}"; }
        else return "GDB server: " + error;
        settings.Save();
        return text;
    }

    /// <summary>Turns strict hardware mode on or off and saves the choice; the status line to show.</summary>
    public static string SetStrict(EmulatorHost host, Settings settings, bool on)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(settings);
        if (on && Refusal(host, "Strict hardware mode") is { } no) return no;
        if (!host.SetStrictMode(on, out string? error)) return "Strict hardware mode: " + error;
        settings.StrictHardware = on;
        settings.Save();
        return "Strict hardware mode " + (on ? "on: warnings in Debug > Strict hardware warnings" : "off");
    }

    /// <summary>Why hardcore mode or netplay refuses <paramref name="feature"/>, or null.</summary>
    static string? Refusal(EmulatorHost host, string feature) =>
        host.Hardcore ? feature + " is off in RetroAchievements hardcore mode" : host.NetplayActive ? feature + " is off during netplay" : null;

    /// <summary>Starts what the settings or the command line ask for (after the window is up); the last error, or null.</summary>
    public static string? StartFromSettings(EmulatorHost host, Settings settings, int? dapPort = null, int? gdbPort = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(settings);
        string? status = null;
        int? dap = dapPort ?? (settings.DebugServer ? settings.DebugServerPort : null);
        int? gdb = gdbPort ?? (settings.GdbServer ? settings.GdbServerPort : null);
        if (dap is int d && !host.StartDebugServer(d, out string? e1)) status = "IDE debug server: " + e1;
        if (gdb is int g && !host.StartGdbServer(g, out string? e2)) status = "GDB server: " + e2;
        if (settings.StrictHardware && !host.SetStrictMode(true, out string? e3)) status = "Strict hardware mode: " + e3;
        return status;
    }

    /// <summary>The warnings window's text and count line; null text when nothing changed since <paramref name="shown"/> and
    /// <paramref name="dropped"/> (both updated).</summary>
    public static string? WarningsText(EmulatorHost host, ref int shown, ref long dropped, out string count, string newLine = "\n")
    {
        ArgumentNullException.ThrowIfNull(host);
        var log = host.StrictWarnings;
        count = "";
        if (log == null)
        {
            if (shown == -2) return null;
            shown = -2;
            return StrictOff;
        }
        int n = log.Count;
        count = $"{n} warning(s){(log.Dropped > 0 ? $", {log.Dropped} more not kept" : "")}";
        if (n == shown && log.Dropped == dropped) return null;
        shown = n;
        dropped = log.Dropped;
        var sb = new StringBuilder();
        foreach (var w in log.Since(0)) sb.Append(w).Append(newLine);
        return n == 0 ? NoWarnings : sb.ToString();
    }

    /// <summary>A profiler command's output: the report itself, or the command's answer and then the report.</summary>
    public static string Profile(EmulatorHost host, string command)
    {
        ArgumentNullException.ThrowIfNull(host);
        string r = host.ProfileCommand(command);
        return command.StartsWith("report", StringComparison.Ordinal) ? r : r + "\n\n" + host.ProfileCommand("report 60");
    }
}
