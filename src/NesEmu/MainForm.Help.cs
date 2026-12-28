namespace NesEmu;

// Help > BeamRacer Help (F1) and the F1 context help of every other window (ContextHelp.cs): one help window, reused.
public sealed partial class MainForm
{
    HelpForm? _helpForm;

    /// <summary>Help > BeamRacer Help (F1): the help at the main window's page (the NSF or music player's while one shows, else
    /// the manual's contents). F1 is a menu shortcut, so a hotkey bound to F1 takes it first.</summary>
    ToolStripMenuItem BuildHelpItem()
    {
        ContextHelp.Open = t => ShowHelp(t);
        return new ToolStripMenuItem("BeamRacer &Help…", null, (_, _) => ShowHelp(ContextHelp.TopicFor(this)))
        {
            ShortcutKeys = Keys.F1,
            ToolTipText = "The user manual, tool tutorials and Lua manual, with search; works offline (F1).",
        };
    }

    /// <summary>1 while the NSF player shows instead of the picture, 2 while the music player does, else 0 (context help).</summary>
    internal int PlayerShowing => _nsfView.Visible ? 1 : _musicView.Visible ? 2 : 0;

    /// <summary>Opens the help window (one for the whole app) at a target ("manual/controls.md#players"). A help window that a
    /// modal dialog opened since has disabled is replaced, so F1 in that dialog gives a window that takes input.</summary>
    internal HelpForm ShowHelp(string target)
    {
        if (_helpForm is { IsDisposed: false, Usable: false }) { _helpForm.Close(); _helpForm.Dispose(); _helpForm = null; }
        if (_helpForm is not { IsDisposed: false })
        {
            _helpForm = new HelpForm(Icon);
            _helpForm.FormClosed += (_, _) => _helpForm = null;
            _helpForm.Show();
        }
        _helpForm.Open(target);
        if (_helpForm.WindowState == FormWindowState.Minimized) _helpForm.WindowState = FormWindowState.Normal;
        _helpForm.Activate();
        return _helpForm;
    }

    /// <summary>Selftest: the help window, if open.</summary>
    internal HelpForm? HelpWindow => _helpForm is { IsDisposed: false } f ? f : null;
}
