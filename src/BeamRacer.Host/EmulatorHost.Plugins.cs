using BeamRacer.Sdk;
using NesCore;
using NesCore.Systems;

namespace NesEmu;

// Plugin platforms (docs/PLUGINS.md): one PluginConsoleCore per registered platform, made on first use and kept for the app's
// life like the built-in cores; games load through the same InstallCartCore as the cartridge consoles. A plugin that throws
// where it must not stops its game with a message (StopFaultedPlugin) and the app carries on.
public sealed partial class EmulatorHost
{
    /// <summary>A plugin fault recorded under EmuLock (its game is already stopped): the notice <see cref="RaiseFaultNotice"/> raises
    /// once the lock is let go. Null when there is none.</summary>
    string? _faultNotice;
    readonly Dictionary<ConsoleSystem, PluginConsoleCore> _pluginCores = new();
    /// <summary>The settings and BIOS the running plugin game was loaded with (a movie render's copy of the console uses them).</summary>
    ISettingsView? _pluginView;
    byte[]? _pluginBios;

    /// <summary>The stored values of plugin platforms' settings (set by the main window from settings.json).</summary>
    public PluginSettings PlatformSettings { get; set; } = new();

    /// <summary>The running core when it is a plugin platform's, else null.</summary>
    public PluginConsoleCore? PluginCore => _core as PluginConsoleCore;
    /// <summary>A plugin platform's game is running.</summary>
    public bool PluginActive => _core is PluginConsoleCore;

    PluginConsoleCore PluginCoreFor(PlatformEntry platform)
    {
        lock (_pluginCores)
        {
            if (!_pluginCores.TryGetValue(platform.System, out var c)) _pluginCores[platform.System] = c = new PluginConsoleCore(platform);
            return c;
        }
    }

    /// <summary>The settings a game of a plugin platform gets: the user's, with the game's own values.</summary>
    ISettingsView PluginSettingsFor(PlatformEntry platform, string? gameName) => PlatformSettings.View(platform, gameName);

    /// <summary>The app's BIOS folder for plugin platforms (bios\ in the data folder).</summary>
    static string PluginBiosFolder => Path.Combine(Settings.DataFolder, "bios");

    /// <summary>Starts a plugin platform's game. Throws <see cref="InvalidDataException"/> for a game the plugin refuses or a BIOS
    /// that is required and missing; the running game is untouched then.</summary>
    void InstallPlugin(PlatformEntry platform, byte[] image, string fileName, string? path, string? patchPath, string? ephemeralName, string? patchStatus)
    {
        var core = PluginCoreFor(platform);
        string? game = path != null ? RomNameFor(path, patchPath) : null;
        var view = PluginSettingsFor(platform, game);
        var bios = PluginBios.For(platform, view, path, PluginBiosFolder);
        core.BiosLookup = crc => PluginBios.WithCrc(platform, crc, view, path, PluginBiosFolder);
        InstallCartCore(core, () => core.Load(image, fileName, view, bios, core.SampleRate), image, path, patchPath, ephemeralName, patchStatus);
        lock (EmuLock) { _pluginView = view; _pluginBios = bios; }
    }

    /// <summary>Opens a plugin platform's game file (LoadRom picks this by the registry's extensions and probes).</summary>
    void LoadPluginGame(PlatformEntry platform, string path, string? patchPath)
    {
        var file = RomImage.Read(File.ReadAllBytes(path), path, platform.Extensions.Count > 0 ? platform.Extensions : platform.Info!.Extensions,
            patchPath == null ? null : File.ReadAllBytes(patchPath), patchPath == null ? null : Path.GetFileName(patchPath));
        InstallPlugin(platform, file.Image, file.Name, path, patchPath, null, file.PatchStatus);
    }

