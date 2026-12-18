using NesCore;

namespace NesEmu.Viewers;

/// <summary>
/// Shares one <see cref="Debugger"/> (breakpoints, labels, CDL) between the debugger window and the Code/Data Logger window.
/// The debugger stays attached to the Nes while at least one window holds it.
/// </summary>
static class DebuggerHub
{
    static Debugger? _dbg;
    static int _refs;

    public static Debugger Acquire(EmulatorHost host)
    {
        lock (host.EmuLock)
        {
            _dbg ??= new Debugger(host.Nes);
            if (host.Nes.Debugger != _dbg) host.Nes.AttachDebugger(_dbg);
            _refs++;
            return _dbg;
        }
    }

    public static void Release(EmulatorHost host)
    {
        lock (host.EmuLock)
        {
            if (_refs > 0) _refs--;
            if (_refs > 0 || _dbg == null) return;
            if (_dbg.Broken) _dbg.Continue();
            _dbg.StopTrace();
            if (host.Nes.Debugger == _dbg) host.Nes.DetachDebugger();
        }
    }
}

/// <summary>Tiny modal input dialog: a few labelled text boxes plus OK / Cancel.</summary>
static class PromptDialog
{
    /// <summary>Returns the edited values (same order as <paramref name="fields"/>), or null if cancelled.</summary>
    public static string[]? Ask(IWin32Window? owner, string title, params (string Label, string Value)[] fields)
    {
        using var f = new Form
        {
            Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, Font = new Font("Segoe UI", 9f),
            ClientSize = new Size(440, 16 + fields.Length * 30 + 44),
        };
        var boxes = new TextBox[fields.Length];
        for (int i = 0; i < fields.Length; i++)
        {
            f.Controls.Add(new Label { Text = fields[i].Label, Left = 10, Top = 18 + i * 30, Width = 130, AutoEllipsis = true });
            boxes[i] = new TextBox { Left = 145, Top = 14 + i * 30, Width = 285, Text = fields[i].Value, Font = new Font("Consolas", 9.5f) };
            f.Controls.Add(boxes[i]);
        }
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 270, Top = 16 + fields.Length * 30 + 6, Width = 75 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 355, Top = ok.Top, Width = 75 };
        f.Controls.AddRange(new Control[] { ok, cancel });
        f.AcceptButton = ok; f.CancelButton = cancel;
        Theme.Apply(f);
        f.AutoScale96();
        if (boxes.Length > 0) { f.Shown += (_, _) => { boxes[0].Focus(); boxes[0].SelectAll(); }; }
        if (f.ShowDialog(owner) != DialogResult.OK) return null;
        return boxes.Select(b => b.Text).ToArray();
    }
}
