using NesCore.MemoryCards;
using T = NesCore.MemoryCards.MemoryCardTexts;

namespace NesEmu;

/// <summary>
/// File &gt; Memory cards: the shared NesCore.MemoryCards.MemoryCardManager drawn as two panes side by side, each a card (this
/// game's, another game's, the shared PlayStation cards or a file) with its saves (the PlayStation icons animated), and the
/// copy, move, delete, undelete, format, check, import and export buttons. The running game's memory is read-only. Modeless.
/// </summary>
sealed class MemoryCardsForm : Form
{
    readonly MemoryCardManager _m;
    readonly ComboBox _system = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    readonly CheckBox _shared = new() { Text = Ps1CardChoice.SharedSettingText, AutoSize = true };
    readonly Label _choiceLabel = new() { AutoSize = true };
    readonly ComboBox _choice = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
    readonly Label _status = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    readonly Side _left, _right;
    readonly System.Windows.Forms.Timer _anim = new() { Interval = 280 };
    readonly ToolTip _tips;
    int _frame;
    bool _filling;

    /// <summary>One pane's controls (they are disposed with the form; the image list and the icons' bitmaps by <see cref="Dispose"/>).</summary>
    sealed class Side : IDisposable
    {
        public required CardPane Pane;
        public readonly ComboBox Source = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        public readonly ListView List = new() { View = View.Details, FullRowSelect = true, MultiSelect = false, Dock = DockStyle.Fill, HideSelection = false, ShowItemToolTips = true };
        public readonly ImageList Icons = new() { ImageSize = new Size(32, 32), ColorDepth = ColorDepth.Depth32Bit };
        public readonly Label Summary = new() { Dock = DockStyle.Bottom, Height = 34, AutoEllipsis = true };
        public readonly List<BackupEntry> Rows = [];
        /// <summary>The icons' bitmaps, in the image list's order: disposed when replaced or when the window closes.</summary>
        public readonly List<Bitmap> Owned = [];
        public IReadOnlyList<CardSource> Sources = [];
        public Button Copy = null!, Move = null!, Delete = null!, Undelete = null!, Format = null!, FormatSega = null!, ImportSave = null!, ExportSave = null!;
        public BackupEntry? Picked => List.SelectedIndices.Count > 0 && List.SelectedIndices[0] < Rows.Count ? Rows[List.SelectedIndices[0]] : null;

        public void Dispose()
        {
            Icons.Dispose();
            foreach (var b in Owned) b.Dispose();
            Owned.Clear();
            Source.Dispose(); List.Dispose(); Summary.Dispose(); // no-ops once the form disposed them
        }
    }

