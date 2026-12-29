using System.Reflection;

namespace NesCore.Help;

/// <summary>
/// Context help: the page and heading each window, tab and screen opens with F1 (desktop) or its Help button (Android), in one
/// place for the apps. Each app's map from its windows to these names is its ContextHelp file (src/NesEmu/ContextHelp.cs,
/// src/BeamRacer.Avalonia/ContextHelp.cs, src/NesAndroid/HelpActivity.cs). helptest checks that every target is a page of the
/// help with that heading.
/// </summary>
public static class HelpTopics
{
    // ---------------------------------------------------------------- both apps
    public const string Contents = "manual/index.md";
    public const string Achievements = "manual/achievements.md#the-achievements-window";
    public const string AchievementsLogin = "manual/achievements.md#logging-in";
    public const string Cheats = "tools/cheat-codes.md#entering-a-code-desktop";
    public const string CheatDatabase = "tools/cheat-codes.md#the-cheat-database";
    public const string RamSearch = "tools/ram-search.md#the-window-piece-by-piece-desktop";
    public const string Debugger = "tools/debugger.md#the-debugger-window";
    public const string CpuDebugger = "tools/debugger.md#the-processor-debugger-systems-other-than-the-nes";
    public const string CodeDataLogger = "tools/debugger.md#codedata-logger";
    public const string MemoryViewer = "tools/debugger.md#memory-viewer";
    public const string Viewers = "tools/viewers.md#what-the-viewers-do";
    public const string PpuViewers = "tools/debugger.md#ppu-and-other-viewers";
    public const string LuaEditor = "lua/editor.md#desktop";
    public const string LuaCanvas = "lua/canvas.md#canvases";
    public const string TasEditor = "tools/tas-editor.md#the-window";
    public const string NsfPlayer = "manual/nsf-player.md#desktop-controls";
    public const string MusicPlayer = "manual/music-player.md#desktop-controls";

    // ---------------------------------------------------------------- desktop windows and dialogs
    public const string ControllersPlayers = "manual/controls.md#players";
    public const string ControllersButtons = "manual/controls.md#buttons";
    public const string ControllersHotkeys = "manual/hotkeys.md#desktop-hotkeys";
    public const string ControllersKeyboard = "manual/controls.md#computer-keyboards";
    public const string Library = "manual/library.md#desktop-the-library-window";
    public const string LibrarySystems = "manual/library.md#the-systems-view";
    public const string NetplayHost = "manual/netplay.md#hosting-desktop";
    public const string NetplayJoin = "manual/netplay.md#joining-desktop";
    public const string NetplayStatistics = "tools/netplay.md#the-statistics-window";
    public const string RenderVideo = "manual/recording.md#render-a-movie-to-video";
    public const string Display = "manual/settings.md#display-settings";
    public const string NtscAdjust = "manual/settings.md#ntsc-adjust";
    public const string Tilt = "manual/settings.md#tilt-controls";
    public const string VsDipSwitches = "manual/settings.md#vs-system-dip-switches";
    public const string PlatformSettings = "manual/settings.md#plugin-platform-settings";
    public const string Plugins = "manual/settings.md#plugins";
    public const string Vr = "manual/vr.md";
    /// <summary>The Settings window's page of the manual: one heading per page of the window, named as the page.</summary>
    public const string SettingsWindow = "manual/settings-window.md";

    /// <summary>A page of the Settings window, by its title ("Video", "Game Boy"): its heading on <see cref="SettingsWindow"/>'s
    /// page (helptest checks every page of the window's model).</summary>
    public static string SettingsPage(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        return SettingsWindow + "#" + HelpAnchors.Slug(title);
    }

    // ---------------------------------------------------------------- the cross-platform app's windows
    public const string CrossPlatform = "manual/installing.md#linux-and-macos-preview";

    // ---------------------------------------------------------------- Android screens
    public const string AndroidMenu = "manual/menus-android.md";
    /// <summary>The Android Settings screen: the Settings window's manual page, its Android section (each page's Help opens
    /// <see cref="SettingsPage"/>).</summary>
    public const string AndroidSettings = SettingsWindow + "#on-android";
    public const string AndroidControllers = "manual/controls.md#android-controller-setup";
    public const string AndroidNetplay = "manual/netplay.md#android";
    public const string AndroidCheats = "tools/cheat-codes.md#entering-a-code-android";
    public const string AndroidAchievements = "manual/achievements.md";
    public const string AndroidLibrary = "manual/library.md#android-the-library-screen";
    public const string AndroidDebugger = "tools/debugger.md#android";
    public const string AndroidChipStudio = "tools/chip-studio.md#android";
    public const string AndroidStrict = "tools/ide-debugging.md#android-strict-mode-and-the-profiler";
    public const string AndroidLua = "lua/editor.md#android";
    public const string AndroidTv = "manual/tv.md";

    /// <summary>Every topic by its name (helptest).</summary>
    public static IReadOnlyList<(string Name, string Target)> All { get; } =
        typeof(HelpTopics).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (f.Name, (string)f.GetRawConstantValue()!)).ToList();
}
