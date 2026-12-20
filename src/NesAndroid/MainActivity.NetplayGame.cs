namespace NesAndroid;

// Netplay's game (protocol 8): a joiner gets the host's game loaded by the session (NetplayJoinProvider.cs); a game received from
// the host or patched for the session only is kept in memory and closed when the session ends (EmulatorHost.NetplayGame.cs).
public partial class MainActivity
{
    /// <summary>After netplay loaded or closed a game: the "running game" state (its document, patch and key), title and views. The
    /// last-game preference is left alone: the next start reopens the game the user opened, never one from a session.</summary>
    void AfterNetplayGameChanged()
    {
        if (_destroyed) return;
        ApplyConsoleControls(); // the session's game may be another console's (MainActivity.Consoles.cs)
        if (_host.NetplayGameUris is { } u && _host.IsLoaded)
        {
            _romUri = Android.Net.Uri.Parse(u.Rom);
            _patchUri = u.Patch == null ? null : Android.Net.Uri.Parse(u.Patch);
            _romKey = null;
            RefreshGameTitle();
        }
        else if (!_host.IsLoaded || _host.EphemeralName != null) // a game from the session, or none after it closed
        {
            _romUri = null; _patchUri = null; _romKey = null;
            if (_host.IsLoaded) _host.GameTitle = _host.EphemeralName;
        }
        else RefreshGameTitle(); // the game that was running, reloaded on the host's model
        UpdateOpenButton();
        UpdateNsfView();
    }
}