    public MemoryCardsForm(EmulatorHost host, Settings settings)
    {
        _m = new MemoryCardManager(new MemoryCardHost(host, settings));
        Text = T.Title;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(1000, 600);
        MinimumSize = new Size(820, 460);
        ShowInTaskbar = false;
        _tips = Tips.Of(this);
        _left = new Side { Pane = _m.Left };
        _right = new Side { Pane = _m.Right };

        _tips.SetToolTip(_system, T.SystemTip);
        _tips.SetToolTip(_shared, T.SharedTip);
        _tips.SetToolTip(_choice, T.ChoiceTip);
        foreach (var s in _m.Systems) _system.Items.Add(MemoryCardManager.SystemName(s));
        foreach (var n in Ps1CardChoice.ChoiceNames) _choice.Items.Add(n);
        _system.SelectedIndexChanged += (_, _) => { if (!_filling && _system.SelectedIndex >= 0) { _m.Choose(_m.Systems[_system.SelectedIndex]); Fill(); } };
        _shared.CheckedChanged += (_, _) => { if (_filling) return; _m.SharedDefault = _shared.Checked; Say(CardResult.Ok(_shared.Checked ? "Games without their own choice use the shared cards from their next start." : "Games without their own choice use their own cards from their next start.")); };
        _choice.SelectedIndexChanged += (_, _) => { if (!_filling) Say(_m.SetChoice(_choice.SelectedIndex)); };

        // the top row wraps on a narrow window: its controls never leave it
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 6, 8, 0), WrapContents = true };
        top.Controls.AddRange(new Control[] { new Label { Text = "System", AutoSize = true }, _system, _shared, _choiceLabel, _choice });

        var panes = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(6, 0, 6, 0) };
        panes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        panes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        panes.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // the panes fill the window's height, never more
        panes.Controls.Add(BuildSide(_left, "Copy →", "Move →"), 0, 0);
        panes.Controls.Add(BuildSide(_right, "← Copy", "← Move"), 1, 0);

        var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
        _tips.SetToolTip(close, T.CloseTip);
        close.Click += (_, _) => Close();
        CancelButton = close;
        var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, RowCount = 1, Padding = new Padding(10, 4, 8, 6) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Controls.Add(_status, 0, 0);
        bottom.Controls.Add(close, 1, 0);
        Controls.Add(panes);
        Controls.Add(top);
        Controls.Add(bottom);

        _anim.Tick += (_, _) => { _frame++; RedrawIcons(_left); RedrawIcons(_right); };
        FormClosed += (_, _) =>
        {
            _anim.Stop();
            _anim.Dispose();
            _left.Dispose();
            _right.Dispose();
        };
        Theme.Apply(this);
        this.AutoScale96();
        _m.Start();
        Fill();
        _anim.Start();
    }

    Control BuildSide(Side s, string copy, string move)
    {
        var box = new Panel { Dock = DockStyle.Fill, Padding = new Padding(4) };
        var open = new Button { Text = "Open file…", AutoSize = true, Dock = DockStyle.Right };
        var head = new Panel { Dock = DockStyle.Top, Height = 30, Padding = new Padding(0, 2, 0, 2) };
        head.Controls.Add(s.Source);
        head.Controls.Add(open);
        s.List.SmallImageList = s.Icons;
        for (int i = 0; i < T.Columns.Length; i++) s.List.Columns.Add(T.Columns[i], i switch { 0 => 190, 1 => 130, 2 => 50, _ => 150 });
        Tips.Columns(s.List, _tips, T.ColumnTips);
        _tips.SetToolTip(s.Source, T.SourceTip);
        _tips.SetToolTip(open, T.OpenFileTip);
        _tips.SetToolTip(s.List, T.ListTip);
        s.Source.SelectedIndexChanged += (_, _) =>
        {
            if (_filling || s.Source.SelectedIndex < 0 || s.Source.SelectedIndex >= s.Sources.Count) return;
            Say(_m.Show(s.Pane, s.Sources[s.Source.SelectedIndex]));
            Fill();
        };
        open.Click += (_, _) => OpenFile(s);
        s.List.SelectedIndexChanged += (_, _) => Enable(s);

        Button B(string text, string tip, Action act)
        {
            var b = new Button { Text = text, AutoSize = true };
            _tips.SetToolTip(b, tip);
            b.Click += (_, _) => act();
            return b;
        }
        s.Copy = B(copy, T.CopyTip, () => Picked(s, e => _m.Copy(s.Pane, e.Id, false)));
        s.Move = B(move, T.MoveTip, () => Picked(s, e => _m.Copy(s.Pane, e.Id, true)));
        s.Delete = B("Delete", T.DeleteTip, () => Picked(s, e => Ask(T.DeleteQuestion(e.Title)) ? _m.Delete(s.Pane, e.Id) : null));
        s.Undelete = B("Undelete", T.UndeleteTip, () => Picked(s, e => _m.Undelete(s.Pane, e.Id)));
        s.Format = B("Format…", T.FormatTip, () => Act(() => Ask(T.FormatQuestion(s.Pane.Source?.Label ?? "")) ? _m.Format(s.Pane) : null));
        s.FormatSega = B("Format for Sega's BIOS…", T.FormatSegaTip, () => Act(() => Ask(T.FormatQuestion(s.Pane.Source?.Label ?? "")) ? _m.Format(s.Pane, segaLayout: true) : null));
        var check = B("Check", T.CheckTip, () => Act(() => _m.Check(s.Pane)));
        var importCard = B("Import card…", T.ImportCardTip, () => ImportCard(s));
        var exportCard = B("Export card…", T.ExportCardTip, () => ExportCard(s));
        s.ImportSave = B("Import save…", T.ImportSaveTip, () => ImportSave(s));
        s.ExportSave = B("Export save…", T.ExportSaveTip, () => ExportSave(s));
        var row1 = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = true };
        row1.Controls.AddRange(new Control[] { s.Copy, s.Move, s.Delete, s.Undelete, check });
        var row2 = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = true };
        row2.Controls.AddRange(new Control[] { importCard, exportCard, s.ImportSave, s.ExportSave, s.Format, s.FormatSega });
        box.Controls.Add(s.List);
        box.Controls.Add(head);
        box.Controls.Add(s.Summary);
        box.Controls.Add(row1);
        box.Controls.Add(row2);
        return box;
    }

    void Say(CardResult? r)
    {
        if (r == null || r.Text.Length == 0) return;
        _status.ForeColor = r.Error ? Theme.Amber : Theme.Ink;
        _status.Text = r.Text;
        _tips.SetToolTip(_status, r.Text);
    }

    void Act(Func<CardResult?> act)
    {
        var r = act();
        Say(r);
        if (r != null) Fill();
    }

    void Picked(Side s, Func<BackupEntry, CardResult?> act)
    {
        if (s.Picked is not { } e) { Say(CardResult.Fail("Pick a save in the list first.")); return; }
        Act(() => act(e));
    }

    bool Ask(string q) => MessageBox.Show(this, q, T.Title, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK;

    string Filter() { var (n, p) = T.CardFiles(_m.System); return $"{n} ({string.Join(";", p)})|{string.Join(";", p)}|All files (*.*)|*.*"; }

    void OpenFile(Side s)
    {
        using var d = new OpenFileDialog { Filter = Filter(), Title = "Show a card file" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        Say(_m.OpenFile(s.Pane, d.FileName, d.FileName));
        Fill();
    }

    void ImportCard(Side s)
    {
        if (_m.ReadOnlyReason(s.Pane) is { } why) { Say(CardResult.Fail(why)); return; }
        using var d = new OpenFileDialog { Filter = Filter(), Title = "Import a card" };
        if (d.ShowDialog(this) != DialogResult.OK || !Ask(T.ImportQuestion(s.Pane.Source?.Label ?? ""))) return;
        Act(() => Read(d.FileName) is { } bytes ? _m.ImportCard(s.Pane, d.FileName, bytes) : CardResult.Fail("The file could not be read."));
    }

    void ExportCard(Side s)
    {
        if (s.Pane.Medium == null) { Say(CardResult.Fail("Choose a card first.")); return; }
        var (n, p) = T.CardFiles(_m.System);
        string filter = _m.System == CardSystem.PlayStation ? "Raw card (*.mcr)|*.mcr|Raw card (*.mcd)|*.mcd|DexDrive card (*.gme)|*.gme" : $"{n} ({p[0]})|{p[0]}";
        using var d = new SaveFileDialog { Filter = filter, FileName = T.ExportName(s.Pane, _m.System), Title = "Export the card" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        var r = _m.ExportCard(s.Pane, d.FileName, out var bytes);
        if (bytes != null && !Write(d.FileName, bytes)) r = CardResult.Fail("The file could not be written.");
        Say(r);
    }

    void ImportSave(Side s)
    {
        using var d = new OpenFileDialog { Filter = "PlayStation save (*.mcs)|*.mcs|All files (*.*)|*.*", Title = "Import a save" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        Act(() => Read(d.FileName) is { } bytes ? _m.ImportSave(s.Pane, d.FileName, bytes) : CardResult.Fail("The file could not be read."));
    }

    void ExportSave(Side s)
    {
        if (s.Picked is not { } e) { Say(CardResult.Fail("Pick a save in the list first.")); return; }
        using var d = new SaveFileDialog { Filter = "PlayStation save (*.mcs)|*.mcs", FileName = e.Name + ".mcs", Title = "Export the save" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        var r = _m.ExportSave(s.Pane, e.Id, d.FileName, out var bytes);
        if (bytes != null && !Write(d.FileName, bytes)) r = CardResult.Fail("The file could not be written.");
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

    /// <summary>Shows the manager's state: the system, the PlayStation choice, both panes.</summary>
    void Fill()
    {
        _filling = true;
        try
        {
            _system.SelectedIndex = _m.Systems.ToList().IndexOf(_m.System);
            bool ps1 = _m.System == CardSystem.PlayStation;
            _shared.Visible = _choiceLabel.Visible = _choice.Visible = ps1;
            _shared.Checked = _m.SharedDefault;
            _choiceLabel.Text = T.ChoiceCaption(_m);
            _choice.Enabled = _m.ChoiceGame != null;
            _choice.SelectedIndex = _m.ChoiceIndex;
            FillSide(_left);
            FillSide(_right);
        }
        finally { _filling = false; }
    }

    void FillSide(Side s)
    {
        s.Sources = _m.Sources();
        s.Source.Items.Clear();
        foreach (var n in T.SourceNames(s.Sources)) s.Source.Items.Add(n);
        int at = s.Sources.ToList().FindIndex(x => x == s.Pane.Source || x.Path != null && x.Path == s.Pane.Source?.Path && x.Offset == s.Pane.Source.Offset);
        if (at < 0 && s.Pane.Source != null) { s.Source.Items.Add(s.Pane.Source.Label); at = s.Source.Items.Count - 1; }
        s.Source.SelectedIndex = at;
        s.List.BeginUpdate();
        s.List.Items.Clear();
        s.Rows.Clear();
        s.Icons.Images.Clear();
        foreach (var b in s.Owned) b.Dispose();
        s.Owned.Clear();
        var m = s.Pane.Medium;
        if (m != null)
        {
            foreach (var e in m.Entries)
            {
                s.Rows.Add(e);
                var it = new ListViewItem(T.Row(e)) { ImageIndex = s.Icons.Images.Count, ToolTipText = e.Name };
                if (e.Deleted) it.ForeColor = Theme.Dim;
                var bmp = IconBitmap(e, 0);
                s.Owned.Add(bmp);
                s.Icons.Images.Add(bmp);
                s.List.Items.Add(it);
            }
        }
        s.List.EndUpdate();
        string? ro = _m.ReadOnlyReason(s.Pane);
        s.Summary.Text = m == null ? "No card." : m.Summary + (ro != null && s.Pane.Medium != null ? " Read-only: the game is running." : "");
        s.Summary.ForeColor = ro != null && m != null ? Theme.Amber : Theme.Dim;
        Enable(s);
    }

    void Enable(Side s)
    {
        bool card = s.Pane.Medium != null, write = _m.ReadOnlyReason(s.Pane) == null, other = _m.Other(s.Pane).Medium != null && _m.ReadOnlyReason(_m.Other(s.Pane)) == null;
        bool ps1 = _m.System == CardSystem.PlayStation, picked = s.Picked is { Deleted: false };
        s.Copy.Enabled = picked && other;
        s.Move.Enabled = picked && other && write;
        s.Delete.Enabled = picked && write;
        s.Undelete.Enabled = s.Picked is { CanUndelete: true } && write;
        s.Format.Enabled = card && write;
        s.FormatSega.Visible = s.Pane.Medium?.Kind == BackupKind.SegaCdInternal;
        s.FormatSega.Enabled = card && write;
        s.ImportSave.Visible = s.ExportSave.Visible = ps1;
        s.ImportSave.Enabled = card && write;
        s.ExportSave.Enabled = picked;
    }

    /// <summary>A save's icon frame (16x16) drawn at 32x32; an empty square for saves with none.</summary>
    static Bitmap IconBitmap(BackupEntry e, int frame)
    {
        var bmp = new Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        if (e.Icon.Count == 0) return bmp;
        var px = e.Icon[frame % e.Icon.Count];
        for (int y = 0; y < 32; y++)
            for (int x = 0; x < 32; x++) bmp.SetPixel(x, y, Color.FromArgb(unchecked((int)px[(y / 2) * 16 + x / 2])));
        return bmp;
    }

    void RedrawIcons(Side s)
    {
        for (int i = 0; i < s.Rows.Count && i < s.Icons.Images.Count; i++)
        {
            if (s.Rows[i].Icon.Count < 2) continue;
            var bmp = IconBitmap(s.Rows[i], _frame);
            s.Icons.Images[i] = bmp;
            s.Owned[i].Dispose();
            s.Owned[i] = bmp;
        }
        if (s.Rows.Any(r => r.Icon.Count > 1)) s.List.Invalidate();
    }

    /// <summary>Selftest: the system shown, the saves in each pane, and the left pane's summary.</summary>
    internal (string System, int Left, int Right, string Summary) TestState() => (MemoryCardManager.SystemName(_m.System), _left.Rows.Count, _right.Rows.Count, _left.Summary.Text);
}
