using Android.Content;

namespace NesAndroid;

// IPS / UPS / BPS patches as games of their own: menu Game > Patch (apply, remembered patches of this ROM, remove), opening a patched
// game from the library, the "Title [patch]" name, and the migration of the old silently applied per-ROM patch (PatchStore).
public partial class MainActivity
{
    /// <summary>Patch of the running game (a patched game), null = unpatched.</summary>
    Android.Net.Uri? _patchUri;
    /// <summary>RomIndex.KeyForRom of the running ROM (finds its remembered patches when opened through another uri).</summary>
    string? _romKey;

    void ShowMessage(string title, string text) =>
        new AlertDialog.Builder(this)!.SetTitle(title)!.SetMessage(text)!.SetPositiveButton("OK", (_, _) => { })!.Show();

    /// <summary>The running game's patched-game record, if it is one.</summary>
    PatchRecord? CurrentPatched => _patchUri != null && _romUri != null && _host.IsLoaded ? PatchStore.Find(this, _romUri.ToString()!, _patchUri.ToString()!) : null;

    /// <summary>Shown name: "Title [patch]" (or the name given in the library) for a patched game, else the ROM file name.</summary>
    void RefreshGameTitle()
    {
        if (!_host.IsLoaded) return;
        _host.GameTitle = CurrentPatched?.Name ?? (_patchUri != null ? NesCore.Library.PatchedGame.DefaultName(_host.RomName ?? "", _host.PatchName ?? "") : _host.RomName);
    }

    void MigrateOldPatches()
    {
        try
        {
            int n = PatchStore.MigrateOldPrefs(this, Store, FilesDir!.AbsolutePath, PrefUri, PrefPatch);
            if (n > 0)
                Toast.MakeText(this, n == 1 ? "Your patched game is now its own library entry (with a copy of its saves)."
                                            : n + " patched games are now their own library entries (with copies of their saves).", ToastLength.Long)!.Show();
        }
        catch { }
    }

    /// <summary>Runs <paramref name="go"/> at once, or after a confirmation when more than a minute has been played (battery saved first).</summary>
    void ConfirmRestart(string what, Action go)
    {
        if (!_host.IsLoaded || Interlocked.Read(ref _host.FramesRun) < 60 * 60) { go(); return; }
        _host.SaveBatteryLocked();
        new AlertDialog.Builder(this)!.SetTitle(what)!
            .SetMessage("This restarts the game. Progress since your last in-game save or save state is lost (the battery save is kept).\n\nContinue?")!
            .SetPositiveButton("Restart", (_, _) => go())!
            .SetNegativeButton("Cancel", (_, _) => { })!.Show();
    }

