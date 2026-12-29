using NesCore.Systems;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// The Settings window's way in from the menus (docs/site/ux-audit.md, step 3 and the cleanup): File > Settings… (Ctrl+,), one
// "<system> settings…" item in Emulation at the running system's page, and View > Picture settings… at Video.
static partial class AppMenus
{
    /// <summary>The id of the Settings page of <paramref name="running"/>'s system (null: none runs, or it has no page).</summary>
    internal static string? SystemPageId(ConsoleSystem? running) =>
        running is { } r ? SettingsModel.Pages.FirstOrDefault(p => p.Systems != null && p.Systems.Contains(r))?.Id : null;

    /// <summary>A page's title by its id.</summary>
    static string PageTitle(string pageId) => SettingsModel.Pages.First(p => p.Id == pageId).Title;

    /// <summary>File &gt; Settings… (Ctrl+,): the Settings window at the running system's page, else the first.</summary>
    static MenuNode SettingsItem(AppCommands c) => new()
    {
        Text = "Se_ttings…", Click = () => c.Ui.ShowSettings(null), Shortcut = () => "Ctrl+OemComma",
        Description = "Every setting in one window, with a search; changes show at once, Cancel puts them back.",
    };

    /// <summary>Emulation &gt; "&lt;system&gt; settings…": the running system's page (with no game, or a system without a page: the first
    /// system's page).</summary>
    static MenuNode SystemSettingsItem(AppCommands c)
    {
        var h = c.Session.Host;
        ConsoleSystem? Running() => h.IsLoaded ? h.RunningSystem : null;
        string Page() => SystemPageId(Running()) ?? SettingsModel.Pages.First(p => p.Systems != null).Id;
        return new MenuNode
        {
            Text = "System se_ttings…",
            Label = () => SystemPageId(Running()) is { } id ? PageTitle(id).Replace("_", "__", StringComparison.Ordinal) + " se_ttings…" : "System se_ttings…",
            Click = () => c.Ui.ShowSettings(Page()),
            Description = "The running system's page of Settings: model, region, BIOS and its enhancements.",
        };
    }

    /// <summary>View &gt; Picture settings…: the Settings window at Video.</summary>
    static MenuNode PictureSettingsItem(AppCommands c) => new()
    {
        Text = "_Picture settings…", Click = () => c.Ui.ShowSettings("video"),
        Description = "Settings > Video: aspect, signal, filter, CRT look, frames, crop and palettes.",
    };
}
