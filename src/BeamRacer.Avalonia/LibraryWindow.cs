using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using NesCore.Library;
using NesEmu;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// The game library, from the same scan as the Windows app's library (NesCore.Library: files placed by content, the
/// per-folder scan cache in the app's data folder, never in the game folder): the cached list shows at once, the folder is
/// rescanned in the background, and the cache is saved. Type to filter; Enter or a double click plays.
/// </summary>
sealed class LibraryWindow : Window
{
    readonly AppSession _session;
    readonly AppCommands _commands;
    readonly TextBox _filter = new() { Watermark = "Filter by title or system", Margin = new Avalonia.Thickness(8) };
    readonly ListBox _list = new();
    readonly TextBlock _status = new() { Margin = new Avalonia.Thickness(8, 4) };
    readonly CancellationTokenSource _cts = new();
    List<RomEntry> _entries = [];

    public LibraryWindow(AppSession session, AppCommands commands)
    {
        _session = session;
        _commands = commands;
        Title = "Library";
        Width = 640;
        Height = 600;
        var choose = new Button { Content = "Folder…", Margin = new Avalonia.Thickness(0, 8, 8, 8) };
        choose.Click += async (_, _) => await ChooseFolder().ConfigureAwait(true);
        var top = new DockPanel();
        DockPanel.SetDock(choose, Dock.Right);
        top.Children.Add(choose);
        top.Children.Add(_filter);
        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        dock.Children.Add(top);
        dock.Children.Add(_status);
        dock.Children.Add(_list);
        Content = dock;
        _filter.TextChanged += (_, _) => Refilter();
        _list.DoubleTapped += (_, _) => Play();
        _list.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Play(); e.Handled = true; } };
        _list.HorizontalAlignment = HorizontalAlignment.Stretch;
        _list.Background = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromUInt32(NesCore.Branding.Theme.Void)); // a list on Void, as in the Windows app
        ContextHelp.Attach(this, commands.Ui.ShowHelp); // F1: this window's page of the help
        Closed += (_, _) => { _cts.Cancel(); _cts.Dispose(); };
        Opened += (_, _) => Start(session.Settings.Library.EffectiveFolder);
    }

    async Task ChooseFolder()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Game folder", AllowMultiple = false }).ConfigureAwait(true);
        if (picked.Count == 0 || picked[0].TryGetLocalPath() is not { } folder) return;
        _commands.Set(s => s.Library.Folder = folder);
        Start(folder);
    }

    void Start(string? folder)
    {
        if (folder == null || !Directory.Exists(folder)) { _status.Text = "Choose the folder your games are in (Folder…)."; return; }
        _status.Text = "Reading the library…";
        var ct = _cts.Token;
        string cacheFile = Path.Combine(Settings.DataDir, "library-cache", ScanCache.FileNameFor(folder));
        var thread = new Thread(() =>
        {
            ScanCache cache;
            try { cache = ScanCache.Load(cacheFile, folder); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { cache = new ScanCache(folder); }
            if (cache.Count > 0) Show(RomIndex.FromCache(folder, cache), "checking for changes…", ct);
            RomIndex? result = null;
            string? error = null;
            try { result = RomIndex.Scan(folder, cache, null, ct); }
            catch (OperationCanceledException) { return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { error = e.Message; }
            try { Directory.CreateDirectory(Path.GetDirectoryName(cacheFile)!); cache.Save(cacheFile); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // the next open scans again
            if (result != null) Show(result, "", ct);
            else Dispatcher.UIThread.Post(() => _status.Text = "Could not scan the library: " + error);
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Library folder scan" };
        thread.Start();
    }

    void Show(RomIndex index, string note, CancellationToken ct) => Dispatcher.UIThread.Post(() =>
    {
        if (ct.IsCancellationRequested) return;
        _entries = index.Entries.Where(e => e.FullPath != null && !e.IsPatched).OrderBy(e => e.SortTitle.Length > 0 ? e.SortTitle : e.Title, StringComparer.OrdinalIgnoreCase).ToList();
        Refilter();
        _status.Text = $"{_entries.Count} games" + (note.Length > 0 ? " - " + note : "");
    });

    void Refilter()
    {
        string f = _filter.Text ?? "";
        _list.ItemsSource = _entries
            .Where(e => f.Length == 0 || e.Title.Contains(f, StringComparison.OrdinalIgnoreCase) || e.SystemLabel.Contains(f, StringComparison.OrdinalIgnoreCase))
            .Select(e => new Row(e)).ToList();
    }

    void Play()
    {
        if (_list.SelectedItem is not Row r || r.Entry.FullPath is not { } path) return;
        if (!File.Exists(path)) { _status.Text = "File not found: " + path; return; }
        _session.Settings.Library.State.MarkPlayed(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), 2000, RomIndex.KeyForFile(path), RomIndex.PathKey(path));
        _commands.OpenGame(path);
        Close();
    }

    sealed record Row(RomEntry Entry)
    {
        public override string ToString() => Entry.Title + "  -  " + Entry.SystemLabel + (Entry.Region.Length > 0 ? " (" + Entry.Region + ")" : "");
    }
}
