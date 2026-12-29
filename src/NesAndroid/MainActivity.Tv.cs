using Android.Content;
using Android.OS;
using Android.Views;

namespace NesAndroid;

// Android TV / Google TV on the game screen (TvMode.cs decides, Tv.cs applies): overscan-safe overlays, the remote's Back
// (a short press opens the menu, holding it asks to quit), the D-pad moving the focus while no game runs or the NSF player
// shows, and the focus on the Open button when there is nothing to play yet.
public partial class MainActivity
{
    bool _tv;
    readonly BackPress _backPress = new();
    BackCallback? _backCb;
    bool _backCbOn;

    /// <summary>OnCreate, after SetContentView.</summary>
    void InitTv(GameLayout root)
    {
        _tv = Tv.Is(this);
        Tv.Setup(this, gameScreen: true);
        if (!_tv) return;
        float d = Resources!.DisplayMetrics!.Density;
        GameLayout.OverscanX = (int)(TvMode.OverscanXDp * d);
        GameLayout.OverscanY = (int)(TvMode.OverscanYDp * d);
        root.RequestLayout();
    }

    /// <summary>A screen with buttons instead of a game is shown (the NSF player): the D-pad moves the focus there.</summary>
    bool UiScreenShown => _nsfScreen.Visibility == ViewStates.Visible;

    /// <summary>A navigation key for the views (TvMode.Route.Ui); a controller's A presses the focused button.</summary>
    bool UiKey(KeyEvent e)
    {
        if (e.KeyCode == Keycode.ButtonA)
            e = new KeyEvent(e.DownTime, e.EventTime, e.Action, Keycode.DpadCenter, e.RepeatCount, e.MetaState, e.DeviceId, e.ScanCode, e.Flags, e.Source);
        return base.DispatchKeyEvent(e);
    }

    /// <summary>Back on a TV with a game loaded (TvMode.Route.Back): short = the menu, held = the quit question.</summary>
    bool TvBackKey(KeyEvent e)
    {
        var r = e.Action switch
        {
            KeyEventActions.Down => _backPress.Down(e.EventTime, e.RepeatCount),
            KeyEventActions.Up => _backPress.Up(e.EventTime, e.IsCanceled),
            _ => BackPress.Result.None,
        };
        if (r == BackPress.Result.Menu) OpenMenu();
        else if (r == BackPress.Result.Quit) AskQuit();
        return true;
    }

    /// <summary>
    /// Android 13+ (this app targets 36+, so predictive back is on): the Back key's release goes to the back-invoked callbacks
    /// before the views, so without one of ours it would close the app even where the key's press was already used. Ours is
    /// registered while Back means something here: the menu is open, a press that closed the menu still has its release to
    /// come, the Cardboard view, and a TV with a game loaded.
    /// </summary>
    void UpdateBackCallback()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33)) return;
        bool want = !_destroyed && (_menuOpen || _settingsOpen || _swallowUp.Contains(Keycode.Back) || _cardboard || _tv && _host.IsLoaded);
        if (want == _backCbOn) return;
        _backCb ??= new BackCallback(OnBackCallback);
        if (want) OnBackInvokedDispatcher.RegisterOnBackInvokedCallback(0, _backCb);
        else OnBackInvokedDispatcher.UnregisterOnBackInvokedCallback(_backCb);
        _backCbOn = want;
    }

    /// <summary>The Back key released (or the back gesture): what the key's own events would have done.</summary>
    void OnBackCallback()
    {
        if (_swallowUp.Remove(Keycode.Back)) { } // its press closed the menu
        else if (_settingsOpen) SettingsBack();
        else if (_menuOpen) CloseMenu();
        else if (_cardboard) ExitCardboard();
        else if (_tv && _host.IsLoaded)
        {
            // the press came through DispatchKeyEvent (TvBackKey) on the remotes tried; a gesture or a device that sends the
            // press here too counts as a short press
            var r = _backPress.Pressed ? _backPress.Up(SystemClock.UptimeMillis(), false) : BackPress.Result.Menu;
            if (r == BackPress.Result.Menu) OpenMenu();
            else if (r == BackPress.Result.Quit) AskQuit();
        }
        UpdateBackCallback();
    }

    /// <summary>"Quit BeamRacer?" (held Back on a TV, or the menu's Quit). The game is held while the question is up.</summary>
    void AskQuit()
    {
        if (_destroyed || IsFinishing) return;
        CloseMenu();
        _host.MenuPaused = true;
        var dlg = new AlertDialog.Builder(this)!.SetTitle("Quit BeamRacer?")!
            .SetMessage(_host.AutoStateOnClose && _host.IsLoaded ? "Battery saves are kept, and the game is saved as \"On close\" to resume next time."
                : "Battery saves are kept. Progress since your last save or save state is lost.")!
            .SetPositiveButton("Quit", (_, _) => Finish())!
            .SetNegativeButton("Keep playing", (_, _) => { })!
            .Create()!;
        dlg.DismissEvent += (_, _) => { _backPress.Reset(); if (!IsFinishing) ApplyMenuPause(); };
        dlg.Show();
        UiUtil.StyleDialog(this, dlg);
        dlg.GetButton((int)DialogButtonType.Negative)?.RequestFocus(); // the safe answer first
    }

    /// <summary>No game yet (or it was closed): on a TV the focus waits on the Open button, so OK opens the picker at once.</summary>
    void FocusOpenButtonOnTv()
    {
        if (_tv && !_host.IsLoaded && !_menuOpen && !_settingsOpen && _openButton.Visibility == ViewStates.Visible) _openButton.RequestFocus();
    }
}