    /// <summary>A plugin platform's settings changed: those that apply at once go to the running game (EmuLock taken here).</summary>
    public void ApplyPluginSettings(PlatformEntry platform)
    {
        ArgumentNullException.ThrowIfNull(platform);
        try
        {
            lock (EmuLock)
            {
                if (_core is not PluginConsoleCore pc || pc.Platform != platform || !pc.IsLoaded) return;
                var view = PluginSettingsFor(platform, RomPath != null ? RomName : null);
                try { pc.SettingsChanged(view); }
                catch (PluginFaultException e) { StopFaultedPluginLocked(e.Message); } // its game stops, as on any other fault
            }
        }
        finally { RaiseFaultNotice(); } // outside EmuLock: the notice is raised after the lock is let go
    }

    /// <summary>Runs one of the running plugin platform's menu commands. Returns why it was refused, or null.</summary>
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
            pc.Run(command);
        }
        return null;
    }

    /// <summary>The running plugin failed: its game stops (the screen goes empty, nothing of the plugin is called again for it),
    /// the message is shown, the app carries on. Call on the emulation thread or under EmuLock.</summary>
    void StopFaultedPlugin(string message)
    {
        lock (EmuLock) StopFaultedPluginLocked(message);
        RaiseFaultNotice();
    }

    /// <summary>The plugin's game is stopped at once (under EmuLock, so nothing runs it again or replaces a newer game by mistake); its
    /// notice waits for <see cref="RaiseFaultNotice"/>, which the caller runs after it lets the lock go.</summary>
    void StopFaultedPluginLocked(string message)
    {
        if (_core is not PluginConsoleCore) return;
        Paused = true;
        StopMovieLocked();
        Tas?.Stop(_core); Tas = null;
        LeaveCartCore();
        RomPath = null; PatchPath = null; EphemeralName = null; PatchStatus = null;
        _pluginView = null; _pluginBios = null;
        lock (FrontLock) Array.Clear(Front);
        _faultNotice = message + " The game was stopped.";
    }

    /// <summary>Announces a plugin fault recorded under EmuLock: the audio and the achievements session let go, the notice raised.
    /// Does nothing while EmuLock is held (the outer call raises it), so every entry point can call it when it is done.</summary>
    void RaiseFaultNotice()
    {
        if (Monitor.IsEntered(EmuLock)) return;
        string? notice;
        lock (EmuLock) { notice = _faultNotice; _faultNotice = null; }
        if (notice == null) return;
        ClearAudio();
        Achievements?.UnloadGame();
        Error?.Invoke(notice);
    }

    /// <summary>A copy of the running plugin game's console for a movie render (disposed by the caller).</summary>
    PluginConsoleCore MakePluginRenderCore(PlatformEntry platform, byte[] image, string fileName)
    {
        var core = new PluginConsoleCore(platform);
        try
        {
            core.Load(image, fileName, _pluginView ?? PluginSettings.Defaults(platform), _pluginBios, 48000);
            return core;
        }
        catch
        {
            core.Dispose();
            throw;
        }
    }

    /// <summary>A plugin platform's input frame from the host's: players 1 and 2 come from the sampler as standard-controller
    /// masks (pad bytes 0-1 and 2-3, InputResolver's plugin bits), each put on the plugin's port by the roles its buttons declared;
    /// byte 11 keeps the app's reset / power flags.</summary>
    static PortInput PluginFrame(PlatformEntry platform, in PortInput q)
    {
        Span<byte> f = stackalloc byte[PortInput.Size];
        int[] players = [q.Pad1 | q.Pad2 << 8, q.Pad3 | q.Pad4 << 8];
        var ports = platform.Layout?.Ports ?? [];
        for (int k = 0; k < Math.Min(ports.Count, players.Length); k++)
        {
            uint bits = platform.PortBitsFromStandard(k, players[k]);
            for (int i = 0; i < ports[k].Width; i++) f[ports[k].Offset + i] |= (byte)(bits >> (8 * i));
        }
        f[InputLayoutSpec.FlagsOffset] = (byte)((f[InputLayoutSpec.FlagsOffset] & ~(PortInput.FlagReset | PortInput.FlagPower)) | (q.Flags & (PortInput.FlagReset | PortInput.FlagPower)));
        return PortInput.ReadFrom(f);
    }

    void DisposePluginCores()
    {
        lock (_pluginCores)
        {
            foreach (var c in _pluginCores.Values) c.Dispose();
            _pluginCores.Clear();
        }
    }
}
