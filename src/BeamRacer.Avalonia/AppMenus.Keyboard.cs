using NesCore.Systems;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// The Input menu's keyboard items (a computer's keyboard capture, symbolic typing, paste and stop typing; the Family BASIC
// keyboard mode and tape), autofire / autohold and Emulation > Frame rewind, as the Windows app's MainForm.Keyboard.cs,
// .FamilyBasic.cs and .Tas.cs, from the shared KeyboardMenuModel's texts.
static partial class AppMenus
{
    /// <summary>A shared text's &amp; access keys as Avalonia's _ (a literal _ doubled, a name's own &amp;&amp; a single &amp;).</summary>
    static string Access(string t) =>
        t.Replace("_", "__", StringComparison.Ordinal).Replace("&&", "\0", StringComparison.Ordinal).Replace('&', '_').Replace("\0", "&", StringComparison.Ordinal);

    /// <summary>Input: keyboard capture, symbolic typing, Paste text, Stop typing; shown with no game loaded and while a system
    /// with a keyboard runs.</summary>
    static IEnumerable<MenuNode> KeyboardMenuItems(AppCommands c)
    {
        var h = c.Session.Host;
        bool Shows() => KeyboardMenuModel.ComputerItemsShow(h);
        bool Kb() => h.HasKeyboard;
        yield return new MenuNode
        {
            Text = Access(KeyboardMenuModel.CaptureText), Visible = Shows, Checked = () => h.KeyboardCapture, Click = c.ToggleKeyboardCapture,
            Enabled = Kb, DisabledReason = () => KeyboardMenuModel.NoKeyboardReason, Description = KeyboardMenuModel.CaptureTip,
            Shortcut = () => KeyboardMenuModel.CaptureHotkeyText(c.Session.Map) is { Length: > 0 } k ? k : null,
        };
        // a setting that stays with the keyboard's items (also Settings > Input); it can be made before a computer game runs
        yield return new MenuNode
        {
            Text = Access(KeyboardMenuModel.SymbolicText), Visible = Shows, Checked = () => c.Session.Settings.KeyboardSymbolic,
            Click = c.ToggleSymbolicKeyboard, Description = KeyboardMenuModel.SymbolicTip,
        };
        yield return new MenuNode
        {
            Text = Access(KeyboardMenuModel.PasteText), Visible = Shows, Click = () => _ = c.PasteToMachine(), Enabled = Kb,
            DisabledReason = () => KeyboardMenuModel.NoKeyboardReason, Description = KeyboardMenuModel.PasteTip, Shortcut = () => MenuKey(c, Hotkey.PasteText),
        };
        yield return new MenuNode
        {
            Text = Access(KeyboardMenuModel.StopText), Visible = Shows, Click = c.StopTyping, Enabled = () => h.Keyboard.Typer.Busy,
            DisabledReason = () => KeyboardMenuModel.NotTypingReason, Description = KeyboardMenuModel.StopTip,
        };
    }

