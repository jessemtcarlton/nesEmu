using NesCore.Systems;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// Emulation's per-system settings menus (Run-ahead, Console revision, Vs. System DIP switches, Game Boy, Super NES, ... FM Towns,
// Platforms) and the Media menu's FDS BIOS, made from SystemMenusModel (shared with the Windows app's menus). Each is made
// again from the model whenever its parent menu opens, so the ticks and the reasons after a label follow the settings.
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

    /// <summary>Emulation &gt; Run-ahead (every system; after Speed, as in the Windows app).</summary>
    static MenuNode RunAheadMenu(AppCommands c)
    {
        var m = SystemModel(c);
        return SettingsSubmenu(m.RunAhead, null, staysOpen: true); // try the frames one after another
    }

    /// <summary>Emulation's per-system settings menus, in the Windows app's order, each shown for its systems only while a game runs.</summary>
    static IEnumerable<MenuNode> SystemMenus(AppCommands c)
    {
        var m = SystemModel(c);
        var h = c.Session.Host;
        yield return SettingsSubmenu(m.ConsoleRevision, SystemScope.Nes);
        yield return SettingsSubmenu(m.VsDipSwitches, SystemScope.Nes, staysOpen: true); // eight switches: set several in one go
        yield return SettingsSubmenu(m.GameBoy, SystemScope.GameBoy);
        yield return SettingsSubmenu(m.SuperNes, SystemScope.SuperNes);
        yield return SettingsSubmenu(m.GameBoyAdvance, SystemScope.GameBoyAdvance);
        yield return SettingsSubmenu(m.Sega8, SystemScope.Sega8);
        yield return SettingsSubmenu(m.VirtualBoy, SystemScope.VirtualBoy);
        yield return SettingsSubmenu(m.Glasses, SystemScope.Glasses);
        yield return SettingsSubmenu(m.PokemonMini, SystemScope.PokemonMini);
        yield return SettingsSubmenu(m.MegaDrive, SystemScope.MegaDrive);
        yield return SettingsSubmenu(m.PcEngine, SystemScope.PcEngine);
        yield return SettingsSubmenu(m.Sega32X, SystemScope.Sega32X);
        yield return SettingsSubmenu(m.SegaCd, SystemScope.SegaCd);
        yield return SettingsSubmenu(m.Commodore, SystemScope.Commodore);
        yield return SettingsSubmenu(m.Msx, SystemScope.Msx);
        yield return SettingsSubmenu(m.FmTowns, [ConsoleSystem.FmTowns]);
        // the running plugin platform's commands (its settings window is the Windows app's only, for now)
        yield return SettingsSubmenu(m.PlatformCommands, null, () => h.IsLoaded && Platforms.IsPlugin(h.RunningSystem));
    }

    /// <summary>Emulation &gt; Atari computers: model, video standard, OS and the original ROMs, and the family's enhancements.</summary>
    static MenuNode Atari8Menu(AppCommands c) => SettingsSubmenu(SystemModel(c).Atari8, SystemScope.Atari8);

    /// <summary>Media &gt; FDS BIOS (the Windows app's Disk &gt; FDS BIOS): Automatic, Built-in, Original disksys.rom only, From
    /// library, then Set disksys.rom.</summary>
    static MenuNode FdsBiosMenu(AppCommands c)
    {
        var m = SystemModel(c);
        return SettingsSubmenu(m.FdsBios, SystemScope.Nes);
    }
}
