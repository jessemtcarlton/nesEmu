using System.Drawing.Drawing2D;
using NesCore;
using NesCore.Systems;

namespace NesEmu;

/// <summary>
/// The controller setup's drawing of an emulated keyboard (from the core's <see cref="InputKeyboard"/>): every key with its legend
/// and, below it, the PC keys bound to it. Click a key, then press the PC key for it (Esc cancels; every PC key binds, Delete
/// included); right-click a key, or press the Menu key or Shift+F10 over it when no key waits, for Clear or Default. The host keys are by position (<see cref="HidKeys"/>).
/// </summary>
public sealed class KeyboardBindingControl : Control
{
    readonly InputKeyboard _kb;
    KeyboardBindings _bindings;
    KeyboardKey? _waiting, _hover, _menuKey;
    readonly ContextMenuStrip _menu = new();

    public KeyboardBindingControl(InputKeyboard keyboard, KeyboardBindings bindings)
    {
        _kb = keyboard ?? throw new ArgumentNullException(nameof(keyboard));
        _bindings = (bindings ?? KeyboardBindings.Defaults).Clone();
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        BackColor = Theme.Void;
        _menu.Items.Add(new ToolStripMenuItem("Clear (no PC key)", null, (_, _) => { if (_menuKey is { } k) ClearKey(k); }));
        _menu.Items.Add(new ToolStripMenuItem("Default", null, (_, _) => { if (_menuKey is { } k) DefaultKey(k); }));
    }

    /// <summary>The bindings as edited.</summary>
    public KeyboardBindings Bindings => _bindings;

    /// <summary>Raised with a message for the status line.</summary>
    public event Action<string>? Status;

    /// <summary>Back to the keyboard's defaults.</summary>
    public void ResetAll() { _bindings = KeyboardBindings.Defaults; _waiting = null; Invalidate(); Status?.Invoke("Keyboard: every key back to its default PC key"); }

    float Unit => Math.Min((Width - 8) / _kb.Width, (Height - 8) / _kb.Height);

    RectangleF KeyRect(KeyboardKey k)
    {
        float u = Unit;
        return new RectangleF(4 + k.X * u + 1, 4 + k.Y * u + 1, k.W * u - 2, k.H * u - 2);
    }

