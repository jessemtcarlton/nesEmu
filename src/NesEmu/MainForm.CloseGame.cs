using System.Globalization;
using NesCore;

namespace NesEmu;

// File > Close game (Ctrl+W, the CloseGame hotkey) and File > Auto states: the "on close" auto state and the periodic autosaves
// (EmulatorHost.Close.cs, NesCore.AutoStates), loading them, their settings, and "Resume where you left off" when a game opens.
public sealed partial class MainForm
{
    readonly ToolStripMenuItem _closeGameItem = new("&Close game");
    readonly ToolStripMenuItem _autoMenu = new("&Auto states");

    /// <summary>Selftest: answers the "Resume where you left off?" question instead of a dialog (null: ask the user).</summary>
    internal Func<bool>? ResumeAnswer;

    /// <summary>Adds Close game and the Auto states menu to File (after Load State), and applies the settings to the host.</summary>
    void BuildCloseGameItems(ToolStripMenuItem file, int closeAt)
    {
        Host.AutoStateOnClose = _settings.AutoStateOnClose;
        Host.AutoSave.IntervalMinutes = Array.IndexOf(AutoStates.IntervalChoices, _settings.AutoSaveMinutes) >= 0 ? _settings.AutoSaveMinutes : AutoStates.DefaultIntervalMinutes;
        _closeGameItem.Click += (_, _) => CloseGame(true);
        file.DropDownItems.Insert(closeAt, _closeGameItem);
        _autoMenu.DropDownOpening += (_, _) => RebuildAutoMenu();
        _autoMenu.DropDownItems.Add(new ToolStripMenuItem("(none)") { Enabled = false });
        file.DropDownOpening += (_, _) => { _closeGameItem.Enabled = Host.IsLoaded; };
    }

    /// <summary>File &gt; Auto states: this game's auto states (newest first, with the time each was written), then where their settings went.</summary>
    void RebuildAutoMenu()
    {
        _autoMenu.DropDownItems.Clear();
        var list = Host.AutoStateList();
        string loadKey = _inputMap.HotkeyText(Hotkey.LoadAutoState);
        if (!Host.IsLoaded) _autoMenu.DropDownItems.Add(new ToolStripMenuItem("(no game loaded)") { Enabled = false });
        else if (list.Count == 0) _autoMenu.DropDownItems.Add(new ToolStripMenuItem("(no auto states for this game yet)") { Enabled = false });
        foreach (var (index, _, time) in list)
        {
            int i = index;
            _autoMenu.DropDownItems.Add(new ToolStripMenuItem("Load " + AutoStates.Label(index, time), null, (_, _) => LoadAutoState(i))
            {
                ShortcutKeyDisplayString = index == 0 ? loadKey : null,
            });
        }
        _autoMenu.DropDownItems.Add(new ToolStripSeparator());
        _autoMenu.DropDownItems.Add(MovedItem("Auto state settings", "saves")); // on close, resume, autosave every: Settings > Saves and states
    }

    void LoadAutoState(int index)
    {
        if (!Host.IsLoaded) return;
        try { Host.LoadAutoState(index); _statusLabel.Text = "Loaded " + AutoStates.Label(index, null); _display.Invalidate(); }
        catch (FileNotFoundException) { _statusLabel.Text = "This game has no " + AutoStates.Label(index, null).ToLower(CultureInfo.CurrentCulture) + " state"; }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or IOException) { _statusLabel.Text = "Load state failed: " + ex.Message; }
    }

    /// <summary>After a game was opened by the user: its "on close" auto state is loaded, offered or left alone by the Resume
    /// setting (not when states cannot be loaded now: hardcore, netplay, a movie).</summary>
    void OfferResume()
    {
        if (_settings.AutoResume == "never" || Host.AutoStatePath(0) is not { } path || !File.Exists(path)) return;
        if (Host.Hardcore || Host.NetplayActive || Host.Movies.Active || Host.Nsf != null) return;
        if (_settings.AutoResume != "always")
        {
            DateTime when = File.GetLastWriteTime(path);
            bool yes = ResumeAnswer?.Invoke() ?? MessageBox.Show(this,
                $"Resume where you left off?\n\nThis game was closed on {when.ToString("f", CultureInfo.CurrentCulture)}. No starts it from power on; the auto state " +
                "stays in File > Auto states.\n\n(File > Auto states > Resume when a game opens: Ask, Always or Never)",
                "BeamRacer - resume", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
            if (!yes) return;
        }
        LoadAutoState(0);
    }

    /// <summary>
    /// Close game: the TAS editor, Lua window and the NES's viewers close, the host ends everything of the game
    /// (<see cref="EmulatorHost.CloseGame"/>: auto state, recording, movie, netplay leave, achievements, saves...), keyboard capture
    /// ends, and the window shows the idle picture. With <paramref name="toLibrary"/> the library opens, on its Systems view when
    /// it holds games of more than one system.
    /// </summary>
    internal void CloseGame(bool toLibrary)
    {
        if (!Host.IsLoaded) return;
        if (_tas is { IsDisposed: false }) _tas.Close();
        if (_luaForm is { IsDisposed: false }) _luaForm.Close();
        foreach (var v in OpenViewers.ToList()) v.Close();
        string? note = Host.CloseGame();
        SetKeyboardCapture(false);
        RefreshGameName();
        UpdateSystemUi();
        UpdateNsfView();
        UpdatePauseText();
        UpdateTitle();
        _statusLabel.Text = note ?? "Game closed";
        _display.Invalidate();
        if (toLibrary) ShowLibrary().ShowSystemsIfMany();
    }
}
