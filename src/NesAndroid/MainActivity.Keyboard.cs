using Android.Content;
using Android.Views;
using NesCore;
using NesCore.Media;
using NesCore.Systems;

namespace NesAndroid;

// Computers' keyboards and media: the on-screen keyboard (KeyboardOverlayView), physical Bluetooth / USB keyboards (by position:
// Android key codes come from the keyboard's layout file, which follows the key's place), paste from the clipboard, and the menu
// panel's "Keyboard & media" section (drives of the running core: insert, next disk, eject, write protect).
public sealed partial class MainActivity
{
    const string PrefKbHeight = "kb_height", PrefKbShown = "kb_shown", PrefKbOpacity = "kb_opacity";
    KeyboardOverlayView _kbView = null!;

    void CreateKeyboardOverlay(GameLayout root)
    {
        var p = Store;
        _kbView = new KeyboardOverlayView(this, _host.Keyboard)
        {
            HeightFraction = p.GetFloat(PrefKbHeight, 0.4f),
            Expanded = p.GetBoolean(PrefKbShown, true),
            Opacity = p.GetFloat(PrefKbOpacity, 0.7f),
        };
        _kbView.Resized += () => Store.Edit()!.PutFloat(PrefKbHeight, _kbView.HeightFraction)!.PutBoolean(PrefKbShown, _kbView.Expanded)!.Apply();
        _host.KeyboardChanged += () => RunOnUiThread(() => _kbView.Show(_host.CoreKeyboard));
        root.ComputerKeyboardView = _kbView;
        root.AddView(_kbView);
    }

    /// <summary>A key of a physical keyboard while a computer runs: true = the machine's. Keys a gamepad also has (the D-pad,
    /// Enter on some pads) stay with the pad when the event comes from a gamepad.</summary>
    bool KeyboardKey(KeyEvent e)
    {
        if (_host.CoreKeyboard == null || e.Action == KeyEventActions.Multiple) return false;
        var src = e.Device?.Sources ?? InputSourceType.Unknown;
        if ((src & InputSourceType.Keyboard) != InputSourceType.Keyboard || e.Device?.KeyboardType != InputKeyboardType.Alphabetic) return false;
        if (e.KeyCode is Keycode.Back or Keycode.Menu or Keycode.Home or Keycode.VolumeUp or Keycode.VolumeDown) return false;
        int hid = AndroidKeys.ToHid(e.KeyCode);
        if (hid == 0) return false;
        if (e.RepeatCount > 0) return true;
        return _host.Keyboard.SetHost(hid, e.Action == KeyEventActions.Down) || _host.Keyboard.Bound(hid);
    }

    /// <summary>Menu panel: the keyboard and the drives of the running computer.</summary>
    void BuildKeyboardRows()
    {
        bool kb = _host.CoreKeyboard != null;
        var bay = _host.MediaBay;
        if (!kb && bay == null) return;
        Section(MenuScope.KeyboardMedia);
        if (kb)
        {
            Toggle("On-screen keyboard", () => _kbView.Expanded, on => { _kbView.Expanded = on; _kbView.Invalidate(); Store.Edit()!.PutBoolean(PrefKbShown, on)!.Apply(); });
            Choice("Keyboard opacity", new[] { "40%", "70%", "100%" }, () => _kbView.Opacity < 0.55f ? 0 : _kbView.Opacity < 0.85f ? 1 : 2, i =>
            {
                _kbView.Opacity = i switch { 0 => 0.4f, 1 => 0.7f, _ => 1f };
                _kbView.Invalidate();
                Store.Edit()!.PutFloat(PrefKbOpacity, _kbView.Opacity)!.Apply();
            });
            Row(PanelButton("Paste text", PasteToMachine), PanelButton("Stop typing", () => _host.Keyboard.Typer.Cancel(), () => _host.Keyboard.Typer.Busy));
            Caption(() => "Drag the bar on the keyboard's top edge to resize it. Shift, Ctrl and the like stay down until the next key. A Bluetooth or USB keyboard types by key position.");
        }
        if (bay == null) return;
        for (int s = 0; s < bay.Slots.Count; s++)
        {
            var slot = bay.Slots[s];
            int si = s;
            Label(slot.Name);
            Caption(() => { lock (_host.EmuLock) return bay.Image(si) is { } img ? img.Name + (bay.Protected(si) ? " (write protected)" : "") : "Empty"; });
            var set = bay.Set;
            if (set.Count > 1)
            {
                var names = Enumerable.Range(0, set.Count).Where(i => slot.Takes(set[i].FileName)).ToArray();
                if (names.Length > 1)
                    Dropdown("Disk", names.Select(i => set[i].Name).ToArray(), () => Array.IndexOf(names, bay.Mounted(si)),
                        i => PostMedia(new MediaCommand(MediaAction.Insert, si, names[i])));
            }
            var row = new List<View> { PanelButton("Next disk", () => PostMedia(new MediaCommand(MediaAction.Next, si, 0))) };
            if (slot.Removable) row.Add(PanelButton("Eject", () => PostMedia(new MediaCommand(MediaAction.Eject, si, 0)), () => bay.Mounted(si) >= 0));
            if (slot.Writable) row.Add(PanelButton("Write protect", () => PostMedia(new MediaCommand(MediaAction.WriteProtect, si, bay.Protected(si) ? 0 : 1))));
            Row(row.ToArray());
        }
    }

