using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using NesCore.Library;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// The library's actions, as the Windows app's LibraryForm: play (a patched game with its patch), favourites, the right-click menu
// (recently played, apply a patch, rename or forget a patched game, open the folder, copy the path) and the preview (a picture of the
// game, else its box art when the download is on: NesCore.Library.BoxArtCache, only the game's name is sent).
sealed partial class LibraryWindow
{
    readonly ContextMenu _menu = new();
    string? _previewFor;
    Dictionary<string, string>? _shots;
    Bitmap? _previewBitmap;
    static BoxArtCache? _boxArt;
    static BoxArtCache BoxArtCache => _boxArt ??= new BoxArtCache(Settings.BoxArtDir);

    /// <summary>The preview shows a picture (selftest).</summary>
    public bool PreviewShown => _preview.Source != null;

    /// <summary>The right-click menu's items for the selected game (selftest), or none.</summary>
    public IReadOnlyList<string> ContextItems => BuildContextMenu() ? _menu.Items.OfType<MenuItem>().Select(i => i.Header as string ?? "").ToList() : [];

    /// <summary>Plays the selected game (or the first): a patched game with its patch; a file no longer there says so.</summary>
    public void OpenSelected()
    {
        var e = SelectedEntry ?? (_rows.Count > 0 ? _rows[0] : null);
        if (e?.Patched is { } pg)
        {
            if (!File.Exists(pg.Rom) || !File.Exists(pg.Patch))
            {
                _ = Dialogs.Tell(this, "Library", "\"" + pg.Name + "\" cannot be opened:\n\n" + LibraryText.MissingText(pg) +
                    "\n\nPut the file back, or right-click > Remove from library to forget this patched game.");
                _patchedDirty = true;
                Refilter();
                return;
            }
            Play(pg.Rom, pg.Patch);
            return;
        }
        if (e?.FullPath == null) return;
        if (!File.Exists(e.FullPath)) { _ = Dialogs.Tell(this, "Library", "File not found:\n" + e.FullPath + "\n\nThe index may be out of date (F5 reloads it)."); return; }
        Play(e.FullPath, null);
    }

    /// <summary>Opens the game in the main window (after this event: closing the window inside the list's own handler is not safe)
    /// and closes the library when it opened.</summary>
    void Play(string rom, string? patch) => Dispatcher.UIThread.Post(() => { if (_commands.OpenGame(rom, null, patch)) Close(); });

    /// <summary>Ctrl+D: the selected game in or out of the favourites.</summary>
    public void ToggleFavourite()
    {
        if (SelectedEntry is not RomEntry e) return;
        int keep = _list.SelectedIndex;
        // a game's row: its star stands for every version, so it goes from all of them (LibraryWindow.Groups.cs)
        if (!RowIsVersion(keep) && RowGroup(keep) is { } g && e.Patched == null && AnyFavourite(g))
            foreach (var v in g.Versions) { if (State.IsFavourite(v)) State.ToggleFavourite(v); }
        else State.ToggleFavourite(e);
        _session.Settings.Save();
        if (ShownView == "*fav") Refilter();
        else
        {
            _list.ItemsSource = ListRows(); // the star column
            if (keep >= 0) Select(keep);
            UpdateStatus();
            _previewFor = null;
            UpdatePreview();
        }
    }

    bool BuildContextMenu()
    {
        _menu.Items.Clear();
        if (SelectedEntry is not RomEntry e) return false;
        MenuItem Item(string text, Action click, string? gesture = null, string? tip = null, bool enabled = true)
        {
            var it = new MenuItem { Header = text, IsEnabled = enabled };
            if (gesture != null) it.InputGesture = KeyGesture.Parse(gesture);
            if (tip != null) it.PointerEntered += (_, _) => _status.Text = tip;
            it.Click += (_, _) => click();
            _menu.Items.Add(it);
            return it;
        }
        Item("_Play", OpenSelected, "Enter").FontWeight = Avalonia.Media.FontWeight.Bold;
        Item(FavouriteShown(_list.SelectedIndex, e) ? "Remove from _favourites" : "Add to _favourites", ToggleFavourite, "Ctrl+D");
        AddGroupMenuItems((text, click, gesture, tip, enabled) => Item(text, click, gesture, tip, enabled)); // a game's versions and its default
        if (State.LastPlayed(e) > 0)
            Item("Remove from _recently played", () =>
            {
                if (e.Patched != null) { e.Patched.LastPlayed = 0; _patchedDirty = true; }
                else { State.Played.Remove(e.Key); State.Played.Remove(e.PathKey); }
                _session.Settings.Save();
                Refilter();
            });
        _menu.Items.Add(new Separator());
        if (e.Patched is { } pg)
        {
            Item("Re_name…", () => _ = RenamePatched(pg), "F2");
            Item("Remove from _library", () => _ = ForgetPatched(pg), tip: "Forgets this game + patch; the game, the patch and the saves stay on disk.");
            Item("Show the _patch file", () => ShowFile(pg.Patch), enabled: File.Exists(pg.Patch));
            Item("Open the game's _folder", () => ShowFile(pg.Rom), enabled: File.Exists(pg.Rom));
            Item("_Copy the paths", () => _ = Clipboard?.SetTextAsync(pg.Rom + Environment.NewLine + pg.Patch));
            return true;
        }
        Item("_Apply a patch…", () => _ = ApplyPatchTo(e), tip: "Play this game with an IPS, UPS or BPS patch; it keeps its own saves.");
        _menu.Items.Add(new Separator());
        Item("Open the containing _folder", () => { if (e.FullPath != null) ShowFile(e.FullPath); });
        Item("_Copy the path", () => { if (e.FullPath != null) _ = Clipboard?.SetTextAsync(e.FullPath); });
        return true;
    }

