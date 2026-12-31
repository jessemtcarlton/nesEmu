using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using NesCore.MemoryCards;
using NesEmu;
using Brand = NesCore.Branding.Theme;
using T = NesCore.MemoryCards.MemoryCardTexts;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// File &gt; Memory cards, as the Windows app's MemoryCardsForm: the shared NesCore.MemoryCards.MemoryCardManager in two panes
/// side by side (a card on each: this game's, another game's, the shared PlayStation cards or a file), the saves with their
/// animated PlayStation icons, and the copy, move, delete, undelete, format, check, import and export buttons. The running game's
/// memory is read-only.
/// </summary>
sealed class MemoryCardsWindow : Window
{
    readonly MemoryCardManager _m;
    readonly IAppUi _ui;
    readonly ComboBox _system = new() { MinWidth = 220 };
    readonly CheckBox _shared = new() { Content = Ps1CardChoice.SharedSettingText };
    readonly TextBlock _choiceLabel = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly ComboBox _choice = new() { MinWidth = 150 };
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    readonly Side _left, _right;
    readonly DispatcherTimer _anim = new() { Interval = TimeSpan.FromMilliseconds(280) };
    int _frame;
    bool _filling;

    sealed class Side
    {
        public required CardPane Pane;
        public readonly ComboBox Source = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
        public readonly ListBox List = new() { MinHeight = 240 };
        public readonly TextBlock Summary = new() { TextWrapping = TextWrapping.Wrap };
        public readonly List<BackupEntry> Rows = [];
        /// <summary>Each row's icon control and its frames.</summary>
        public readonly List<(Image View, WriteableBitmap[] Frames)> Icons = [];
        public IReadOnlyList<CardSource> Sources = [];
        public Button Copy = null!, Move = null!, Delete = null!, Undelete = null!, Format = null!, FormatSega = null!, ImportSave = null!, ExportSave = null!;
        public BackupEntry? Picked => List.SelectedIndex >= 0 && List.SelectedIndex < Rows.Count ? Rows[List.SelectedIndex] : null;
    }

