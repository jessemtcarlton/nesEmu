using NesCore;

namespace NesEmu.Viewers;

/// <summary>Base for debug windows: a UI timer that refreshes at ~16 Hz (override RefreshInterval). Never blocks the emulation thread.</summary>
public abstract class ViewerForm : Form
{
    protected readonly EmulatorHost Host;
    protected Nes Nes => Host.Nes;
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 60 };

    protected ViewerForm(EmulatorHost host, string title)
    {
        Host = host;
        Text = title;
        Font = new Font("Segoe UI", 9f);
        StartPosition = FormStartPosition.Manual;
        ShowIcon = false;
        _timer.Interval = RefreshInterval;
        _timer.Tick += (_, _) => SafeRefresh();
        Load += (_, _) => { SafeRefresh(); _timer.Start(); };
        FormClosed += (_, _) => _timer.Dispose();
    }

    /// <summary>Refresh now (also used by --selftest).</summary>
    public void SafeRefresh()
    {
        if (IsDisposed || !Visible && !Created) return;
        try { RefreshView(); }
        catch (Exception) { /* racy reads of live emulator state may fail transiently */ }
    }

    protected abstract void RefreshView();

    /// <summary>UI refresh period in ms (WinForms timers resolve to ~15.6 ms).</summary>
    protected virtual int RefreshInterval => 60;

    protected static void DoubleBuffer(Control c)
    {
        typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.SetValue(c, true);
    }
}