    /// <summary>Input (NES): Family BASIC keyboard mode and the Family BASIC tape submenu.</summary>
    static IEnumerable<MenuNode> FamilyBasicItems(AppCommands c)
    {
        var h = c.Session.Host;
        yield return new MenuNode
        {
            Text = Access(KeyboardMenuModel.ModeText), Systems = SystemScope.Nes, Checked = () => h.Input.KeyboardMode, Click = c.ToggleKeyboardMode,
            Enabled = () => KeyboardMenuModel.ModeEnabled(h), DisabledReason = () => KeyboardMenuModel.NoFamilyKeyboardReason,
            Description = KeyboardMenuModel.ModeTip, Shortcut = () => MenuKey(c, Hotkey.ToggleFamilyKeyboard),
        };
        string Reason(string state) => KeyboardMenuModel.TapeReason(h, state);
        yield return new MenuNode
        {
            Text = Access(KeyboardMenuModel.TapeMenuText), Systems = SystemScope.Nes, Description = KeyboardMenuModel.TapeMenuTip,
            Items =
            {
                new MenuNode { Text = Access(KeyboardMenuModel.TapeLoadText), Click = () => _ = c.LoadTape(), Enabled = () => KeyboardMenuModel.CanLoadTape(h),
                    DisabledReason = () => Reason(KeyboardMenuModel.RecordingState) },
                MenuNode.Separator(),
                new MenuNode { Text = Access(KeyboardMenuModel.TapePlayText), Click = c.PlayTape, Enabled = () => KeyboardMenuModel.CanPlayTape(h),
                    DisabledReason = () => Reason(KeyboardMenuModel.TapeWaits(h)) },
                new MenuNode { Text = Access(KeyboardMenuModel.TapeStopText), Click = c.StopTape, Enabled = () => KeyboardMenuModel.CanStopTape(h),
                    DisabledReason = () => Reason(KeyboardMenuModel.StoppedState) },
                new MenuNode { Text = Access(KeyboardMenuModel.TapeRewindText), Click = c.RewindTape, Enabled = () => KeyboardMenuModel.CanRewindTape(h),
                    DisabledReason = () => Reason(KeyboardMenuModel.TapeWaits(h)) },
                MenuNode.Separator(),
                new MenuNode { Text = Access(KeyboardMenuModel.TapeRecordText), Click = () => _ = c.RecordTape(), Enabled = () => KeyboardMenuModel.CanRecordTape(h),
                    DisabledReason = () => Reason(KeyboardMenuModel.RecordingState) },
            },
        };
    }

    /// <summary>Input &gt; Autofire / autohold (TAS): made again each time the Input menu opens, so the ticks follow the host.</summary>
    static MenuNode AutofireMenu(AppCommands c)
    {
        List<MediaMenuItem> Now() => KeyboardMenuModel.AutoItems(c.Session.Host, c.Ui.Status);
        return new MenuNode
        {
            Text = Access(KeyboardMenuModel.AutoMenuText), Description = KeyboardMenuModel.AutoMenuTip, StaysOpen = true,
            // the items read the model again for their text and tick: the list stays open on a button and follows each click
            Dynamic = () => Now().Select((it, i) => LiveNode(it, [i], Now)),
        };
    }

    /// <summary>An item of a shared model that is made again on each read (<paramref name="now"/>), found by its place
    /// <paramref name="path"/>: its text, tick and enabled state follow the model while its list stays open.</summary>
    static MenuNode LiveNode(MediaMenuItem it, int[] path, Func<List<MediaMenuItem>> now)
    {
        if (it.IsSeparator) return MenuNode.Separator();
        MediaMenuItem? Find()
        {
            IReadOnlyList<MediaMenuItem>? list = now();
            MediaMenuItem? found = null;
            foreach (int i in path)
            {
                if (list == null || i >= list.Count) return null;
                found = list[i];
                list = found.Items;
            }
            return found;
        }
        bool leaf = it.Items == null;
        var n = new MenuNode
        {
            Text = Access(it.Text), Label = () => Access(Find()?.Text ?? it.Text), Enabled = () => Find()?.Enabled ?? false,
            Checked = leaf && it.Click != null ? () => Find()?.Checked ?? false : null,
            Click = it.Click == null ? null : () => Find()?.Click?.Invoke(),
        };
        if (it.Items != null)
            for (int i = 0; i < it.Items.Count; i++) n.Items.Add(LiveNode(it.Items[i], [.. path, i], now));
        return n;
    }

    /// <summary>Emulation &gt; Frame rewind (step back one frame), its hotkey shown beside it; off in hardcore mode.</summary>
    static MenuNode FrameRewindItem(AppCommands c)
    {
        var h = c.Session.Host;
        return new MenuNode
        {
            Text = Access(KeyboardMenuModel.FrameRewindText), Click = () => c.FrameRewindPressed(true), Enabled = () => h.IsLoaded && !h.Hardcore,
            DisabledReason = () => h.Hardcore ? HardcoreOff : NoGame, Shortcut = () => MenuKey(c, Hotkey.FrameRewind), Description = KeyboardMenuModel.FrameRewindTip,
        };
    }
}
