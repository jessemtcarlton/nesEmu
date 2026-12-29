using Avalonia.Controls;
using NesCore.Inspect;
using NesCore.Systems;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// Tools > Cheats and RAM search, and the Debug menu's viewers, as the Windows app's: each viewer is offered when the running
// core has what it reads (NesCore.Inspect), and everything that changes or reads the game is off in hardcore mode.
static partial class AppMenus
{
    const string HardcoreOff = " - off in hardcore mode";
    const string NoGame = " - no game is running";

    /// <summary>The Tools menu's cheat and RAM search items.</summary>
    static IEnumerable<MenuNode> CheatTools(AppCommands c)
    {
        var host = c.Session.Host;
        yield return new MenuNode
        {
            Text = "_Cheats…", Click = () => c.Ui.ShowTool(ToolWindow.Cheats), Enabled = () => !host.Hardcore,
            DisabledReason = () => HardcoreOff, Description = CheatEditing.MenuTip,
        };
        yield return new MenuNode
        {
            Text = "_RAM search…", Click = () => c.Ui.ShowTool(ToolWindow.RamSearch), Enabled = () => !host.Hardcore && host.IsLoaded,
            DisabledReason = () => host.Hardcore ? HardcoreOff : NoGame, Description = "Find the memory address of a value (lives, time).",
        };
        yield return new MenuNode
        {
            Text = "_TAS editor…", Click = () => c.Ui.ShowTool(ToolWindow.Tas), Shortcut = () => MenuKey(c, Hotkey.TasEditor),
            Enabled = () => !host.Hardcore && host.IsLoaded && !host.MusicMode && host.Netplay == null,
            DisabledReason = () => host.Hardcore ? HardcoreOff : host.Netplay != null ? " - not during netplay" : host.MusicMode ? " - games only, not the music player" : NoGame,
            Description = "Edit a movie's input frame by frame, with markers, branches and undo.",
        };
        yield return new MenuNode { Text = "Chip _Studio…", Click = () => c.Ui.ShowTool(ToolWindow.ChipStudio), Description = ChipToolsModel.StudioMenuTip };
    }

    /// <summary>The Debug menu: the viewers that work on any system that has what they read.</summary>
    static MenuNode DebugMenu(AppCommands c)
    {
        var host = c.Session.Host;
        var debug = new MenuNode { Text = "_Debug" };
        debug.Items.Add(new MenuNode
        {
            Text = "_Debugger…", Click = () => c.Ui.ShowTool(ToolWindow.Debugger), Shortcut = () => "Ctrl+D",
            Visible = () => !host.IsLoaded || ToolWindows.Offered(ToolWindow.Debugger, host),
            Enabled = () => !host.Hardcore && host.IsLoaded && host.Netplay == null,
            DisabledReason = () => host.Hardcore ? HardcoreOff : host.Netplay != null ? " - not during netplay" : NoGame, Description = DebugToolsModel.DebuggerTip,
        });
        debug.Items.Add(new MenuNode
        {
            Text = "_Code/Data Logger…", Systems = SystemScope.Nes, Click = () => c.Ui.ShowTool(ToolWindow.Cdl),
            Enabled = () => !host.Hardcore && host.NesActive && host.Netplay == null,
            DisabledReason = () => host.Hardcore ? HardcoreOff : host.Netplay != null ? " - not during netplay" : NoGame, Description = DebugToolsModel.CdlTip,
        });
        debug.Items.Add(new MenuNode
        {
            Text = "_Memory viewer", Click = () => c.Ui.ShowTool(ToolWindow.Memory), Enabled = () => !host.Hardcore && host.IsLoaded,
            DisabledReason = () => host.Hardcore ? HardcoreOff : NoGame, Description = "View and edit the console's memory.",
        });
        debug.Items.Add(new MenuNode
        {
            Text = "_Pattern tables & sprites", Click = () => c.Ui.ShowTool(ToolWindow.Tiles), Enabled = () => host.IsLoaded, DisabledReason = () => NoGame,
            Visible = () => !host.IsLoaded || ToolWindows.Offered(ToolWindow.Tiles, host), Description = "Tiles, palettes and sprites.",
        });
        debug.Items.Add(new MenuNode
        {
            Text = "_Nametable (background) viewer", Click = () => c.Ui.ShowTool(ToolWindow.Layers), Enabled = () => host.IsLoaded, DisabledReason = () => NoGame,
            Visible = () => !host.IsLoaded || ToolWindows.Offered(ToolWindow.Layers, host), Description = "The background maps and the scroll position.",
        });
        debug.Items.Add(new MenuNode
        {
            Text = "CPU / PPU _Status", Systems = SystemScope.Nes, Click = () => c.Ui.ShowTool(ToolWindow.Status), Enabled = () => host.NesActive,
            DisabledReason = () => NoGame, Description = DebugToolsModel.StatusTip,
        });
        debug.Items.Add(new MenuNode
        {
            Text = "_Audio viewer", Click = () => c.Ui.ShowTool(ToolWindow.Audio), Enabled = () => host.IsLoaded, DisabledReason = () => NoGame,
            Visible = () => !host.IsLoaded || ToolWindows.Offered(ToolWindow.Audio, host), Description = DebugToolsModel.AudioTip,
        });
        debug.Items.Add(new MenuNode
        {
            Text = "C_hip Debugger", Click = () => c.Ui.ShowTool(ToolWindow.ChipDebugger), Enabled = () => host.IsLoaded, DisabledReason = () => NoGame,
            Visible = () => !host.IsLoaded || ToolWindows.Offered(ToolWindow.ChipDebugger, host), Description = ChipToolsModel.DebuggerMenuTip,
        });
        // the IDE items (IdeToolsModel, shared with the Windows app): the debug servers and strict-hardware mode
        var settings = c.Session.Settings;
        string Refused() => host.Hardcore ? HardcoreOff : " - not during netplay";
        bool Allowed() => !host.Hardcore && host.Netplay == null;
        debug.Items.Add(MenuNode.Separator());
        debug.Items.Add(new MenuNode
        {
            Text = "_IDE debug server", Label = () => IdeToolsModel.DapText(host, settings).Replace('&', '_'), Checked = () => host.DapPort != 0,
            Click = () => c.Ui.Status(IdeToolsModel.ToggleDap(host, settings)), Enabled = () => host.DapPort != 0 || Allowed(), DisabledReason = Refused,
            Description = IdeToolsModel.DapTip,
        });
        debug.Items.Add(new MenuNode
        {
            Text = "_GDB server", Label = () => IdeToolsModel.GdbText(host, settings).Replace('&', '_'), Checked = () => host.GdbPort != 0,
            Click = () => c.Ui.Status(IdeToolsModel.ToggleGdb(host, settings)), Enabled = () => host.GdbPort != 0 || Allowed(), DisabledReason = Refused,
            Description = IdeToolsModel.GdbTip,
        });
        debug.Items.Add(new MenuNode
        {
            Text = "_Strict hardware mode", Checked = () => host.StrictMode, Click = () => c.Ui.Status(IdeToolsModel.SetStrict(host, settings, !host.StrictMode)),
            Enabled = () => host.StrictMode || Allowed(), DisabledReason = Refused, Description = IdeToolsModel.StrictTip,
        });
        debug.Items.Add(new MenuNode
        {
            Text = "Strict hardware _warnings & profiler…", Click = () => c.Ui.ShowTool(ToolWindow.Strict), Enabled = Allowed, DisabledReason = Refused,
            Description = IdeToolsModel.WindowTip,
        });
        return debug;
    }
}