    void PickPatch()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantPersistableUriPermission);
        try { StartActivityForResult(intent, RequestPatch); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    /// <summary>Menu "Apply patch…" result: restart the running ROM with the patch.</summary>
    void OnPatchPicked(Android.Net.Uri patch)
    {
        try { ContentResolver!.TakePersistableUriPermission(patch, ActivityFlags.GrantReadUriPermission); } catch { }
        if (!_host.IsLoaded || _romUri == null) { Toast.MakeText(this, "Open a ROM first, then apply the patch", ToastLength.Long)!.Show(); return; }
        var rom = _romUri;
        ConfirmRestart("Apply patch", () => OpenPatched(rom, patch));
    }

    /// <summary>
    /// Opens ROM + patch as a patched game. The first time (not yet remembered, no save of its own) with a non-empty battery save of the
    /// unpatched ROM, offers to copy that save to the patched game (default: no).
    /// </summary>
    bool OpenPatched(Android.Net.Uri rom, Android.Net.Uri patch)
    {
        _host.SaveBatteryLocked(); // the running game may be this ROM: its save file is current before it is read below
        byte[]? old = null;
        try
        {
            string romName = DisplayName(rom), patchFile = PatchStore.DisplayName(this, patch, "patch.ips");
            var system = NesCore.Systems.RomFiles.SystemOfName(romName) ?? NesCore.Systems.ConsoleSystem.Nes; // .srm for the Super NES
            bool known = PatchStore.Find(this, rom.ToString()!, patch.ToString()!) != null;
            string baseSav = _host.SaveFileFor(EmulatorHost.SaveBaseFor(romName, null), system);
            string ownSav = _host.SaveFileFor(EmulatorHost.SaveBaseFor(romName, patchFile), system);
            if (!known && !File.Exists(ownSav) && File.Exists(baseSav))
            {
                old = File.ReadAllBytes(baseSav);
                if (old.All(b => b == 0)) old = null;
            }
        }
        catch { old = null; }
        if (!LoadRomFromUri(rom, patchUri: patch)) return false;
        if (old == null || !_host.HasBattery || old.Length != _host.BatterySize) return true;
        var save = old;
        var dlg = new AlertDialog.Builder(this)!.SetTitle("Copy battery save?")!
            .SetMessage("Copy the unpatched game's battery save to \"" + (_host.GameTitle ?? "the patched game") + "\"?\n\n" +
                        "The patched game keeps its own save file. Translations usually work with the original's save, ROM hacks often do not. " +
                        "The unpatched game's save is not changed.")!
            .SetPositiveButton("Copy save", (_, _) =>
            {
                try { _host.ImportBattery(save); Toast.MakeText(this, "Copied the save", ToastLength.Short)!.Show(); }
                catch (Exception ex) { Toast.MakeText(this, "The save was not copied: " + ex.Message, ToastLength.Long)!.Show(); }
            })!
            .SetNegativeButton("Don't copy", (_, _) => { })!.Create()!;
        dlg.DismissEvent += (_, _) => { if (_saveCopyDialog != dlg) return; _saveCopyDialog = null; GameDialogClosed(); }; // MainActivity.AutoStates.cs, a replaced dialog's late close ignored
        _saveCopyDialog = dlg;
        dlg.Show();
        return true;
    }

    /// <summary>Menu: switch the running ROM to a remembered patch.</summary>
    void SelectPatch(PatchRecord rec)
    {
        if (_romUri == null) return;
        var rom = rec.Game.Rom.Length > 0 && LibraryStore.CanRead(this, rec.Game.Rom) ? Android.Net.Uri.Parse(rec.Game.Rom)! : _romUri;
        ConfirmRestart("Switch patch", () => LoadRomFromUri(rom, patchUri: Android.Net.Uri.Parse(rec.Game.Patch)));
    }

    /// <summary>Menu: restart the running game without its patch (the unpatched ROM, with its own saves).</summary>
    void RemovePatch()
    {
        if (_romUri == null || _patchUri == null) return;
        var rom = _romUri;
        ConfirmRestart("Remove patch", () => LoadRomFromUri(rom));
    }

    /// <summary>Menu panel, Game section: the patch row.</summary>
    void BuildPatchRows()
    {
        Label("Patch (IPS / UPS / BPS)");
        var known = _host.IsLoaded && _romUri != null ? PatchStore.OfRom(this, _romUri.ToString()!, _romKey) : new List<PatchRecord>();
        if (known.Count > 0)
        {
            var names = new[] { "None (unpatched)" }.Concat(known.Select(k => k.Name)).ToArray();
            int Current() => _patchUri == null ? 0 : 1 + known.FindIndex(k => k.Game.Patch == _patchUri.ToString());
            Choice("Play as", names, Current, i =>
            {
                if (i == Current()) return;
                CloseMenu();
                if (i == 0) RemovePatch(); else SelectPatch(known[i - 1]);
            }, perRow: 1);
        }
        Row(PanelButton("Apply patch…", Leave(PickPatch), () => _romUri != null && _host.IsLoaded),
            PanelButton("Remove patch", Leave(RemovePatch), () => _patchUri != null && _host.IsLoaded));
        Caption(() => _patchUri != null && _host.IsLoaded ? "Patched with " + _host.PatchName + ": its own saves, states and cheats." :
                      _host.IsLoaded ? "A patched game gets its own library entry and saves." : "");
    }
}
