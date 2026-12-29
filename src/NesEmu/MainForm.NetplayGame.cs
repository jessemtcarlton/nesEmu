using NesCore.NetplayContent;

namespace NesEmu;

// Netplay's game (protocol 8): the joiner finds the host's game in the library and recent files by content, receives the host's
// patch (kept in the data folder or used for the session only) or, when the host offers it and the user accepts, the game itself
// (kept in memory only). The host can offer its game only after confirming, per session, that it may share the file, and only
// with Settings > Netplay > Allow sending games to players on.
public sealed partial class MainForm
{
    NoIntroDat? _dat;
    string? _datFolder;

    /// <summary>No-Intro DATs from Settings > Library and folders > Game names from No-Intro DATs (null = not configured).</summary>
    NoIntroDat? Dat
    {
        get
        {
            string f = _settings.NetplayDatFolder;
            if (!string.Equals(f, _datFolder, StringComparison.Ordinal)) { _datFolder = f; _dat = NoIntroDat.Open(f); }
            return _dat;
        }
    }

    /// <summary>After a netplay session loaded or closed a game: the title, the console's menus and the window size.</summary>
    void AfterNetplayGameChanged()
    {
        RefreshGameName();
        UpdateSystemUi();
        UpdateNsfView();
        UpdatePauseText();
        UpdateTitle();
        _display.Invalidate();
    }

    /// <summary>The joiner's side of the game search (the shared NetplayJoinProvider): its questions as message boxes over the
    /// dialog (or the selftest's answers), and the window brought up to date after the load.</summary>
    NetplayJoinProvider JoinProvider(Func<IWin32Window> owner) => new(Host, _settings, Dat, (text, title) =>
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        BeginInvokeSafe(() =>
        {
            if (TestAnswer != null) { tcs.TrySetResult(TestAnswer(text)); return; }
            var r = MessageBox.Show(owner(), text, title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            tcs.TrySetResult(r == DialogResult.Yes);
        });
        return tcs.Task;
    }, (load, kept) => BeginInvokeSafe(() =>
    {
        if (kept != null) { _settings.RememberPatched(load.Base!.Candidate.Key, kept, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()); _settings.Save(); }
        AfterNetplayGameChanged();
    }));
}