/// <summary>Makes the tool windows (the app and the selftest share it), and says which the running core offers.</summary>
static class ToolWindows
{
    /// <summary>The running core has what the window reads.</summary>
    public static bool Offered(ToolWindow tool, EmulatorHost host) => tool switch
    {
        ToolWindow.Cheats => true, // every system (the window says when there is no game)
        ToolWindow.Tas => host.IsLoaded && !host.MusicMode,
        ToolWindow.Tiles => InspectTarget.Of(host.Core) is ISpriteInspector and ITileInspector and IPaletteInspector,
        ToolWindow.Layers => InspectTarget.Of(host.Core) is ILayerInspector,
        ToolWindow.Debugger => host.NesActive || NesCore.Inspect.Cpu.CpuDebugOwner.DebuggerOf(host.Core) != null,
        ToolWindow.Cdl => host.NesActive || NesEmu.DebugToolsModel.CpuCanLog(host.Core),
        ToolWindow.Status => host.NesActive,
        ToolWindow.Audio => InspectTarget.Of(host.Core) is ISoundInspector,
        ToolWindow.ChipDebugger => host.IsLoaded && MusicCore.Studio.LiveChips.Find(host.Core).Count > 0,
        ToolWindow.ChipStudio or ToolWindow.Strict or ToolWindow.Lua => true,
        _ => host.IsLoaded,
    };

    /// <summary>The feature's name for the hardcore refusal; null when hardcore mode allows it.</summary>
    public static string? HardcoreName(ToolWindow tool) => tool switch
    {
        ToolWindow.Cheats => "Cheats",
        ToolWindow.RamSearch => "RAM search",
        ToolWindow.Memory => "The memory viewer",
        ToolWindow.Tas => "The TAS editor",
        ToolWindow.Debugger => "The debugger",
        ToolWindow.Cdl => "The code/data logger",
        ToolWindow.Strict => "Strict hardware mode",
        ToolWindow.Lua => "Lua scripting",
        _ => null,
    };

    /// <summary>A new window for <paramref name="tool"/>.</summary>
    public static Window Create(ToolWindow tool, AppSession session, IAppUi ui) => tool switch
    {
        ToolWindow.Tas => new TasEditorWindow(session, ui),
        ToolWindow.Cheats => new CheatsWindow(session.Host, ui),
        ToolWindow.RamSearch => new RamSearchWindow(session.Host),
        ToolWindow.Memory => new MemoryWindow(session.Host),
        ToolWindow.Tiles => new TilesWindow(session.Host),
        ToolWindow.Debugger when session.Host.NesActive => new NesDebuggerWindow(session.Host, ui),
        ToolWindow.Debugger => new CpuDebuggerWindow(session.Host, ui),
        ToolWindow.Cdl when session.Host.NesActive => new CdlWindow(session.Host, ui),
        ToolWindow.Cdl => new CpuCdlWindow(session.Host, ui),
        ToolWindow.Status => new StatusWindow(session.Host),
        ToolWindow.Audio => new AudioViewerWindow(session.Host),
        ToolWindow.ChipDebugger => new ChipDebuggerWindow(session.Host, ui, session.Platform.ToolAudio),
        ToolWindow.Strict => new StrictWindow(session.Host, session.Settings),
        ToolWindow.Lua => new LuaWindow(session.Host, session.Settings, ui),
        ToolWindow.ChipStudio => new ChipStudioWindow(ui, session.Platform.ToolAudio, session.Settings.NoSave),
        _ => new LayersViewerWindow(session.Host),
    };
}
