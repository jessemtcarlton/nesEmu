// The decisions behind the Android TV / Google TV support, in plain C# (no Android types) so that tools/NesTest compiles this
// file too (tvtest). Tv.cs asks Android the questions and applies the answers.
namespace NesAndroid;

/// <summary>
/// Android TV and Google TV: when the app counts as running on a TV, which defaults change there, the overscan margins and the
/// text scale for the 10-foot screens, and where remote keys go while a game runs (Back opens the menu, a long Back asks to
/// quit; the D-pad moves the focus while no game runs or the NSF player shows).
/// </summary>
public static class TvMode
{
    /// <summary>UiModeManager.UI_MODE_TYPE_TELEVISION (Configuration.UI_MODE_TYPE_TELEVISION).</summary>
    public const int UiModeTypeTelevision = 4;

    /// <summary>A TV: the system says the UI mode is television, or the device has the leanback (TV launcher) feature.</summary>
    public static bool IsTv(int uiModeType, bool leanback) => uiModeType == UiModeTypeTelevision || leanback;

    /// <summary>The on-screen controls when the user has not chosen (<see cref="InputSettings.TouchMode"/>): never shown on a TV
    /// or a device without a touch screen; elsewhere hidden while a controller is used.</summary>
    public static int DefaultTouchMode(bool tv, bool touchscreen) => tv || !touchscreen ? 2 : 0;

    /// <summary>Overscan-safe margins of the app's own screens and overlays on a TV (dp): Android TV's 5% of 960 x 540 dp.
    /// The game picture is not inset: it follows the display settings.</summary>
    public const int OverscanXDp = 48, OverscanYDp = 27;

    /// <summary>Text on a TV is this much larger than on a phone (read from across the room); applied as a font scale.</summary>
    public const float TextScale = 1.15f;

    /// <summary>A key event from a TV remote rather than a keyboard or a controller: not from a gamepad / joystick, and either
    /// from a device without letter keys or sent as D-pad only (no keyboard source bit; "adb shell input dpad" does this too).</summary>
    public static bool IsRemote(bool padSource, bool alphabeticKeyboard, bool dpadSource, bool keyboardSource) =>
        !padSource && (!alphabeticKeyboard || (dpadSource && !keyboardSource));

    /// <summary>Android key codes the D-pad focus navigation uses (arrows, centre, Enter).</summary>
    public static bool IsNavKey(int keyCode) => keyCode is AKey.DpadUp or AKey.DpadDown or AKey.DpadLeft or AKey.DpadRight
        or AKey.DpadCenter or AKey.Enter or AKey.NumpadEnter;

    /// <summary>Where a key goes on the game screen with the menu closed.</summary>
    public enum Route
    {
        /// <summary>To the game (controller mapping, hotkeys).</summary>
        Game,
        /// <summary>To the views: D-pad focus navigation and OK (no game, or the NSF player screen has buttons to reach).</summary>
        Ui,
        /// <summary>Back on a TV with a game loaded: <see cref="BackPress"/> turns it into the menu or the quit question.</summary>
        Back,
    }

    /// <summary>The route of a key on the game screen (menu closed). <paramref name="playerScreen"/>: the NSF player is shown.
    /// Keys other than Back and the navigation keys always go to the game side, so hotkeys (Menu, …) keep working.</summary>
    public static Route RouteKey(int keyCode, bool tv, bool gameLoaded, bool playerScreen)
    {
        if (keyCode == AKey.Back) return tv && gameLoaded ? Route.Back : Route.Game;
        if ((IsNavKey(keyCode) || keyCode == AKey.ButtonA) && (!gameLoaded || playerScreen)) return Route.Ui;
        return Route.Game;
    }

    /// <summary>The focus ring a control gets for the D-pad (WCAG 2.2 focus appearance: 3:1 against what it changes): the
    /// cyan ring on dark controls; a dark inner ring inside a cyan (selected) chip or the beam-gradient button, where cyan
    /// would not show.</summary>
    public static (uint outer, uint inner) FocusRing(uint fill, bool gradient) =>
        gradient || NesCore.Branding.Theme.Contrast(fill, NesCore.Branding.Theme.Cyan) < 3.0
            ? (NesCore.Branding.Theme.Cyan, NesCore.Branding.Theme.Void)
            : (NesCore.Branding.Theme.Cyan, 0u);
}

/// <summary>
/// Back on the game screen of a TV: a short press opens the in-game menu, holding it for <see cref="LongMs"/> asks whether to
/// quit (once per press). Fed the key's down events (repeats included, with their event times) and its up event.
/// </summary>
public sealed class BackPress
{
    /// <summary>How long Back is held to ask to quit (ms).</summary>
    public const long LongMs = 700;

    /// <summary>What a Back event does.</summary>
    public enum Result
    {
        /// <summary>Nothing (yet).</summary>
        None,
        /// <summary>Open the in-game menu.</summary>
        Menu,
        /// <summary>Ask whether to quit.</summary>
        Quit,
    }

    long _down = -1;
    bool _fired;

    /// <summary>A press is in progress (its down event was seen).</summary>
    public bool Pressed => _down >= 0;

    /// <summary>A down event: the first (repeat 0) starts the press; a repeat past <see cref="LongMs"/> asks to quit, once.</summary>
    public Result Down(long timeMs, int repeat)
    {
        if (repeat == 0 || _down < 0) { _down = timeMs; _fired = false; return Result.None; }
        if (_fired || timeMs - _down < LongMs) return Result.None;
        _fired = true;
        return Result.Quit;
    }

    /// <summary>The up event: a short press opens the menu; a canceled press (the system took it) or one that already asked
    /// to quit does nothing more.</summary>
    public Result Up(long timeMs, bool canceled)
    {
        if (_down < 0) return Result.None;
        long held = timeMs - _down;
        bool fired = _fired;
        _down = -1;
        _fired = false;
        if (canceled || fired) return Result.None;
        return held >= LongMs ? Result.Quit : Result.Menu;
    }

    /// <summary>Forgets a press in progress (the menu opened some other way, the screen was left).</summary>
    public void Reset() { _down = -1; _fired = false; }
}