    KeyboardKey? KeyAt(Point p)
    {
        foreach (var k in _kb.Keys) if (KeyRect(k).Contains(p)) return k;
        return null;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        float u = Unit;
        var legend = Theme.Font(FontRole.Body, Math.Clamp(u / 5.2f, 5f, 10f));
        var small = Theme.Font(FontRole.Body, Math.Clamp(u / 6.5f, 4.5f, 8f));
        using var edge = new Pen(Theme.Edge);
        using var wait = new Pen(Theme.Amber, 2);
        using var hover = new Pen(Theme.Cyan, 1.5f);
        using var face = new SolidBrush(Theme.Raised);
        using var ink = new SolidBrush(Theme.Ink);
        using var dim = new SolidBrush(Theme.Dim);
        using var cyan = new SolidBrush(Theme.Cyan);
        foreach (var k in _kb.Keys)
        {
            var r = KeyRect(k);
            g.FillRectangle(face, r);
            g.DrawRectangle(k == _waiting ? wait : k == _hover ? hover : edge, r.X, r.Y, r.Width, r.Height);
            if (k.Shifted != null) g.DrawString(k.Shifted, small, dim, r.X + 2, r.Y + 1);
            g.DrawString(k.Label, legend, ink, r.X + 2, r.Y + (k.Shifted != null ? small.Height : 1));
            var hosts = _bindings.For(k);
            string bound = k == _waiting ? "press…" : hosts.Length == 0 ? "-" : string.Join(" ", hosts.Select(HidKeys.Name));
            var sz = g.MeasureString(bound, small);
            g.DrawString(bound, small, k == _waiting ? cyan : hosts.Length == 0 ? dim : cyan, r.X + 2, r.Bottom - sz.Height - 1);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var k = KeyAt(e.Location);
        if (k != _hover) { _hover = k; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        Focus();
        var k = KeyAt(e.Location);
        if (k == null) { _waiting = null; Invalidate(); return; }
        if (e.Button == MouseButtons.Right)
        {
            ShowKeyMenu(k, e.Location);
            return;
        }
        Wait(k);
    }

    /// <summary>The Clear and Default menu for a key, at a point of this control (right-click, the Menu key, Shift+F10).</summary>
    internal void ShowKeyMenu(KeyboardKey k, Point at)
    {
        SetMenuKey(k);
        _menu.Show(this, at);
    }

    /// <summary>The key the menu acts on (selftest: the items are clicked without showing the menu).</summary>
    internal void SetMenuKey(KeyboardKey k)
    {
        _waiting = null;
        _menuKey = k;
        Invalidate();
    }

    /// <summary>The menu's items, Clear then Default (selftest).</summary>
    internal ToolStripItemCollection MenuItemsForTest => _menu.Items;

    /// <summary>The key a menu key (the Menu key or Shift+F10) opens the menu for: the hovered key, and only while no key waits (a
    /// waiting key takes every PC key, the menu keys included). Null for any other key or when no key is under the pointer.</summary>
    internal KeyboardKey? MenuTargetFor(Keys keyData)
    {
        bool menuKey = (keyData & Keys.KeyCode) == Keys.Apps || ((keyData & Keys.KeyCode) == Keys.F10 && (keyData & Keys.Shift) != 0);
        return menuKey && _waiting == null ? _hover : null;
    }

    /// <summary>The hovered key, as the pointer would set it (selftest: the menu keys act on it).</summary>
    internal void SetHoverForTest(KeyboardKey? k) => _hover = k;

    /// <summary>Waits for the PC key for a key (Esc cancels).</summary>
    internal void Wait(KeyboardKey k)
    {
        _waiting = k;
        Status?.Invoke($"Press the PC key for {k.Label} (Esc cancels)");
        Invalidate();
    }

    /// <summary>The key has no PC key (right-click, Clear).</summary>
    internal void ClearKey(KeyboardKey k)
    {
        _bindings.Set(k, []);
        _waiting = null;
        Invalidate();
        Status?.Invoke($"{k.Label}: no PC key");
    }

    /// <summary>The key goes back to its default PC key (right-click, Default).</summary>
    internal void DefaultKey(KeyboardKey k)
    {
        _bindings.Set(k, k.DefaultHosts);
        _waiting = null;
        Invalidate();
        Status?.Invoke($"{k.Label}: back to {string.Join(" / ", _bindings.For(k).Select(HidKeys.Name))}");
    }

    protected override bool IsInputKey(Keys keyData) => _waiting != null || base.IsInputKey(keyData);

    /// <summary>A key went down while waiting: bind it (the form forwards keys while this control waits).</summary>
    public bool TakeKey(Keys keyData)
    {
        if (_waiting == null) return false;
        var k = _waiting;
        int vk = (int)(keyData & Keys.KeyCode);
        if (vk == (int)Keys.Escape) { _waiting = null; Invalidate(); Status?.Invoke("Cancelled"); return true; }
        int hid = vk switch
        {
            0x10 => HidKeyboard.Down(HidKeys.RightShift) ? HidKeys.RightShift : HidKeys.LeftShift,
            0x11 => HidKeyboard.Down(HidKeys.RightControl) ? HidKeys.RightControl : HidKeys.LeftControl,
            0x12 => HidKeyboard.Down(HidKeys.RightAlt) ? HidKeys.RightAlt : HidKeys.LeftAlt,
            _ => HidKeyboard.FromVirtualKey(vk),
        };
        if (hid == 0) { Status?.Invoke("That key cannot be used"); return true; }
        foreach (var other in _kb.Keys) // one PC key, one machine key: take it from the key that had it
            if (other != k && _bindings.For(other).Contains(hid)) _bindings.Set(other, [.. _bindings.For(other).Where(h => h != hid)]);
        _bindings.Set(k, [hid]);
        _waiting = null;
        Invalidate();
        Status?.Invoke($"{k.Label} = {HidKeys.Name(hid)}");
        return true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (MenuTargetFor(e.KeyData) is { } target)
        {
            ShowKeyMenu(target, new Point(Math.Max(0, (int)KeyRect(target).Right - 8), (int)KeyRect(target).Bottom - 4));
            e.Handled = e.SuppressKeyPress = true;
            return;
        }
        if (TakeKey(e.KeyData)) { e.Handled = e.SuppressKeyPress = true; return; }
        base.OnKeyDown(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _menu.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnMouseLeave(EventArgs e) { _hover = null; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnResize(EventArgs e) { Invalidate(); base.OnResize(e); }
}
