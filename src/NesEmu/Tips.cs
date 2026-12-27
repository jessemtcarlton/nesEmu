using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace NesEmu;

/// <summary>
/// The windows' tooltips. Every window's <see cref="ToolTip"/> is made through <see cref="Track"/>, so the selftest's tooltip
/// audit (Program.Theme.cs) can ask which tip a control has (<see cref="For"/>); and <see cref="Columns"/> gives a details
/// list's column headers their tips, since a list view's own tooltips cover only its rows. Menus have no tooltips: a menu
/// item's description shows in the status line (MenuHints).
/// </summary>
static partial class Tips
{
    static readonly List<WeakReference<ToolTip>> _all = [];
    static readonly ConditionalWeakTable<ListView, HeaderTips> _columns = new();

    /// <summary>Registers a window's tooltip (made once with the window, disposed with it) and returns it.</summary>
    public static ToolTip Track(ToolTip tip)
    {
        _all.RemoveAll(w => !w.TryGetTarget(out _));
        _all.Add(new WeakReference<ToolTip>(tip));
        return tip;
    }

    static readonly ConditionalWeakTable<Form, ToolTip> _ofForm = new();

    /// <summary>A window's one tooltip for the dialogs built in place: made (and tracked) on first use, disposed with the window.</summary>
    public static ToolTip Of(Form f)
    {
        if (_ofForm.TryGetValue(f, out var had)) return had;
        var tip = Track(new ToolTip { InitialDelay = 400, AutoPopDelay = 15000 });
        _ofForm.Add(f, tip);
        f.Disposed += (_, _) => tip.Dispose();
        return tip;
    }

    /// <summary>The tip a control has from any tracked tooltip, or null.</summary>
    public static string? For(Control c)
    {
        foreach (var w in _all)
            if (w.TryGetTarget(out var t) && t.GetToolTip(c) is { Length: > 0 } s) return s;
        return null;
    }

    /// <summary>
    /// Gives a details list's column headers a tip each, in column order, shown by <paramref name="tip"/> while the pointer is
    /// over that header. Called again, it replaces the texts.
    /// </summary>
    public static void Columns(ListView lv, ToolTip tip, params string[] tips)
    {
        if (_columns.TryGetValue(lv, out var had)) { had.Texts = tips; return; }
        var h = new HeaderTips(lv, tip) { Texts = tips };
        _columns.Add(lv, h);
        lv.HandleCreated += (_, _) => h.Hook();
        lv.HandleDestroyed += (_, _) => h.ReleaseHandle();
        if (lv.IsHandleCreated) h.Hook();
    }

    /// <summary>A list's column tips (selftest), or null when it has none.</summary>
    public static IReadOnlyList<string>? ColumnsOf(ListView lv) => _columns.TryGetValue(lv, out var h) ? h.Texts : null;

    const int LvmGetHeader = 0x101F, HdmHitTest = 0x1206, WmMouseMove = 0x0200, WmMouseLeave = 0x02A3;

    [StructLayout(LayoutKind.Sequential)]
    struct HdHitTestInfo { public int X, Y; public uint Flags; public int Item; }

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    private static partial nint SendMessage(nint hwnd, int msg, nint w, nint l);
    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    private static partial nint SendMessage(nint hwnd, int msg, nint w, ref HdHitTestInfo l);

    /// <summary>Watches a list's header window (a child window of the list, not a WinForms control) for the pointer.</summary>
    sealed class HeaderTips(ListView lv, ToolTip tip) : NativeWindow
    {
        public string[] Texts = [];
        int _column = -1;

        public void Hook()
        {
            if (Handle != 0) ReleaseHandle();
            nint header = SendMessage(lv.Handle, LvmGetHeader, 0, 0);
            if (header != 0) AssignHandle(header);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmMouseMove) Move((short)(m.LParam & 0xFFFF), (short)((m.LParam >> 16) & 0xFFFF));
            else if (m.Msg == WmMouseLeave) { _column = -1; tip.Hide(lv); }
            base.WndProc(ref m);
        }

        void Move(int x, int y)
        {
            var hit = new HdHitTestInfo { X = x, Y = y };
            int col = SendMessage(Handle, HdmHitTest, 0, ref hit) >= 0 ? hit.Item : -1;
            if (col == _column) return;
            _column = col;
            tip.Hide(lv);
            if (col < 0 || col >= Texts.Length || Texts[col].Length == 0) return;
            tip.Show(Texts[col], lv, x + 12, y + lv.LogicalToDeviceUnits(24), tip.AutoPopDelay);
        }
    }
}
