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
            Text = "_Cheats…", Systems = SystemScope.Nes, Click = () => c.Ui.ShowTool(ToolWindow.Cheats), Enabled = () => !host.Hardcore,
            DisabledReason = () => HardcoreOff, Description = "Game Genie and RAM codes for this game.",
        };
        yield return new MenuNode
        {
            Text = "_RAM search…", Click = () => c.Ui.ShowTool(ToolWindow.RamSearch), Enabled = () => !host.Hardcore && host.IsLoaded,
            DisabledReason = () => host.Hardcore ? HardcoreOff : NoGame, Description = "Find the memory address of a value (lives, time).",
        };
    }

    /// <summary>The Debug menu: the viewers that work on any system that has what they read.</summary>
    static MenuNode DebugMenu(AppCommands c)
    {
        var host = c.Session.Host;
        var debug = new MenuNode { Text = "_Debug" };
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
        return debug;
    }
}

/// <summary>Makes the tool windows (the app and the selftest share it), and says which the running core offers.</summary>
static class ToolWindows
{
    /// <summary>The running core has what the window reads.</summary>
    public static bool Offered(ToolWindow tool, EmulatorHost host) => tool switch
    {
        ToolWindow.Cheats => host.NesActive,
        ToolWindow.Tiles => host.Core is ISpriteInspector and ITileInspector and IPaletteInspector,
        ToolWindow.Layers => host.Core is ILayerInspector,
        _ => host.IsLoaded,
    };

    /// <summary>The feature's name for the hardcore refusal; null when hardcore mode allows it.</summary>
    public static string? HardcoreName(ToolWindow tool) => tool switch
    {
        ToolWindow.Cheats => "Cheats",
        ToolWindow.RamSearch => "RAM search",
        ToolWindow.Memory => "The memory viewer",
        _ => null,
    };

    /// <summary>A new window for <paramref name="tool"/>.</summary>
    public static Window Create(ToolWindow tool, EmulatorHost host, IAppUi ui) => tool switch
    {
        ToolWindow.Cheats => new CheatsWindow(host, ui),
        ToolWindow.RamSearch => new RamSearchWindow(host),
        ToolWindow.Memory => new MemoryWindow(host),
        ToolWindow.Tiles => new TilesWindow(host),
        _ => new LayersViewerWindow(host),
    };
}
