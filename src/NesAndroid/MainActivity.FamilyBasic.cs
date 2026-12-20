using Android.Content;
using Android.Views;
using NesCore;

namespace NesAndroid;

// The Family BASIC keyboard and Data Recorder: the on-screen keyboard (FamilyKeyboardView), a hardware keyboard typing on it
// while it is shown (its keys then drive nothing else), and the tape deck's menu rows and file pickers.
public partial class MainActivity
{
    const int RequestTapeLoad = 120, RequestTapeRecord = 121;
    FamilyKeyboardView _fbView = null!;
    bool _fbOn;
    readonly HashSet<int> _fbPhysical = new();
    Android.Net.Uri? _tapeRecordUri;

    /// <summary>Hardware keyboard keys as Family BASIC keys, by position on a US keyboard (as on the desktop: ` = KANA, \ = ¥,
    /// [ ] = @ [, ' = :, - = = - ^, Page Up = ], Page Down = _, End / Break = STOP, Home = CLR HOME, Alt = GRPH, Ctrl = CTR,
    /// Backspace / Delete = DEL).</summary>
    static readonly Dictionary<Keycode, int> HardwareKeys = BuildHardwareKeys();

    static Dictionary<Keycode, int> BuildHardwareKeys()
    {
        var d = new Dictionary<Keycode, int>();
        void K(Keycode k, string key) => d[k] = FamilyKeyboard.Code(key);
        for (int i = 0; i < 26; i++) K(Keycode.A + i, ((char)('A' + i)).ToString());
        for (int i = 0; i < 10; i++) K(Keycode.Num0 + i, ((char)('0' + i)).ToString());
        for (int i = 0; i < 8; i++) K(Keycode.F1 + i, "F" + (i + 1));
        K(Keycode.Minus, "-"); K(Keycode.Equals, "^"); K(Keycode.LeftBracket, "@"); K(Keycode.RightBracket, "["); K(Keycode.Semicolon, ";");
        K(Keycode.Apostrophe, ":"); K(Keycode.Comma, ","); K(Keycode.Period, "."); K(Keycode.Slash, "/"); K(Keycode.Backslash, "¥");
        K(Keycode.Grave, "KANA"); K(Keycode.PageUp, "]"); K(Keycode.PageDown, "_");
        K(Keycode.ShiftLeft, "LSHIFT"); K(Keycode.ShiftRight, "RSHIFT"); K(Keycode.CtrlLeft, "CTR"); K(Keycode.CtrlRight, "CTR");
        K(Keycode.AltLeft, "GRPH"); K(Keycode.AltRight, "GRPH"); K(Keycode.Enter, "RETURN"); K(Keycode.NumpadEnter, "RETURN");
        K(Keycode.Escape, "ESC"); K(Keycode.MoveEnd, "STOP"); K(Keycode.Break, "STOP"); K(Keycode.MoveHome, "CLR HOME");
        K(Keycode.Insert, "INS"); K(Keycode.Del, "DEL"); K(Keycode.ForwardDel, "DEL"); K(Keycode.Space, "SPACE");
        K(Keycode.DpadLeft, "LEFT"); K(Keycode.DpadRight, "RIGHT"); K(Keycode.DpadUp, "UP"); K(Keycode.DpadDown, "DOWN");
        return d;
    }

    void CreateFamilyKeyboard(GameLayout root)
    {
        _fbView = new FamilyKeyboardView(this) { Visibility = ViewStates.Gone };
        _fbView.Changed += PushFamilyKeys;
        root.KeyboardView = _fbView;
        root.AddView(_fbView);
    }

    /// <summary>Shows or hides the on-screen Family BASIC keyboard (and with it, hardware keyboard typing).</summary>
    void SetFamilyKeyboard(bool on)
    {
        if (on && !_host.FamilyKeyboardPlugged)
        {
            Toast.MakeText(this, "Plug in the Family BASIC keyboard first (Menu > Input > Expansion port)", ToastLength.Short)!.Show();
            on = false;
        }
        if (_fbOn == on) return;
        _fbOn = on;
        _fbView.Visibility = on ? ViewStates.Visible : ViewStates.Gone;
        _fbPhysical.Clear();
        _fbView.ReleaseAll(); // pushes the (now empty) key set
        _fbView.RequestLayout();
    }

    void PushFamilyKeys()
    {
        Span<int> held = stackalloc int[24];
        int n = _fbOn ? _fbView.Held(held) : 0;
        if (_fbOn)
            foreach (int c in _fbPhysical) if (n < held.Length && !held[..n].Contains(c)) held[n++] = c;
        _host.Sampler.SetFamilyKeys(held[..n]);
    }

