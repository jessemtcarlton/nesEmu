using System.Globalization;
using Android.Content;
using Android.Graphics;
using NesCore;

namespace NesAndroid;

// Close game (the menu's Game section; on a TV above Quit) and the automatic save states (EmulatorHost.Close.cs, NesCore.AutoStates):
// their cards in the menu's "Save / load state" section (their settings: Settings > Saves and states), the state written when the app leaves the screen, and
// "Resume where you left off" when a game opens.
public partial class MainActivity
{
    const string PrefAutoOnClose = "auto_on_close", PrefAutoResume = "auto_resume", PrefAutoMinutes = "auto_minutes";
    static readonly string[] ResumeKeys = ["ask", "always", "never"];
    AlertDialog? _resumeDialog;
    AlertDialog? _saveCopyDialog; // MainActivity.Patch.cs: the battery save copy offered for a patched game
    bool _cardboardAfterDialogs;  // a "Play in Cardboard" waits for those dialogs (EnterCardboardWhenDialogsClose)

    /// <summary>The auto state settings into the host (start-up).</summary>
    void LoadAutoStatePrefs()
    {
        _host.AutoStateOnClose = Store.GetBoolean(PrefAutoOnClose, true);
        int m = Store.GetInt(PrefAutoMinutes, AutoStates.DefaultIntervalMinutes);
        _host.AutoSave.IntervalMinutes = Array.IndexOf(AutoStates.IntervalChoices, m) >= 0 ? m : AutoStates.DefaultIntervalMinutes;
    }

    string ResumePref => Store.GetString(PrefAutoResume, "ask") ?? "ask";

