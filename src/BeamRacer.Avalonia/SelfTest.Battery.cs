using NesEmu;

namespace BeamRacer.CrossPlatform;

// File > Battery Save (BatterySyncModel, shared with the Windows app): Export / Import greyed out with the reason for a game with
// no battery save, the saves folder, and the save sync folder (Settings > Saves and states): chosen through the folder dialog
// (BeamRacer's own save folder refused), synced at once, a saved state copied to it in the background, and Stop syncing.
static partial class SelfTest
{
    static void BatteryChecks(AppSession session, AppCommands commands, TestUi ui, List<MenuNode> menus, string rom)
    {
        var h = session.Host;
        var s = session.Settings;
        if (!commands.OpenGame(rom)) { Check(false, "battery: the NES test game opens"); return; }
        var battery = menus.First(m => m.Text == "_File").Items.First(n => n.Text == "_Battery Save");
        var export = battery.Items.First(n => n.Text == "_Export…");
        Check(!h.HasBattery && export.Enabled?.Invoke() == false && export.DisabledReason?.Invoke() == BatterySyncModel.NoBatteryReason,
            "battery: Export is greyed out with the reason for a game with no battery save");
        // the sync folder is set in Settings > Saves and states only: File > Battery Save keeps Sync now
        var model = new SettingsModel(s, h, new SettingsApp(commands), SettingApps.Avalonia);
        var syncRow = SettingsModel.Row("sync-folder");
        Check(!battery.Items.Any(n => n.Text.Contains("Sync folder", StringComparison.Ordinal) || n.Text.Contains("Stop s", StringComparison.Ordinal))
              && battery.Items.Any(n => n.Text == "Sync _now"), "sync: File > Battery Save has Sync now and no sync folder or Stop syncing item");
        ui.Files.Enqueue(Settings.SaveDir);
        model.Press(syncRow);
        PumpUntil(() => ui.Warning == BatterySyncModel.OwnFolder, 2000);
        Check(ui.Warning == BatterySyncModel.OwnFolder && s.SyncFolder == null, "sync: BeamRacer's own save folder is refused as the sync folder");
        string folder = Path.Combine(Path.GetTempPath(), "BeamRacer-avalonia-test-" + Environment.ProcessId, "sync");
        Directory.CreateDirectory(folder);
        ui.Files.Enqueue(folder);
        model.Press(syncRow);
        PumpUntil(() => ui.Last?.StartsWith("Save sync: ", StringComparison.Ordinal) == true, 4000);
        Check(s.SyncFolder == folder && ui.Last?.StartsWith("Save sync: ", StringComparison.Ordinal) == true, $"sync: the folder is set and synced at once ({ui.Last})");
        int Files() => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Count();
        int before = Files();
        commands.SelectSlot(7);
        commands.SaveState();
        PumpUntil(() => Files() > before, 6000);
        int files = Files();
        Check(files > before, $"sync: a state saved in a new slot reaches the sync folder in the background ({before} -> {files} files)");
        model.Press(SettingsModel.Row("sync-stop"));
        Check(s.SyncFolder == null && ui.Last == BatterySyncModel.SyncOff, "sync: Settings > Saves and states > Stop syncing turns it off");
        MemoryCardChecks(session, ui, menus);
    }

    /// <summary>File &gt; Memory cards: the item opens the manager; the window shows the running system's memory in two panes, in
    /// the dark theme, every control with a tip.</summary>
    static void MemoryCardChecks(AppSession session, TestUi ui, List<MenuNode> menus)
    {
        var item = menus.First(m => m.Text == "_File").Items.FirstOrDefault(n => n.Text == NesCore.MemoryCards.MemoryCardManager.MenuText.Replace('&', '_'));
        int before = ui.MemoryCardsShown;
        item?.Click?.Invoke();
        Check(item != null && ui.MemoryCardsShown == before + 1 && item.Description == NesCore.MemoryCards.MemoryCardManager.MenuTip,
            "memory cards: File > Memory cards opens the manager, with its description");
        var w = new MemoryCardsWindow(session, ui);
        w.Show();
        Pump();
        var (system, left, right, summary) = w.TestState();
        Check(system == NesCore.MemoryCards.MemoryCardManager.SystemName(NesCore.MemoryCards.CardSystem.PlayStation) && summary.Length > 0,
            $"memory cards: the window opens on the PlayStation cards with a summary under each card ({left} and {right} saves; {summary})");
        using (var shot = Shot(w, "avalonia-memory-cards")) Check(shot != null && DarkCorner(shot), "memory cards: the window is drawn in the dark theme");
        TipsAudit(w, "memory cards");
        w.Close();
    }
}
