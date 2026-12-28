using Avalonia.Threading;
using NesCore.NetplayContent;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// The Netplay menu, as the Windows app's MainForm.Movie.cs / MainForm.Pal60.cs / MainForm.NetplayGame.cs: host and join (the
// NetplayWindow, on the shared NetplayDialog model and NetplayJoinProvider), disconnect, the session speed, statistics, sending
// games and the No-Intro DAT folder. The protocol is the shared host's.
sealed partial class AppCommands
{
    NoIntroDat? _dat;
    string? _datFolder;
    bool _netplayHooked;

    /// <summary>The dialog's last choices (this run only, as the Windows app keeps them).</summary>
    public string LastNetplayAddress { get; set; } = "";
    public int LastNetplayDelay { get; set; }
    public int LastNetplayMode { get; set; }
    public int LastNetplayPlayers { get; set; }
    public string LastNetplaySpeed { get; set; } = "100%";

    /// <summary>No-Intro DATs from Netplay &gt; Game names (null = not configured).</summary>
    public NoIntroDat? NetplayDat
    {
        get
        {
            string f = Session.Settings.NetplayDatFolder;
            if (!string.Equals(f, _datFolder, StringComparison.Ordinal)) { _datFolder = f; _dat = NoIntroDat.Open(f); }
            return _dat;
        }
    }

    /// <summary>When a session ends: the user's own devices and sprite settings come back, and a game the host sent is closed.</summary>
    public void HookNetplay()
    {
        if (_netplayHooked) return;
        _netplayHooked = true;
        Host.NetplayEnded += () => Dispatcher.UIThread.Post(() =>
        {
            SetInputConfig(Session.ManualInput, false);
            Host.RemoveSpriteLimit = Session.Settings.RemoveSpriteLimit;
            Host.EmulateOamCorruption = Session.Settings.EmulateOamCorruption;
            NetplayGameChanged?.Invoke();
        });
    }

    /// <summary>Raised on the UI thread when a netplay session loaded or closed a game.</summary>
    public event Action? NetplayGameChanged;

    /// <summary>The joiner's game search, its questions put by <paramref name="ask"/> (text, title).</summary>
    public NetplayJoinProvider JoinProvider(Func<string, string, Task<bool>> ask) => new(Host, Session.Settings, NetplayDat, ask, (load, kept) => Dispatcher.UIThread.Post(() =>
    {
        if (kept != null) { Session.Settings.RememberPatched(load.Base!.Candidate.Key, kept, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()); Session.Settings.Save(); }
        NetplayGameChanged?.Invoke();
    }));

    /// <summary>Netplay &gt; Disconnect.</summary>
    public void DisconnectNetplay()
    {
        Host.DisconnectNetplay();
        ui.Status("Netplay: disconnected");
    }

    /// <summary>Netplay &gt; Session speed (the host only).</summary>
    public void SetSessionSpeed(int percent)
    {
        if (Host.Netplay is not { } np) return;
        ui.Status(Host.SetSessionSpeed(percent, np.Pal60) is { } err ? err : $"Session speed {percent}% from the next moment on (all players)");
    }

    /// <summary>Netplay &gt; Allow sending games to players (host).</summary>
    public void ToggleNetplayRomSending() => Set(s => s.NetplayRomSending = !s.NetplayRomSending);

    /// <summary>Netplay &gt; Game names from No-Intro DATs.</summary>
    public async void ChooseNetplayDatFolder()
    {
        string? folder = await ui.PickFolder("Folder with No-Intro DAT files (read only)").ConfigureAwait(true);
        if (folder == null) return;
        Set(s => s.NetplayDatFolder = folder);
        ui.Status("Netplay game names from the DATs in " + folder);
    }
}