    /// <summary>The menu rows: a card per auto state of this game (tap to load); their settings are in Settings > Saves and states.</summary>
    void BuildAutoStateRows()
    {
        Label("Auto states");
        var list = _host.AutoStateList();
        if (list.Count > 0)
        {
            var strip = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
            var scroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
            scroll.AddView(strip);
            AddPanelView(scroll, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _mp4 });
            int tw = (int)(96 * _md), th = tw * StateThumbnail.Height / StateThumbnail.Width;
            foreach (var (index, path, time) in list)
            {
                int i = index;
                var card = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical, Focusable = true, Clickable = true };
                card.SetPadding(_mp4, _mp4, _mp4, _mp4);
                var img = new ImageView(this);
                img.SetScaleType(ImageView.ScaleType.FitCenter);
                img.SetBackgroundColor(UiUtil.Bg);
                try { img.SetImageBitmap(BitmapFactory.DecodeFile(StateThumbnail.PathFor(path))); } catch (Java.Lang.Throwable) { } // decoration only
                card.AddView(img, new LinearLayout.LayoutParams(tw, th));
                var label = UiUtil.Mono(this, 11);
                label.SetMaxLines(2);
                label.Text = (i == 0 ? "On close" : "Autosave " + i) + "\n" + time.ToString("MM-dd HH:mm", CultureInfo.CurrentCulture);
                label.SetTextColor(UiUtil.Fg);
                card.AddView(label, new LinearLayout.LayoutParams(tw, -2) { TopMargin = _mp4 / 2 });
                card.Background = SlotBg(false);
                card.Click += (_, _) => { LoadAutoState(i); CloseMenu(); };
                BindEnabled(card, () => _host.IsLoaded && !_host.NetplayActive && !_host.Hardcore);
                strip.AddView(card, new LinearLayout.LayoutParams(-2, -2) { RightMargin = _mp4 });
            }
        }
        else Caption(() => _host.IsLoaded ? "No auto states for this game yet." : "");
    }

    /// <summary>Settings > Saves and states: the auto states' three settings.</summary>
    void BindAutoStateSettings()
    {
        Bind("auto-on-close", () => Toggle(RL, () => _host.AutoStateOnClose, v =>
        {
            _host.AutoStateOnClose = v;
            Store.Edit()!.PutBoolean(PrefAutoOnClose, v)!.Apply();
        }, help: RT), [PrefAutoOnClose]);
        Bind("auto-resume", () => Choice(RL, ["Ask", "Always", "Never"], () => Math.Max(0, Array.IndexOf(ResumeKeys, ResumePref)),
            i => Store.Edit()!.PutString(PrefAutoResume, ResumeKeys[Math.Clamp(i, 0, 2)])!.Apply(), help: RT), [PrefAutoResume]);
        var minutes = AutoStates.IntervalChoices;
        Bind("autosave-every", () =>
        {
            Choice(RL, Array.ConvertAll(minutes, m => m == 0 ? "Off" : m + " min"), () => Array.IndexOf(minutes, _host.AutoSave.IntervalMinutes), i =>
            {
                _host.AutoSave.IntervalMinutes = minutes[i];
                Store.Edit()!.PutInt(PrefAutoMinutes, minutes[i])!.Apply();
            }, perRow: 5, help: RT);
            Caption(() => "Closing a game, opening another or leaving the app saves \"On close\"; while a game runs (not paused) it is saved "
                + "every few minutes too, the last " + AutoStates.PeriodicCount + " kept. None in hardcore mode, as a netplay guest or during a movie.");
        }, [PrefAutoMinutes]);
    }

    void LoadAutoState(int index)
    {
        try
        {
            if (_host.LoadAutoState(index)) Toast.MakeText(this, "Loaded " + AutoStates.Label(index, null), ToastLength.Short)!.Show();
        }
        catch (Exception e) when (e is InvalidOperationException or InvalidDataException or IOException)
        {
            Toast.MakeText(this, "Load state failed: " + e.Message, ToastLength.Long)!.Show();
        }
    }

    /// <summary>After a game was opened: its "on close" auto state is loaded, offered ("Resume where you left off", the safe
    /// answer focused for a remote) or left alone, by the setting; not where states cannot be loaded now.</summary>
    void OfferResume()
    {
        var pref = ResumePref;
        if (pref == "never" || _host.AutoStatePath(0) is not { } path || !File.Exists(path)) return;
        if (_host.Hardcore || _host.NetplayActive || _host.Movies.Active || _host.Nsf != null) return;
        if (pref == "always") { LoadAutoState(0); return; }
        _resumeDialog?.Dismiss();
        _host.MenuPaused = true;
        var when = File.GetLastWriteTime(path).ToString("f", CultureInfo.CurrentCulture);
        var dlg = new AlertDialog.Builder(this)!.SetTitle("Resume where you left off?")!
            .SetMessage("This game was closed on " + when + ". Start over runs it from power on; the auto state stays in the menu's Save / load state.")!
            .SetPositiveButton("Resume", (_, _) => LoadAutoState(0))!
            .SetNegativeButton("Start over", (_, _) => { })!
            .Create()!;
        // A dialog replaced by a newer offer closes late (Dismiss posts its close): only its own close counts, or it would clear the
        // new dialog and open a waiting Cardboard entry over it.
        dlg.DismissEvent += (_, _) =>
        {
            if (_resumeDialog != dlg) return;
            _resumeDialog = null;
            if (!IsFinishing) ApplyMenuPause();
            GameDialogClosed();
        };
        _resumeDialog = dlg;
        dlg.Show();
        UiUtil.StyleDialog(this, dlg);
        dlg.GetButton((int)Android.Content.DialogButtonType.Positive)?.RequestFocus(); // OK on the remote resumes
    }

    /// <summary>
    /// The library's "Play in Cardboard" for the game just opened: the view is entered once the dialogs its load raised (the resume
    /// offer, the battery save copy) have all closed, whichever button was chosen, so a viewer never shows one flat. At once when none is up.
    /// </summary>
    void EnterCardboardWhenDialogsClose()
    {
        if (_resumeDialog == null && _saveCopyDialog == null) { _surface.Post(EnterCardboard); return; }
        _cardboardAfterDialogs = true;
    }

    /// <summary>A game dialog closed (its DismissEvent): the pending Cardboard entry goes when none is left.</summary>
    void GameDialogClosed()
    {
        if (!_cardboardAfterDialogs || _resumeDialog != null || _saveCopyDialog != null) return;
        _cardboardAfterDialogs = false;
        _surface.Post(EnterCardboard);
    }

    /// <summary>
    /// Close game: the host ends everything of the game (EmulatorHost.CloseGame: auto state, recording, netplay leave,
    /// achievements, movie, Lua, cheats, saves, sensors), the app forgets it as the game to reopen at the next start, and the
    /// library opens (on its Systems view when it holds games of more than one system).
    /// </summary>
    void CloseGame()
    {
        if (!_host.IsLoaded) return;
        var note = _host.CloseGame();
        _romUri = null; _patchUri = null; _romKey = null;
        Store.Edit()!.Remove(PrefUri)!.Remove(PrefPatch)!.Apply();
        CloseMenu();
        RefreshGameTitle();
        UpdateNsfView();
        UpdateOpenButton();
        ApplyConsoleControls();
        SyncInBackground(null); // the closed game's battery save and auto state (MainActivity.Sync.cs)
        Toast.MakeText(this, note ?? "Game closed", ToastLength.Short)!.Show();
        StartActivityForResult(new Intent(this, typeof(LibraryActivity)).PutExtra(LibraryActivity.ExtraSystems, true), RequestLibrary);
    }
}