    /// <summary>Opens the folder a file is in (the system's file manager).</summary>
    void ShowFile(string path)
    {
        if (Path.GetDirectoryName(path) is { } dir && Directory.Exists(dir)) _ = Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(dir));
    }

    async Task ApplyPatchTo(RomEntry e)
    {
        if (e.FullPath == null || !File.Exists(e.FullPath)) { await Dialogs.Tell(this, "Library", "File not found:\n" + e.FullPath).ConfigureAwait(true); return; }
        string rom = e.FullPath;
        string? patch = await _commands.Ui.PickFile("Apply a patch to " + e.Title, AppCommands.PatchTypes, Path.GetDirectoryName(rom)).ConfigureAwait(true);
        if (patch != null) Play(rom, patch);
    }

    async Task RenamePatched(PatchedGame g)
    {
        string? name = await Dialogs.Prompt(this, "Rename patched game", "Name", g.Name).ConfigureAwait(true);
        if (name == null) return;
        name = name.Trim();
        g.Name = name.Length > 0 ? name : PatchedGame.DefaultName(g.Rom, g.Patch);
        _previewFor = null;
        _session.Settings.Save();
        _patchedDirty = true;
        Refilter();
    }

    async Task ForgetPatched(PatchedGame g)
    {
        if (!await Dialogs.Ask(this, "Library", $"Remove \"{g.Name}\" from the library?\n\nThis forgets the game + patch combination. The game, the patch and the saves stay " +
                "on disk; applying the patch again brings it back.").ConfigureAwait(true)) return;
        _session.Settings.ForgetPatched(g);
        _session.Settings.Save();
        _patchedDirty = true;
        BuildViews();
        Refilter();
    }

    async Task SetBoxArt(bool on)
    {
        if (on && !await Dialogs.Ask(this, "BeamRacer - box art", "Show cover pictures from the libretro-thumbnails collection (on GitHub) in the preview?\n\n" +
                "Only the name of the selected game is sent (to find its picture); pictures are cached in BeamRacer's settings folder.").ConfigureAwait(true)) return;
        L.BoxArt = on;
        _session.Settings.Save();
        BuildFolderMenu();
        _previewFor = null;
        UpdatePreview();
    }

    // ------------------------------------------------------------------ preview

    void ClearPreview()
    {
        _preview.Source = null;
        _previewBitmap?.Dispose();
        _previewBitmap = null;
    }

    void SetPreviewImage(string path)
    {
        try
        {
            var b = new Bitmap(path);
            ClearPreview();
            _previewBitmap = b;
            _preview.Source = b;
            _previewNote.Text = "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException) { } // no picture
    }

    void UpdatePreview()
    {
        var e = SelectedEntry;
        if (e != null && e.File == _previewFor) return;
        _previewFor = e?.File;
        ClearPreview();
        if (e == null) { _previewNote.Text = ""; if (_index != null) _details.Text = _rows.Count == 0 ? "Nothing matches." : ""; return; }
        _previewNote.Text = "No screenshot";
        if (LibraryText.FindImage(e, () => _shots ??= LibraryText.ScreenshotIndex()) is { } img) SetPreviewImage(img);
        else if (L.BoxArt) ShowBoxArt(e);
        _details.Text = string.Join("\n", LibraryText.Details(e, State, _missing.Contains(e)).Concat(GroupDetails(e)));
    }

    /// <summary>The box art: the cached picture at once, else downloads it and shows it if the game is still selected.</summary>
    void ShowBoxArt(RomEntry e)
    {
        var names = LibraryText.BoxArtNames(e);
        if (names.Count == 0) return;
        var cache = BoxArtCache;
        if (cache.CachedPath(names) is { } hit) { SetPreviewImage(hit); return; }
        if (cache.KnownMissing(names)) return;
        string want = e.File;
        _ = Task.Run(async () =>
        {
            var p = await cache.GetAsync(names).ConfigureAwait(false);
            if (p != null) Dispatcher.UIThread.Post(() => { if (_previewFor == want && _preview.Source == null) SetPreviewImage(p); });
        });
    }
}