    /// <summary>A hardware keyboard's key while the Family BASIC keyboard is shown: typed on it (true = used, so it drives nothing
    /// else). Back and Menu keep their jobs; controllers are not keyboards and keep working.</summary>
    bool HandleFamilyKey(KeyEvent e)
    {
        if (!_fbOn || e.Action == KeyEventActions.Multiple) return false;
        if (e.Device?.KeyboardType != InputKeyboardType.Alphabetic || e.KeyCode is Keycode.Back or Keycode.Menu) return false;
        if (!_host.FamilyKeyboardPlugged) { SetFamilyKeyboard(false); return false; }
        if (HardwareKeys.TryGetValue(e.KeyCode, out int code) && code != 0)
        {
            bool changed = e.Action == KeyEventActions.Down ? _fbPhysical.Add(code) : _fbPhysical.Remove(code);
            if (changed) PushFamilyKeys();
        }
        return true;
    }

    /// <summary>Menu rows (Input section, NES): the on-screen keyboard and the tape deck.</summary>
    void BuildFamilyBasicRows()
    {
        Func<bool> plugged = () => _host.FamilyKeyboardPlugged;
        Toggle("Family BASIC keyboard on screen (a hardware keyboard types on it too)", () => _fbOn, SetFamilyKeyboard, plugged);
        Label("Family BASIC tape");
        Caption(() => !_host.FamilyKeyboardPlugged ? "Plug in the Family BASIC keyboard (expansion port) to use the tape."
            : _host.TapeBlocked ?? (_host.Tape.HasTape ? "Inserted: " + _host.Tape.Name : "No tape inserted.") + (_host.TapeStatus() is { Length: > 0 } st ? " " + st : ""));
        Func<bool> deck = () => _host.FamilyKeyboardPlugged && _host.TapeBlocked == null;
        Row(PanelButton("Load tape (.wav, .zip)…", Leave(PickTapeLoad), () => deck() && !_host.Tape.Recording),
            PanelButton("Record to file…", Leave(PickTapeRecord), () => deck() && !_host.Tape.Recording));
        Row(PanelButton("Play", () => _host.PlayTape(), () => deck() && _host.Tape.HasTape && !_host.Tape.Playing && !_host.Tape.Recording),
            PanelButton("Stop", StopTape, () => deck() && (_host.Tape.Playing || _host.Tape.Recording)),
            PanelButton("Rewind", () => _host.RewindTape(), () => deck() && _host.Tape.HasTape && !_host.Tape.Recording));
    }

    void PickTapeLoad()
    {
        var i = new Intent(Intent.ActionOpenDocument);
        i.AddCategory(Intent.CategoryOpenable);
        i.SetType("*/*");
        try { StartActivityForResult(i, RequestTapeLoad); } catch (ActivityNotFoundException ex) { Toast.MakeText(this, ex.Message, ToastLength.Long)!.Show(); }
    }

    void PickTapeRecord()
    {
        var i = new Intent(Intent.ActionCreateDocument);
        i.AddCategory(Intent.CategoryOpenable);
        i.SetType("audio/wav");
        i.PutExtra(Intent.ExtraTitle, (_host.SaveBase ?? "tape") + " tape.wav");
        try { StartActivityForResult(i, RequestTapeRecord); } catch (ActivityNotFoundException ex) { Toast.MakeText(this, ex.Message, ToastLength.Long)!.Show(); }
    }

    void StopTape()
    {
        var wav = _host.StopTape();
        if (wav == null || _tapeRecordUri == null) return;
        var uri = _tapeRecordUri;
        _tapeRecordUri = null;
        try
        {
            UriSink(uri)(wav);
            Toast.MakeText(this, "Tape recording saved", ToastLength.Short)!.Show();
        }
        catch (Exception ex) when (ex is IOException or Java.Lang.Exception) { Toast.MakeText(this, "Saving the tape failed: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    bool HandleTapeResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode is not (RequestTapeLoad or RequestTapeRecord)) return false;
        if (resultCode != Result.Ok || data?.Data == null) return true;
        var uri = data.Data;
        try
        {
            if (requestCode == RequestTapeRecord)
            {
                _host.RecordTape();
                _tapeRecordUri = uri;
                Toast.MakeText(this, "Recording the tape output: type SAVE, then Stop (Menu > Input) to finish the file", ToastLength.Long)!.Show();
            }
            else
            {
                using var s = ContentResolver!.OpenInputStream(uri) ?? throw new IOException("Cannot open the file");
                string name = _host.LoadTape(s, PatchStore.DisplayName(this, uri, "tape.wav"));
                Toast.MakeText(this, "Tape inserted: " + name + " (Play to start it)", ToastLength.Long)!.Show();
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException or Java.Lang.Exception)
        {
            Toast.MakeText(this, ex.Message, ToastLength.Long)!.Show();
        }
        return true;
    }
}