    void PostMedia(MediaCommand c)
    {
        if (_host.Movies.Mode == MovieMode.Playing) { Toast.MakeText(this, "A movie is playing: media changes come from the movie", ToastLength.Short)!.Show(); return; }
        if (_host.Netplay is { PlayerIndex: not 0 }) { Toast.MakeText(this, "In netplay only the host changes disks", ToastLength.Short)!.Show(); return; }
        _host.PostMedia(c);
    }

    void PasteToMachine()
    {
        var cm = (ClipboardManager?)GetSystemService(ClipboardService);
        string text = cm?.PrimaryClip is { ItemCount: > 0 } clip ? clip.GetItemAt(0)?.CoerceToText(this) ?? "" : "";
        if (text.Length == 0) { Toast.MakeText(this, "The clipboard holds no text", ToastLength.Short)!.Show(); return; }
        int n = _host.TypeText(text);
        Toast.MakeText(this, n < text.Length ? $"Typing {n} of {text.Length} characters" : $"Typing {n} characters", ToastLength.Short)!.Show();
    }
}

/// <summary>Android key codes to USB HID usages (by position: physical keyboards' layout files map scan codes to these codes
/// by the key's place on a US keyboard).</summary>
static class AndroidKeys
{
    static readonly int[] Map = Build();

    static int[] Build()
    {
        var m = new int[300];
        for (int i = 0; i < 26; i++) m[(int)Keycode.A + i] = HidKeys.A + i;
        for (int i = 1; i <= 9; i++) m[(int)Keycode.Num0 + i] = HidKeys.D1 + i - 1;
        m[(int)Keycode.Num0] = HidKeys.D0;
        void S(Keycode k, int h) => m[(int)k] = h;
        S(Keycode.Enter, HidKeys.Enter); S(Keycode.Escape, HidKeys.Escape); S(Keycode.Del, HidKeys.Backspace); S(Keycode.Tab, HidKeys.Tab);
        S(Keycode.Space, HidKeys.Space); S(Keycode.Minus, HidKeys.Minus); S(Keycode.Equals, HidKeys.Equal); S(Keycode.LeftBracket, HidKeys.LeftBracket);
        S(Keycode.RightBracket, HidKeys.RightBracket); S(Keycode.Backslash, HidKeys.Backslash); S(Keycode.Semicolon, HidKeys.Semicolon);
        S(Keycode.Apostrophe, HidKeys.Quote); S(Keycode.Grave, HidKeys.Grave); S(Keycode.Comma, HidKeys.Comma); S(Keycode.Period, HidKeys.Period);
        S(Keycode.Slash, HidKeys.Slash); S(Keycode.CapsLock, HidKeys.CapsLock);
        for (int i = 0; i < 12; i++) m[(int)Keycode.F1 + i] = HidKeys.F1 + i;
        S(Keycode.Sysrq, HidKeys.PrintScreen); S(Keycode.ScrollLock, HidKeys.ScrollLock); S(Keycode.Break, HidKeys.Pause);
        S(Keycode.Insert, HidKeys.Insert); S(Keycode.MoveHome, HidKeys.Home); S(Keycode.PageUp, HidKeys.PageUp); S(Keycode.ForwardDel, HidKeys.Delete);
        S(Keycode.MoveEnd, HidKeys.End); S(Keycode.PageDown, HidKeys.PageDown);
        S(Keycode.DpadRight, HidKeys.Right); S(Keycode.DpadLeft, HidKeys.Left); S(Keycode.DpadDown, HidKeys.Down); S(Keycode.DpadUp, HidKeys.Up);
        S(Keycode.NumLock, HidKeys.NumLock); S(Keycode.NumpadDivide, HidKeys.KeypadDivide); S(Keycode.NumpadMultiply, HidKeys.KeypadMultiply);
        S(Keycode.NumpadSubtract, HidKeys.KeypadMinus); S(Keycode.NumpadAdd, HidKeys.KeypadPlus); S(Keycode.NumpadEnter, HidKeys.KeypadEnter);
        for (int i = 1; i <= 9; i++) m[(int)Keycode.Numpad0 + i] = HidKeys.Keypad1 + i - 1;
        S(Keycode.Numpad0, HidKeys.Keypad0); S(Keycode.NumpadDot, HidKeys.KeypadPeriod);
        S(Keycode.ShiftLeft, HidKeys.LeftShift); S(Keycode.ShiftRight, HidKeys.RightShift); S(Keycode.CtrlLeft, HidKeys.LeftControl);
        S(Keycode.CtrlRight, HidKeys.RightControl); S(Keycode.AltLeft, HidKeys.LeftAlt); S(Keycode.AltRight, HidKeys.RightAlt);
        S(Keycode.MetaLeft, HidKeys.LeftGui); S(Keycode.MetaRight, HidKeys.RightGui);
        S(Keycode.Ro, HidKeys.International1); S(Keycode.Yen, HidKeys.International3);
        return m;
    }

    public static int ToHid(Keycode k) => (uint)k < Map.Length ? Map[(int)k] : 0;
}