    public MemoryCardsWindow(AppSession session, IAppUi ui)
    {
        _ui = ui;
        _m = new MemoryCardManager(new MemoryCardHost(session.Host, session.Settings));
        Title = T.Title;
        Width = 1040; Height = 640; MinWidth = 820; MinHeight = 460;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromUInt32(Brand.Night));
        _left = new Side { Pane = _m.Left };
        _right = new Side { Pane = _m.Right };
        ToolTip.SetTip(_system, T.SystemTip);
        ToolTip.SetTip(_shared, T.SharedTip);
        ToolTip.SetTip(_choice, T.ChoiceTip);
        _system.ItemsSource = _m.Systems.Select(MemoryCardManager.SystemName).ToList();
        _choice.ItemsSource = Ps1CardChoice.ChoiceNames;
        _system.SelectionChanged += (_, _) => { if (!_filling && _system.SelectedIndex >= 0) { _m.Choose(_m.Systems[_system.SelectedIndex]); Fill(); } };
        _shared.IsCheckedChanged += (_, _) =>
        {
            if (_filling) return;
            _m.SharedDefault = _shared.IsChecked == true;
            Say(CardResult.Ok(_m.SharedDefault ? "Games without their own choice use the shared cards from their next start." : "Games without their own choice use their own cards from their next start."));
        };
        _choice.SelectionChanged += (_, _) => { if (!_filling) Say(_m.SetChoice(_choice.SelectedIndex)); };
        var close = new Button { Content = "Close", IsCancel = true, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
        ToolTip.SetTip(close, T.CloseTip);
        close.Click += (_, _) => Close();

        var panes = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,*") };
        var l = BuildSide(_left, "Copy →", "Move →");
        var r = BuildSide(_right, "← Copy", "← Move");
        Grid.SetColumn(r, 2);
        panes.Children.Add(l);
        panes.Children.Add(r);
        // two rows: the system and the shared setting, then the game's own choice (its caption is long)
        var top = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { new TextBlock { Text = "System", VerticalAlignment = VerticalAlignment.Center }, _system, _shared } },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { _choiceLabel, _choice } },
            },
        };
        var bottom = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(close, Dock.Right);
        bottom.Children.Add(close);
        bottom.Children.Add(_status);
        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        top.Margin = new Thickness(0, 0, 0, 8);
        bottom.Margin = new Thickness(0, 8, 0, 0);
        root.Children.Add(top);
        root.Children.Add(bottom);
        root.Children.Add(panes);
        Content = root;
        _anim.Tick += (_, _) => { _frame++; Animate(_left); Animate(_right); };
        Closed += (_, _) => { _anim.Stop(); DropIcons(_left); DropIcons(_right); };
        _m.Start();
        Fill();
        _anim.Start();
    }

    Control BuildSide(Side s, string copy, string move)
    {
        var open = new Button { Content = "Open file…" };
        ToolTip.SetTip(open, T.OpenFileTip);
        ToolTip.SetTip(s.Source, T.SourceTip);
        ToolTip.SetTip(s.List, T.ListTip);
        open.Click += (_, _) => _ = OpenFile(s);
        s.Source.SelectionChanged += (_, _) =>
        {
            if (_filling || s.Source.SelectedIndex < 0 || s.Source.SelectedIndex >= s.Sources.Count) return;
            Say(_m.Show(s.Pane, s.Sources[s.Source.SelectedIndex]));
            Fill();
        };
        s.List.SelectionChanged += (_, _) => Enable(s);
        Button B(string text, string tip, Action act)
        {
            var b = new Button { Content = text };
            ToolTip.SetTip(b, tip);
            b.Click += (_, _) => act();
            return b;
        }
        s.Copy = B(copy, T.CopyTip, () => Picked(s, e => Task.FromResult<CardResult?>(_m.Copy(s.Pane, e.Id, false))));
        s.Move = B(move, T.MoveTip, () => Picked(s, e => Task.FromResult<CardResult?>(_m.Copy(s.Pane, e.Id, true))));
        s.Delete = B("Delete", T.DeleteTip, () => Picked(s, async e => await _ui.Ask(T.Title, T.DeleteQuestion(e.Title)).ConfigureAwait(true) ? _m.Delete(s.Pane, e.Id) : null));
        s.Undelete = B("Undelete", T.UndeleteTip, () => Picked(s, e => Task.FromResult<CardResult?>(_m.Undelete(s.Pane, e.Id))));
        s.Format = B("Format…", T.FormatTip, () => _ = Act(async () => await _ui.Ask(T.Title, T.FormatQuestion(s.Pane.Source?.Label ?? "")).ConfigureAwait(true) ? _m.Format(s.Pane) : null));
        s.FormatSega = B("Format for Sega's BIOS…", T.FormatSegaTip, () => _ = Act(async () => await _ui.Ask(T.Title, T.FormatQuestion(s.Pane.Source?.Label ?? "")).ConfigureAwait(true) ? _m.Format(s.Pane, true) : null));
        var check = B("Check", T.CheckTip, () => _ = Act(() => Task.FromResult<CardResult?>(_m.Check(s.Pane))));
        var importCard = B("Import card…", T.ImportCardTip, () => _ = ImportCard(s));
        var exportCard = B("Export card…", T.ExportCardTip, () => _ = ExportCard(s));
        s.ImportSave = B("Import save…", T.ImportSaveTip, () => _ = ImportSave(s));
        s.ExportSave = B("Export save…", T.ExportSaveTip, () => _ = ExportSave(s));
        var head = new DockPanel();
        DockPanel.SetDock(open, Dock.Right);
        open.Margin = new Thickness(8, 0, 0, 0);
        head.Children.Add(open);
        head.Children.Add(s.Source);
        var actions = new WrapPanel { Children = { s.Copy, s.Move, s.Delete, s.Undelete, check } };
        var files = new WrapPanel { Children = { importCard, exportCard, s.ImportSave, s.ExportSave, s.Format, s.FormatSega } };
        foreach (var b in actions.Children.Concat(files.Children)) b.Margin = new Thickness(0, 4, 6, 0);
        var dock = new DockPanel();
        foreach (var c in new Control[] { head, s.Summary, actions, files }) DockPanel.SetDock(c, c == head ? Dock.Top : Dock.Bottom);
        s.Summary.Margin = new Thickness(0, 6, 0, 0);
        head.Margin = new Thickness(0, 0, 0, 6);
        dock.Children.Add(head);
        dock.Children.Add(files);
        dock.Children.Add(actions);
        dock.Children.Add(s.Summary);
        dock.Children.Add(s.List);
        return dock;
    }

    void Say(CardResult? r)
    {
        if (r == null || r.Text.Length == 0) return;
        _status.Foreground = new SolidColorBrush(Color.FromUInt32(r.Error ? Brand.Amber : Brand.Ink));
        _status.Text = r.Text;
    }

    async Task Act(Func<Task<CardResult?>> act)
    {
        var r = await act().ConfigureAwait(true);
        Say(r);
        if (r != null) Fill();
    }

    void Picked(Side s, Func<BackupEntry, Task<CardResult?>> act)
    {
        if (s.Picked is not { } e) { Say(CardResult.Fail("Pick a save in the list first.")); return; }
        _ = Act(() => act(e));
    }

    IReadOnlyList<(string Name, string[] Patterns)> Types() => [T.CardFiles(_m.System), ("All files", ["*.*"])];

    async Task OpenFile(Side s)
    {
        if (await _ui.PickFile("Show a card file", Types(), null).ConfigureAwait(true) is not { } path) return;
        Say(_m.OpenFile(s.Pane, path, path));
        Fill();
    }

    async Task ImportCard(Side s)
    {
        if (_m.ReadOnlyReason(s.Pane) is { } why) { Say(CardResult.Fail(why)); return; }
        if (await _ui.PickFile("Import a card", Types(), null).ConfigureAwait(true) is not { } path) return;
        if (!await _ui.Ask(T.Title, T.ImportQuestion(s.Pane.Source?.Label ?? "")).ConfigureAwait(true)) return;
        await Act(() => Task.FromResult<CardResult?>(Read(path) is { } bytes ? _m.ImportCard(s.Pane, path, bytes) : CardResult.Fail("The file could not be read."))).ConfigureAwait(true);
    }

    async Task ExportCard(Side s)
    {
        if (s.Pane.Medium == null) { Say(CardResult.Fail("Choose a card first.")); return; }
        var type = _m.System == CardSystem.PlayStation ? ("Memory card (.mcr raw, .gme DexDrive)", new[] { "*.mcr", "*.mcd", "*.gme" }) : T.CardFiles(_m.System);
        if (await _ui.PickSaveFile("Export the card", type, T.ExportName(s.Pane, _m.System)).ConfigureAwait(true) is not { } path) return;
        var r = _m.ExportCard(s.Pane, path, out var bytes);
        if (bytes != null && !Write(path, bytes)) r = CardResult.Fail("The file could not be written.");
        Say(r);
    }

    async Task ImportSave(Side s)
    {
        if (await _ui.PickFile("Import a save", [("PlayStation save", ["*.mcs"]), ("All files", ["*.*"])], null).ConfigureAwait(true) is not { } path) return;
        await Act(() => Task.FromResult<CardResult?>(Read(path) is { } bytes ? _m.ImportSave(s.Pane, path, bytes) : CardResult.Fail("The file could not be read."))).ConfigureAwait(true);
    }

    async Task ExportSave(Side s)
    {
        if (s.Picked is not { } e) { Say(CardResult.Fail("Pick a save in the list first.")); return; }
        if (await _ui.PickSaveFile("Export the save", ("PlayStation save", ["*.mcs"]), e.Name + ".mcs").ConfigureAwait(true) is not { } path) return;
        var r = _m.ExportSave(s.Pane, e.Id, path, out var bytes);
        if (bytes != null && !Write(path, bytes)) r = CardResult.Fail("The file could not be written.");
        Say(r);
    }

    static byte[]? Read(string path)
    {
        try { return File.ReadAllBytes(path); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    static bool Write(string path, byte[] data)
    {
        try { NesCore.Sync.SaveSync.WriteAtomic(path, data); return true; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    void Fill()
    {
        _filling = true;
        try
        {
            _system.SelectedIndex = _m.Systems.ToList().IndexOf(_m.System);
            bool ps1 = _m.System == CardSystem.PlayStation;
            _shared.IsVisible = _choiceLabel.IsVisible = _choice.IsVisible = ps1;
            _shared.IsChecked = _m.SharedDefault;
            _choiceLabel.Text = T.ChoiceCaption(_m);
            _choice.IsEnabled = _m.ChoiceGame != null;
            _choice.SelectedIndex = _m.ChoiceIndex;
            FillSide(_left);
            FillSide(_right);
        }
        finally { _filling = false; }
    }

    void FillSide(Side s)
    {
        s.Sources = _m.Sources();
        var names = T.SourceNames(s.Sources).ToList();
        int at = s.Sources.ToList().FindIndex(x => x == s.Pane.Source || x.Path != null && x.Path == s.Pane.Source?.Path && x.Offset == s.Pane.Source.Offset);
        if (at < 0 && s.Pane.Source != null) { names.Add(s.Pane.Source.Label); at = names.Count - 1; }
        s.Source.ItemsSource = names;
        s.Source.SelectedIndex = at;
        s.Rows.Clear();
        DropIcons(s);
        var items = new List<Control>();
        var m = s.Pane.Medium;
        if (m != null)
        {
            foreach (var e in m.Entries)
            {
                s.Rows.Add(e);
                var frames = e.Icon.Select(Bitmap).ToArray();
                var img = new Image { Width = 32, Height = 32, Source = frames.Length > 0 ? frames[0] : null };
                RenderOptions.SetBitmapInterpolationMode(img, Avalonia.Media.Imaging.BitmapInterpolationMode.None);
                s.Icons.Add((img, frames));
                var row = T.Row(e);
                var brush = new SolidColorBrush(Color.FromUInt32(e.Deleted ? Brand.Dim : Brand.Ink));
                items.Add(new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8,
                    Children =
                    {
                        img,
                        new StackPanel
                        {
                            Children =
                            {
                                new TextBlock { Text = row[0], Foreground = brush },
                                new TextBlock { Text = $"{row[1]} · {row[3]}", Foreground = new SolidColorBrush(Color.FromUInt32(Brand.Dim)), FontSize = 11 },
                            },
                        },
                    },
                });
            }
        }
        s.List.ItemsSource = items;
        string? ro = _m.ReadOnlyReason(s.Pane);
        s.Summary.Text = m == null ? "No card." : m.Summary + (ro != null ? " Read-only: the game is running." : "");
        s.Summary.Foreground = new SolidColorBrush(Color.FromUInt32(ro != null && m != null ? Brand.Amber : Brand.Dim));
        Enable(s);
    }

    void Enable(Side s)
    {
        bool card = s.Pane.Medium != null, write = _m.ReadOnlyReason(s.Pane) == null, other = _m.Other(s.Pane).Medium != null && _m.ReadOnlyReason(_m.Other(s.Pane)) == null;
        bool ps1 = _m.System == CardSystem.PlayStation, picked = s.Picked is { Deleted: false };
        s.Copy.IsEnabled = picked && other;
        s.Move.IsEnabled = picked && other && write;
        s.Delete.IsEnabled = picked && write;
        s.Undelete.IsEnabled = s.Picked is { CanUndelete: true } && write;
        s.Format.IsEnabled = card && write;
        s.FormatSega.IsVisible = s.Pane.Medium?.Kind == BackupKind.SegaCdInternal;
        s.FormatSega.IsEnabled = card && write;
        s.ImportSave.IsVisible = s.ExportSave.IsVisible = ps1;
        s.ImportSave.IsEnabled = card && write;
        s.ExportSave.IsEnabled = picked;
    }

    static WriteableBitmap Bitmap(uint[] px)
    {
        var bmp = new WriteableBitmap(new PixelSize(16, 16), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using var fb = bmp.Lock();
        var row = new byte[16 * 4];
        for (int y = 0; y < 16; y++)
        {
            for (int x = 0; x < 16; x++)
            {
                uint c = px[y * 16 + x];
                row[x * 4] = (byte)c; row[x * 4 + 1] = (byte)(c >> 8); row[x * 4 + 2] = (byte)(c >> 16); row[x * 4 + 3] = (byte)(c >> 24);
            }
            System.Runtime.InteropServices.Marshal.Copy(row, 0, fb.Address + y * fb.RowBytes, row.Length);
        }
        return bmp;
    }

    static void DropIcons(Side s)
    {
        foreach (var (_, frames) in s.Icons) foreach (var f in frames) f.Dispose();
        s.Icons.Clear();
    }

    void Animate(Side s)
    {
        foreach (var (view, frames) in s.Icons)
            if (frames.Length > 1) view.Source = frames[_frame % frames.Length];
    }

    /// <summary>Selftest: the system shown, the saves in each pane, and the left pane's summary.</summary>
    internal (string System, int Left, int Right, string Summary) TestState() => (MemoryCardManager.SystemName(_m.System), _left.Rows.Count, _right.Rows.Count, _left.Summary.Text ?? "");
}
