namespace NesEmu;

// Emulation's per-system settings menus (Run-ahead, Console revision, Game Boy, Super NES, ... Atari computers) and the Disk
// menu's FDS BIOS, made from the shared SystemMenusModel (src/BeamRacer.Host), which the cross-platform app's menus use too, so
// one copy of their texts and of what each choice does serves both desktop apps (docs/AVALONIA.md, milestone 5). Each menu is
// made again from the model whenever it opens, so the ticks, the reasons after a label and the overclock's percent follow the
// settings. The dialogs the model asks for are this window's (SystemMenusUi); they return at once, so the model's tasks finish
// before the click returns.
public sealed partial class MainForm
{
    SystemMenusModel? _systemModel;

    /// <summary>The shared per-system menus over this window's settings and host.</summary>
    internal SystemMenusModel SystemModel => _systemModel ??= new SystemMenusModel(_settings, Host, new SystemMenusUi(this));

    /// <summary>The window's dialogs and status line for <see cref="SystemMenusModel"/> (modal, so every task is already done when
    /// it is returned). <paramref name="owner"/>: the window the dialogs belong to when it is open (the Settings window), else the
    /// main window.</summary>
    sealed class SystemMenusUi(MainForm form, Func<Form?>? owner = null) : SystemMenusModel.IUi
    {
        IWin32Window Owner => owner?.Invoke() ?? (IWin32Window)form;

        public void Status(string text) => form._statusLabel.Text = text;

        public void Warn(string title, string text) => MessageBox.Show(Owner, text, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);

        public Task<bool> Ask(string title, string text) =>
            Task.FromResult(MessageBox.Show(Owner, text, title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes);

        public Task<string?> PickFile(string title, IReadOnlyList<(string Name, string[] Patterns)> types)
        {
            using var dlg = new OpenFileDialog { Title = title, Filter = Filter(types) };
            return Task.FromResult(dlg.ShowDialog(Owner) == DialogResult.OK ? dlg.FileName : null);
        }

        public Task<IReadOnlyList<string>?> PickFiles(string title, IReadOnlyList<(string Name, string[] Patterns)> types)
        {
            using var dlg = new OpenFileDialog { Title = title, Filter = Filter(types), Multiselect = true };
            return Task.FromResult<IReadOnlyList<string>?>(dlg.ShowDialog(Owner) == DialogResult.OK ? dlg.FileNames : null);
        }

        public void SystemChanged() => form.UpdateSystemUi();

        public void RefreshPointer() => form.RefreshPointerDevice();

        public string HotkeyText(Hotkey hotkey) => form._inputMap.HotkeyText(hotkey);

        /// <summary>An open dialog's filter: "Name (*.a;*.b)|*.a;*.b" for each type ("All files" as "*.*").</summary>
        static string Filter(IReadOnlyList<(string Name, string[] Patterns)> types) => string.Join("|", types.Select(t =>
        {
            string p = string.Join(";", t.Patterns.Select(x => x == "*" ? "*.*" : x));
            return $"{t.Name} ({p})|{p}";
        }));
    }

    /// <summary>The mouse aims a light gun: the NES Zapper when the NES's input setup has one, the Light Phaser in a Master System
    /// game when it is plugged in (Emulation &gt; Master System / Game Gear).</summary>
    void RefreshPointerDevice() => _display.RefreshPointer(); // the shared rule: NesEmu.PointerDevices.Refresh

    /// <summary>A model item as a menu item, its submenu too (a separator for a separator).</summary>
    static ToolStripItem ToolItemOf(SettingsMenuItem it)
    {
        if (it.IsSeparator) return new ToolStripSeparator();
        var m = new ToolStripMenuItem(it.Text) { Checked = it.Checked, Enabled = it.Enabled, ToolTipText = it.Tip };
        if (it.Click is { } click) m.Click += (_, _) => click();
        if (it.Items != null) foreach (var sub in it.Items) m.DropDownItems.Add(ToolItemOf(sub));
        return m;
    }

    /// <summary>A submenu made from <paramref name="build"/>, made again each time it opens. <paramref name="appItems"/> go where the
    /// model puts <see cref="SettingsMenuItem.AppItems"/> (the same items each time: they keep their own handlers).</summary>
    ToolStripMenuItem ModelMenu(Func<SettingsMenuItem> build, IReadOnlyList<ToolStripItem>? appItems = null)
    {
        var first = build();
        var menu = new ToolStripMenuItem(first.Text) { ToolTipText = first.Tip };
        void Fill(SettingsMenuItem now)
        {
            var old = menu.DropDownItems.Cast<ToolStripItem>().ToList();
            menu.DropDownItems.Clear();
            foreach (var it in old) if (appItems == null || !appItems.Contains(it)) it.Dispose();
            foreach (var it in now.Items ?? [])
            {
                if (ReferenceEquals(it, SettingsMenuItem.AppItems)) { if (appItems != null) foreach (var a in appItems) menu.DropDownItems.Add(a); }
                else menu.DropDownItems.Add(ToolItemOf(it));
            }
        }
        Fill(first);
        menu.DropDownOpening += (_, _) => Fill(build());
        return menu;
    }

    /// <summary>Emulation &gt; Run-ahead: stays open on a choice (MenuStaysOpen.cs); the ticks follow from a fresh copy of the model's list.</summary>
    ToolStripMenuItem BuildRunAheadMenu()
    {
        var menu = ModelMenu(SystemModel.RunAhead);
        return MenuStaysOpen.Apply(menu, () =>
        {
            using var fresh = (ToolStripMenuItem)ToolItemOf(SystemModel.RunAhead());
            MenuStaysOpen.CopyState(menu.DropDownItems, fresh.DropDownItems);
        });
    }

    /// <summary>Asks for a missing BIOS while a game opens (the model's question, then its file dialog); true when one was set.</summary>
    static bool Answered(Task<bool> asked) => asked.IsCompletedSuccessfully && asked.Result; // the window's dialogs are modal: done already

    bool LocateBios(bool required) => Answered(SystemModel.LocateFdsBios(required));
    bool LocateGbaBios(bool required) => Answered(SystemModel.LocateGbaBios(required));
    bool LocateAddOnBios(SnesCore.SnesAddOn addOn, bool required) => Answered(SystemModel.LocateAddOnBios(addOn, required));
    bool LocatePmBios(bool required) => Answered(SystemModel.LocatePmBios(required));
    bool LocateMarsBios(bool required) => Answered(SystemModel.LocateMarsBios(required));
    bool LocateMcdBios(bool required, string? why) => Answered(SystemModel.LocateMcdBios(required, why));
    bool LocatePs1Bios(string why) => Answered(SystemModel.LocatePs1Bios(why));
    bool LocateSaturnBios(string why) => Answered(SystemModel.LocateSaturnBios(why));
}
