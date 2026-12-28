using System.Text.Json;
using BeamRacer.Sdk;
using NesCore;
using NesCore.Systems;

namespace NesAndroid;

// Plugin platforms built into the APK (src/NesAndroid/plugins, docs/PLUGINS.md "Android"): registered once at start-up from the
// app assembly's [AssemblyMetadata("BeamRacerPlugin", ...)] list; one PluginConsoleCore per platform, kept for the app's life.
// Android loads no code at run time. The touch controls are the two-button pad (A, B, Select, Start); a gamepad's buttons
// arrive as the NES pad's, and ForCore puts them on the plugin's buttons by role.
public sealed unsafe partial class EmulatorHost
{
    /// <summary>A plugin fault recorded under EmuLock (its game is already stopped): the notice <see cref="RaiseFaultNotice"/> raises once
    /// the lock is let go. Null when there is none.</summary>
    string? _faultNotice;
    static bool _pluginsRegistered;
    static readonly object PluginLock = new();
    readonly Dictionary<ConsoleSystem, PluginConsoleCore> _pluginCores = new();

    /// <summary>The plugin platforms' settings (plugin-settings.json in the app's files; each platform's defaults until changed).</summary>
    public PluginSettings PlatformSettings { get; private set; } = new();

    /// <summary>A plugin platform's game is running.</summary>
    public bool PluginActive => _core is PluginConsoleCore;

    string PluginSettingsFile => System.IO.Path.Combine(_saveDir, "plugin-settings.json");

