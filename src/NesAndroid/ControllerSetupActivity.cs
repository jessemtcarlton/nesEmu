using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using NesAndroid.Debug;

namespace NesAndroid;

/// <summary>Controller setup: shows which device is P1/P2 (with swap) and remaps gamepad buttons per player.</summary>
[Activity(Label = "Controller setup", Theme = "@android:style/Theme.Material.NoActionBar",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize |
                           ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard |
                           ConfigChanges.Navigation | ConfigChanges.UiMode | ConfigChanges.Density,
    ScreenOrientation = ScreenOrientation.Unspecified)]
public class ControllerSetupActivity : Activity
{
    int _player;
    int _capturing = -1;
    TextView _devices = null!, _status = null!;
    Button[] _tabs = null!;
    Button[] _rows = null!;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        float d = Resources!.DisplayMetrics!.Density;
        int p4 = (int)(4 * d), p8 = (int)(8 * d);
        var root = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        root.SetPadding(p8, p8, p8, p8);
        // fitsSystemWindows replaces a view's own padding with the insets, so it goes on an outer frame.
        var frame = new FrameLayout(this);
        frame.SetBackgroundColor(UiUtil.Bg);
        frame.SetFitsSystemWindows(true);
        frame.AddView(root, new FrameLayout.LayoutParams(-1, -1));

        var title = UiUtil.Mono(this, 16);
        title.Text = "Controller setup";
        root.AddView(title);

        _devices = UiUtil.Mono(this, 13);
        _devices.SetPadding(0, p8, 0, p8);
        root.AddView(_devices);

        var top = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        var swap = UiUtil.Btn(this, "Swap P1 / P2");
        swap.Click += (_, _) => { GamepadInput.Swap(); Refresh(); };
        top.AddView(swap, new LinearLayout.LayoutParams(-2, -2) { RightMargin = p8 });
        int players = Math.Clamp(GamepadInput.PlayerCount, 2, GamepadInput.MaxSlots); // P3/P4 tabs only with a 4-player adapter
        _tabs = new Button[players];
        for (int i = 0; i < players; i++)
        {
            int idx = i;
            _tabs[i] = UiUtil.Btn(this, (players > 2 ? "P" : "Player ") + (i + 1));
            _tabs[i].Click += (_, _) => { _capturing = -1; _player = idx; Refresh(); };
            top.AddView(_tabs[i], new LinearLayout.LayoutParams(-2, -2) { RightMargin = p4 });
        }
        root.AddView(top);

        var list = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        _rows = new Button[PadMapping.Count];
        for (int i = 0; i < PadMapping.Count; i++)
        {
            int a = i;
            var b = UiUtil.Btn(this, "");
            b.Gravity = GravityFlags.CenterVertical | GravityFlags.Left;
            b.Click += (_, _) => { _capturing = a; Refresh(); };
            _rows[i] = b;
            list.AddView(b, new LinearLayout.LayoutParams(-1, -2) { TopMargin = p4 });
        }
        var sv = new ScrollView(this);
        sv.AddView(list);
        root.AddView(sv, new LinearLayout.LayoutParams(-1, 0, 1f) { TopMargin = p8 });

        _status = UiUtil.Mono(this, 12);
        _status.SetTextColor(UiUtil.Dim);
        _status.SetPadding(0, p4, 0, p4);
        root.AddView(_status);

        var reset = UiUtil.Btn(this, "Reset to defaults");
        reset.Click += (_, _) =>
        {
            _capturing = -1;
            GamepadInput.Maps[_player].Reset();
            GamepadInput.SaveMap(_player);
            Refresh();
        };
        var bottom = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        bottom.AddView(reset, new LinearLayout.LayoutParams(0, -2, 1f) { RightMargin = p4 });
        // Explicit exit so a controller-only user doesn't depend on the pad mapping a button to system Back.
        var done = UiUtil.Btn(this, "Done");
        done.Click += (_, _) => Finish();
        bottom.AddView(done, new LinearLayout.LayoutParams(0, -2, 1f));
        root.AddView(bottom, new LinearLayout.LayoutParams(-1, -2));

        SetContentView(frame);
        Refresh();
    }

    protected override void OnResume()
    {
        base.OnResume();
        GamepadInput.ReleaseAll();
        Refresh();
    }

    static string KeyName(int k)
    {
        var n = KeyEvent.KeyCodeToString((Keycode)k) ?? k.ToString();
        return n.StartsWith("KEYCODE_") ? n.Substring(8) : n;
    }

    void Refresh()
    {
        string devs = "P1: " + GamepadInput.SlotName(0) + "\nP2: " + GamepadInput.SlotName(1);
        for (int i = 2; i < _tabs.Length; i++) devs += "\nP" + (i + 1) + ": " + GamepadInput.SlotName(i);
        _devices.Text = devs + "\n(keyboard and touch always drive P1)";
        for (int i = 0; i < _tabs.Length; i++) _tabs[i].SetBackgroundColor(i == _player ? UiUtil.Accent : UiUtil.Panel);
        var map = GamepadInput.Maps[_player];
        for (int i = 0; i < PadMapping.Count; i++)
        {
            string val = _capturing == i ? "Press a button..." :
                map.Keys[i] != 0 ? KeyName(map.Keys[i]) : "default: " + PadMapping.DefaultText[i];
            _rows[i].Text = PadMapping.Names[i] + "   -   " + val;
            _rows[i].SetBackgroundColor(_capturing == i ? UiUtil.Accent : UiUtil.Panel);
        }
        _status.Text = _capturing >= 0 ? "Press a gamepad button for " + PadMapping.Names[_capturing] + ". Back cancels."
                                       : "Tap an action to rebind it. Built-in defaults stay active for unbound keys.";
    }

    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        if (e != null && _capturing >= 0)
        {
            if (e.Action == KeyEventActions.Down && e.RepeatCount == 0)
            {
                if (e.KeyCode == Keycode.Back) _capturing = -1;
                else
                {
                    GamepadInput.Maps[_player].Bind(_capturing, (int)e.KeyCode);
                    GamepadInput.SaveMap(_player);
                    _capturing = -1;
                }
                Refresh();
            }
            return true; // swallow down/up/repeat while capturing
        }
        return base.DispatchKeyEvent(e);
    }
}
