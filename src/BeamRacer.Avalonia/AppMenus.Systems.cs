using NesCore.Systems;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// Emulation's plugin platform commands, made from SystemMenusModel (shared with the Windows app's menus) again whenever their
// parent menu opens, and, for one release, an entry in place of each per-system settings submenu that moved into the Settings
// window (whose system pages are the same model's items: SettingsModel).
static partial class AppMenus
{
    /// <summary>The model's &amp; before an access key as Avalonia's _ (a name's own _ doubled, its doubled &amp; single).</summary>
    static string AccessKeys(string t) =>
        t.Replace("_", "__", StringComparison.Ordinal).Replace("&&", "\0", StringComparison.Ordinal).Replace('&', '_').Replace("\0", "&", StringComparison.Ordinal);

    /// <summary>The window's dialogs and status line for the model.</summary>
    sealed class SystemMenusUi(AppCommands c) : SystemMenusModel.IUi
    {
        public void Status(string text) => c.Ui.Status(text);
        public void Warn(string title, string text) => c.Ui.Warn(title, text);
        public Task<bool> Ask(string title, string text) => c.Ui.Ask(title, text);
        public Task<string?> PickFile(string title, IReadOnlyList<(string Name, string[] Patterns)> types) => c.Ui.PickFile(title, types, null);
        // one file at a time here (IAppUi picks one): the 32X's status line says which of the three are still missing
        public async Task<IReadOnlyList<string>?> PickFiles(string title, IReadOnlyList<(string Name, string[] Patterns)> types) =>
            await c.Ui.PickFile(title, types, null).ConfigureAwait(true) is { } file ? new[] { file } : null;
        // the menus follow the running system by themselves (MainWindow's timer); the pointer's device may change with the console
        public void SystemChanged() => c.RefreshPointer();
        public void RefreshPointer() => c.RefreshPointer();
        public string HotkeyText(Hotkey hotkey) => c.Session.Map.HotkeyText(hotkey);
    }

    internal static SystemMenusModel SystemModel(AppCommands c) => new(c.Session.Settings, c.Session.Host, new SystemMenusUi(c));

    /// <summary>A model item and its submenu as menu nodes.</summary>
    static MenuNode SettingsNode(SettingsMenuItem it)
    {
        if (it.IsSeparator) return MenuNode.Separator();
        bool on = it.Checked, enabled = it.Enabled;
        var n = new MenuNode { Text = AccessKeys(it.Text), Click = it.Click, Checked = on ? () => true : null, Enabled = () => enabled, Description = it.Tip };
        if (it.Items != null) foreach (var sub in it.Items) n.Items.Add(SettingsNode(sub));
        return n;
    }

    /// <summary>A submenu made again from the model each time its parent opens (its label and enabled state too: a reason after the
    /// label, the overclock's percent), shown for <paramref name="systems"/> (null = every system) while <paramref name="visible"/>.</summary>
    static MenuNode SettingsSubmenu(Func<SettingsMenuItem> build, ConsoleSystem[]? systems, Func<bool>? visible = null, bool staysOpen = false)
    {
        var now = build();
        return new MenuNode
        {
            Text = AccessKeys(now.Text), Systems = systems, Visible = visible, Description = now.Tip, StaysOpen = staysOpen,
            // MenuBuilder fills the items before it reads the label and the enabled state, so both come from the same build
            Dynamic = () => { now = build(); return (now.Items ?? Array.Empty<SettingsMenuItem>()).Select(SettingsNode).ToList(); },
            Label = () => AccessKeys(now.Text),
            Enabled = () => now.Enabled,
        };
    }

    /// <summary>The running plugin platform's commands in Emulation (its settings window is the Windows app's only, for now).</summary>
    static IEnumerable<MenuNode> SystemMenus(AppCommands c)
    {
        var m = SystemModel(c);
        var h = c.Session.Host;
        yield return SettingsSubmenu(m.PlatformCommands, null, () => h.IsLoaded && Platforms.IsPlugin(h.RunningSystem));
    }

    /// <summary>For one release, the per-system submenus that moved into the Settings window, each where it was and shown for its
    /// systems as before, opening the system's page (the 3-D glasses: Video).</summary>
    static IEnumerable<MenuNode> MovedSystemMenus(AppCommands c)
    {
        var m = SystemModel(c);
        // the submenu's own label, without the reason a greyed one carries after " - "
        static string Label(SettingsMenuItem it)
        {
            string t = AccessKeys(it.Text);
            int at = t.IndexOf(" - ", StringComparison.Ordinal);
            return at > 0 ? t[..at] : t;
        }
        MenuNode From(Func<SettingsMenuItem> build, string page, ConsoleSystem[] systems) => Moved(c, Label(build()), page, systems);
        yield return Moved(c, "NES: emulate OAM corruption", "nes", SystemScope.Nes);
        yield return From(m.FdsBios, "nes", SystemScope.Nes);
        yield return From(m.ConsoleRevision, "nes", SystemScope.Nes);
        yield return From(m.VsDipSwitches, "nes", SystemScope.Nes);
        yield return From(m.GameBoy, "gameboy", SystemScope.GameBoy);
        yield return From(m.SuperNes, "snes", SystemScope.SuperNes);
        yield return From(m.GameBoyAdvance, "gba", SystemScope.GameBoyAdvance);
        yield return From(m.Sega8, "sega8", SystemScope.Sega8);
        yield return From(m.VirtualBoy, "virtualboy", SystemScope.VirtualBoy);
        yield return From(m.Glasses, "video", SystemScope.Glasses);
        yield return From(m.PokemonMini, "pokemonmini", SystemScope.PokemonMini);
        yield return From(m.MegaDrive, "megadrive", SystemScope.MegaDrive);
        yield return From(m.PcEngine, "pcengine", SystemScope.PcEngine);
        yield return From(m.Sega32X, "32x", SystemScope.Sega32X);
        yield return From(m.SegaCd, "segacd", SystemScope.SegaCd);
        yield return From(m.Commodore, "commodore", SystemScope.Commodore);
        yield return From(m.Msx, "msx", SystemScope.Msx);
        yield return From(m.FmTowns, "towns", [ConsoleSystem.FmTowns]);
        yield return Moved(c, "Game & Watch: _artwork folder", "gameandwatch", SystemScope.GameAndWatch);
        yield return From(m.Atari8, "atari8", SystemScope.Atari8);
    }
}