    /// <summary>Registers the plugins compiled into the APK (once per process) and reads their settings. Returns the log lines.</summary>
    public IReadOnlyList<string> InitPlugins()
    {
        IReadOnlyList<string> log = [];
        lock (PluginLock)
        {
            if (!_pluginsRegistered)
            {
                _pluginsRegistered = true;
                string data = _saveDir;
                log = Platforms.RegisterBuiltInPlugins(typeof(EmulatorHost).Assembly, info => new AndroidPluginHost(info, data));
                foreach (var line in log) Android.Util.Log.Info("BeamRacer", "plugin " + line);
            }
        }
        try
        {
            if (File.Exists(PluginSettingsFile))
                PlatformSettings = JsonSerializer.Deserialize(File.ReadAllText(PluginSettingsFile), PluginSettingsJson.Default.PluginSettings) ?? new();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { PlatformSettings = new(); } // unreadable: the defaults
        return log;
    }

    /// <summary>Stores the plugin platforms' settings.</summary>
    public void SavePluginSettings()
    {
        try { File.WriteAllText(PluginSettingsFile, JsonSerializer.Serialize(PlatformSettings, PluginSettingsJson.Default.PluginSettings)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error?.Invoke("Could not save the platform settings: " + e.Message); }
    }

    PluginConsoleCore PluginCoreFor(PlatformEntry platform)
    {
        lock (_pluginCores)
        {
            if (!_pluginCores.TryGetValue(platform.System, out var c)) _pluginCores[platform.System] = c = new PluginConsoleCore(platform);
            return c;
        }
    }

    /// <summary>The core and its load action for a plugin platform's game (LoadCartridgeGame).</summary>
    (ICartridgeCore Core, Action Load) PluginLoad(PlatformEntry platform, byte[] image, string displayName, string? identityName)
    {
        var core = PluginCoreFor(platform);
        var view = PlatformSettings.View(platform, identityName ?? displayName);
        var bios = PluginBios.For(platform, view, null, _saveDir); // a BIOS file is kept in the app's files, as gba_bios.bin
        core.BiosLookup = crc => PluginBios.WithCrc(platform, crc, view, null, _saveDir);
        return (core, () => core.Load(image, displayName, view, bios, core.SampleRate));
    }

    /// <summary>A plugin platform's frame from the host's: player 1 and 2 pads (the NES pad's bits from the touch controls and
    /// gamepads) put on the plugin's buttons by role; the reset / power flags kept.</summary>
    static PortInput PluginFrame(PlatformEntry platform, in PortInput q)
    {
        Span<byte> f = stackalloc byte[PortInput.Size];
        int[] players = [Standard(q.Pad1), Standard(q.Pad2)];
        var ports = platform.Layout?.Ports ?? [];
        for (int k = 0; k < Math.Min(ports.Count, players.Length); k++)
        {
            uint bits = platform.PortBitsFromStandard(k, players[k]);
            for (int i = 0; i < ports[k].Width; i++) f[ports[k].Offset + i] |= (byte)(bits >> (8 * i));
        }
        f[InputLayoutSpec.FlagsOffset] = (byte)(q.Flags & (PortInput.FlagReset | PortInput.FlagPower));
        return PortInput.ReadFrom(f);
    }

    /// <summary>NES pad bits to the standard controller's (bit n = <see cref="StandardButton"/> n + 1).</summary>
    static int Standard(byte nes)
    {
        int m = 0;
        if ((nes & Controller.Up) != 0) m |= Platforms.StandardBit(StandardButton.Up);
        if ((nes & Controller.Down) != 0) m |= Platforms.StandardBit(StandardButton.Down);
        if ((nes & Controller.Left) != 0) m |= Platforms.StandardBit(StandardButton.Left);
        if ((nes & Controller.Right) != 0) m |= Platforms.StandardBit(StandardButton.Right);
        if ((nes & Controller.A) != 0) m |= Platforms.StandardBit(StandardButton.A);
        if ((nes & Controller.B) != 0) m |= Platforms.StandardBit(StandardButton.B);
        if ((nes & Controller.Select) != 0) m |= Platforms.StandardBit(StandardButton.Select);
        if ((nes & Controller.Start) != 0) m |= Platforms.StandardBit(StandardButton.Start);
        return m;
    }

    /// <summary>The platform of the running plugin game (its commands: the Atari consoles' switches), or null.</summary>
    public PlatformEntry? RunningPlatform => _core is PluginConsoleCore { IsLoaded: true } pc ? pc.Platform : null;

    /// <summary>Runs one of the running plugin platform's commands. Returns why it was refused, or null.</summary>
    public string? RunPluginCommand(PlatformCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.ChangesEmulation)
        {
            if (Netplay != null) return command.Label + " is not available during netplay";
            if (Movies.Active) return command.Label + " is not available while a movie records or plays";
            if (HardcoreBlocks(command.Label)) return command.Label + " is disabled in RetroAchievements hardcore mode";
        }
        lock (EmuLock)
        {
            if (_core is not PluginConsoleCore pc || !pc.IsLoaded) return "No game of this platform is running";
            try { pc.Run(command); }
            catch (PluginFaultException e) { return e.Message; }
        }
        return null;
    }

    /// <summary>The running plugin failed: its game stops with a message; the app carries on.</summary>
    void StopFaultedPlugin(string message)
    {
        lock (EmuLock) StopFaultedPluginLocked(message);
        RaiseFaultNotice();
    }

    /// <summary>The plugin's game is stopped at once (under EmuLock); its notice waits for <see cref="RaiseFaultNotice"/>, which the
    /// caller runs after it lets the lock go.</summary>
    void StopFaultedPluginLocked(string message)
    {
        if (_core is not PluginConsoleCore) return;
        UserPaused = true;
        StopMovieLocked();
        LeaveCartCore();
        _lastRom = null; RomName = null; SaveBase = null; _saveFile = null;
        new Span<uint>(_pix, W * H).Clear();
        _redraw = true;
        _faultNotice = message + " The game was stopped.";
    }

    /// <summary>Announces a plugin fault recorded under EmuLock. Does nothing while EmuLock is held (the outer call raises it).</summary>
    void RaiseFaultNotice()
    {
        if (Monitor.IsEntered(EmuLock)) return;
        string? notice;
        lock (EmuLock) { notice = _faultNotice; _faultNotice = null; }
        if (notice != null) Error?.Invoke(notice);
    }

    /// <summary>What the app offers a plugin compiled into it.</summary>
    sealed class AndroidPluginHost(PluginInfo info, string dataRoot) : IPluginHost
    {
        public string HostName => "BeamRacer (Android)";
        public Version SdkVersion => BeamRacer.Sdk.SdkVersion.Current;
        public string Language => System.Globalization.CultureInfo.CurrentUICulture.Name;
        public string DataFolder
        {
            get
            {
                string safe = string.Concat(info.Name.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_'));
                string dir = System.IO.Path.Combine(dataRoot, "plugins", safe);
                Directory.CreateDirectory(dir);
                return dir;
            }
        }
        public void Log(string message) => Android.Util.Log.Info("BeamRacer", $"[{info.Name}] {message}");
    }
}
