using Avalonia.Threading;
using NesEmu;
using B = NesEmu.BatterySyncModel;

namespace BeamRacer.CrossPlatform;

// File > Battery Save's commands and the save sync around games (BatterySyncModel, shared with the Windows app): the game's
// newest save and states come from the sync folder before it loads, a saved state and the previous game go back in the
// background, and everything is synced at exit.
sealed partial class AppCommands
{
    /// <summary>File &gt; Battery Save &gt; Export….</summary>
    public async Task ExportBattery()
    {
        if (!Host.HasBattery) { ui.Status(B.NoBattery); return; }
        var (type, name) = B.ExportFile(Host);
        if (await ui.PickSaveFile(B.ExportTitle, type, name).ConfigureAwait(true) is not { } path) return;
        var (text, error) = B.Export(Host, path);
        if (error) ui.Warn("BeamRacer", text); else ui.Status(text);
    }

    /// <summary>File &gt; Battery Save &gt; Import… (asks before it overwrites the save and resets the game).</summary>
    public async Task ImportBattery()
    {
        if (!Host.HasBattery) { ui.Status(B.NoBattery); return; }
        if (await ui.PickFile(B.ImportTitle, [B.ImportType, ("All files", ["*.*"])], null).ConfigureAwait(true) is not { } path) return;
        var (data, refusal) = B.ReadImport(Host, path);
        if (data == null) { ui.Warn("BeamRacer", refusal ?? B.NoBattery); return; }
        if (!await ui.Ask("BeamRacer", B.ImportQuestion(Host)).ConfigureAwait(true)) return;
        var (text, error) = B.Import(Host, data);
        if (error) { if (Host.IsLoaded) ui.Warn("BeamRacer", text); } // a plugin fault has stopped the game and said so already
        else ui.Status(text);
    }

    /// <summary>File &gt; Battery Save &gt; Sync folder…: the folder, then a sync.</summary>
    public async Task ChooseSyncFolder()
    {
        if (await ui.PickFolder(B.SyncFolderTitle).ConfigureAwait(true) is not { } folder) return;
        if (B.SetSyncFolder(session.Settings, folder) is { } refusal) { ui.Warn("BeamRacer", refusal); return; }
        await SyncNow().ConfigureAwait(true);
    }

    /// <summary>File &gt; Battery Save &gt; Sync now (a newer save of the running game asks whether to use it now).</summary>
    public async Task SyncNow()
    {
        var (text, newer) = B.SyncNow(Host, session.Settings);
        ui.Status(text);
        if (!newer) return;
        bool use = await ui.Ask("BeamRacer - save sync", B.DownloadedQuestion(Host)).ConfigureAwait(true);
        string after = B.UseDownloaded(Host, use);
        if (after.Length > 0) ui.Status(after);
    }

    /// <summary>Before a game loads: its newest battery save and states from the sync folder.</summary>
    void SyncBeforeLoad(string path, string? patch)
    {
        if (B.BeforeLoad(session.Settings, EmulatorHost.RomNameFor(path, patch)) is { } text) ui.Status(text);
    }

    /// <summary>A sync in the background (after a state was saved, or for the previous game after a load).</summary>
    void SyncInBackground(string? game) => B.InBackground(session.Settings, game, t => Dispatcher.UIThread.Post(() => ui.Status(t)));
}
