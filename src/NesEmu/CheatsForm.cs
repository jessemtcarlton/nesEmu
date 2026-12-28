using NesCore;

namespace NesEmu;

/// <summary>Tools > Cheats: the running game's code list on any system (Game Genie, GameShark, Action Replay, raw ROM and RAM
/// codes; saved to &lt;rom&gt;.cht).</summary>
public sealed class CheatsForm : Form
{
    readonly EmulatorHost _host;
    readonly ListView _list = new() { View = View.Details, CheckBoxes = true, FullRowSelect = true, MultiSelect = false, Dock = DockStyle.Fill, HideSelection = false };
    readonly TextBox _code = new() { Width = 200 };
    readonly TextBox _desc = new() { Width = 200, PlaceholderText = CheatEditing.DescriptionHint };
    /// <summary>The tip of the code box (selftest: the dialog's tooltips are there).</summary>
    internal string? CodeTip => _tips.GetToolTip(_code);
    readonly ToolTip _tips = Tips.Track(new ToolTip { InitialDelay = 400, AutoPopDelay = 15000 }); // the dialog's one tooltip
    readonly Label _error = new() { AutoSize = true, ForeColor = Theme.Amber, Text = "" };
    bool _loading;

    public CheatsForm(EmulatorHost host)
    {
        _host = host;
        Text = CheatEditing.Title(host);
        _code.PlaceholderText = CheatEditing.CodeHintFor(host);
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(660, 380);
        MinimumSize = new Size(520, 260);
        ShowInTaskbar = false;

        _list.Columns.Add("Code", 110);
        _list.Columns.Add("Decoded", 230);
        _list.Columns.Add("Description", 280);
        _list.ItemChecked += (_, e) =>
        {
            if (_loading || e.Item?.Tag is not Cheat c) return;
            CheatEditing.SetEnabled(_host, c, e.Item.Checked);
        };

        var add = new Button { Text = "Add", AutoSize = true };
        add.Click += (_, _) => AddCheat();
        var remove = new Button { Text = "Remove", AutoSize = true };
        remove.Click += (_, _) => RemoveSelected();
        var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.OK };
        var import = new Button { Text = "Import .cht…", AutoSize = true };
        import.Click += (_, _) => ImportFile();
        var paste = new Button { Text = "Paste list…", AutoSize = true };
        paste.Click += (_, _) => PasteList();
        var browse = new Button { Text = "Browse cheat database…", AutoSize = true };
        browse.Click += (_, _) => BrowseDatabase();
        _code.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; AddCheat(); } };
        _desc.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; AddCheat(); } };

        var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(6) };
        // one tooltip for the dialog, disposed with it
        Disposed += (_, _) => _tips.Dispose();
        _tips.SetToolTip(_code, CheatEditing.CodeTipFor(host));
        _tips.SetToolTip(_desc, CheatEditing.DescriptionTip);
        _tips.SetToolTip(add, CheatEditing.AddTip);
        _tips.SetToolTip(remove, CheatEditing.RemoveTip);
        _tips.SetToolTip(import, CheatEditing.ImportTip);
        _tips.SetToolTip(paste, CheatEditing.PasteTip);
        _tips.SetToolTip(browse, CheatEditing.BrowseTip);
        _tips.SetToolTip(close, CheatEditing.CloseTip);
        Tips.Columns(_list, _tips, CheatEditing.ColumnTips);
        row.Controls.AddRange(new Control[] { new Label { Text = "Code", AutoSize = true, Margin = new Padding(0, 6, 0, 0) }, _code, _desc, add, remove });
        // Close on its own row at the right, away from Remove
        var closeRow = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6, 0, 6, 6) };
        closeRow.Controls.Add(close);
        var row2 = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(6, 0, 6, 0) };
        row2.Controls.AddRange(new Control[] { browse, import, paste });
        var errRow = new Panel { Dock = DockStyle.Bottom, Height = 22, Padding = new Padding(8, 2, 0, 0) };
        errRow.Controls.Add(_error);

        Controls.Add(_list);
        Controls.Add(errRow);
        Controls.Add(row2);
        Controls.Add(row);
        Controls.Add(closeRow);
        AcceptButton = null;
        CancelButton = close;
        _list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) RemoveSelected(); };
        Refill();

        if (CheatEditing.Unavailable(host) is { } why) { _code.Enabled = _desc.Enabled = add.Enabled = remove.Enabled = import.Enabled = paste.Enabled = browse.Enabled = false; _error.Text = why; }
        Theme.Apply(this);
        this.AutoScale96();
    }

    void Refill()
    {
        _loading = true;
        _list.Items.Clear();
        foreach (var c in CheatEditing.List(_host))
        {
            var it = new ListViewItem(c.Code) { Checked = c.Enabled, Tag = c };
            it.SubItems.Add(c.Describe());
            it.SubItems.Add(c.Description);
            _list.Items.Add(it);
        }
        _loading = false;
    }

    void AddCheat()
    {
        if (!CheatEditing.TryAdd(_host, _code.Text, _desc.Text, out var err)) { _error.Text = err; return; }
        _error.Text = "";
        Refill();
        _code.Clear(); _desc.Clear(); _code.Focus();
    }

    /// <summary>Adds imported cheats (disabled unless the source enabled them; duplicates skipped) and shows a summary.</summary>
    void AddImported(CheatImportResult r, string source)
    {
        string said = CheatEditing.AddImported(_host, r, source, out bool nothing);
        Refill();
        _error.ForeColor = nothing ? Theme.Amber : Theme.Ink;
        _error.Text = said;
    }

    void ImportFile()
    {
        using var dlg = new OpenFileDialog { Filter = "Cheat files (*.cht;*.txt)|*.cht;*.txt|All files (*.*)|*.*", Title = CheatEditing.ImportTitle };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var read = CheatEditing.ReadFile(dlg.FileName, CheatEditing.System(_host), out string error);
        if (read == null) { _error.Text = error; return; }
        AddImported(read, Path.GetFileName(dlg.FileName));
    }

    /// <summary>Names the database matcher gets for the loaded ROM: file name (or patched-game name) and the ROM inside a zip.</summary>
    string?[] RomNames() => CheatEditing.RomNames(_host);

    void BrowseDatabase()
    {
        using var f = new CheatDbForm(CheatEditing.System(_host), RomNames());
        if (f.ShowDialog(this) != DialogResult.OK || f.Chosen.Count == 0) return;
        var r = new CheatImportResult();
        r.Cheats.AddRange(f.Chosen);
        AddImported(r, "Cheat database");
    }

    /// <summary>Selftest: the database browser for the loaded ROM (shown modeless by the caller).</summary>
    public CheatDbForm CreateDatabaseForm() => new(CheatEditing.System(_host), RomNames());

    void PasteList()
    {
        using var f = new CheatPasteForm(CheatEditing.System(_host), CheatEditing.PasteIntroFor(_host));
        if (f.ShowDialog(this) != DialogResult.OK || f.Result == null) return;
        AddImported(f.Result, "Pasted list");
    }

    void RemoveSelected()
    {
        if (_list.SelectedItems.Count == 0 || _list.SelectedItems[0].Tag is not Cheat c) return;
        CheatEditing.Remove(_host, c);
        Refill();
    }
}

/// <summary>Paste box for cheat lists (GameHacking.org copies, one code per line, RetroArch .cht text) with a live preview count.</summary>
public sealed class CheatPasteForm : Form
{
    readonly TextBox _text = new() { Multiline = true, ScrollBars = ScrollBars.Both, AcceptsReturn = true, AcceptsTab = true, WordWrap = false, Dock = DockStyle.Fill, Font = new Font(FontFamily.GenericMonospace, 9f) };
    readonly Label _info = new() { AutoSize = true, Margin = new Padding(0, 6, 12, 0), Text = CheatEditing.PasteIntro };
    readonly ToolTip _tips = Tips.Track(new ToolTip { InitialDelay = 400, AutoPopDelay = 15000 }); // the dialog's one tooltip
    readonly NesCore.Systems.ConsoleSystem _system;
    public CheatImportResult? Result { get; private set; }

    public CheatPasteForm() : this(NesCore.Systems.ConsoleSystem.Nes, CheatEditing.PasteIntro) { }

    /// <summary>The paste box for a system's codes, with the first line of text <paramref name="intro"/>.</summary>
    public CheatPasteForm(NesCore.Systems.ConsoleSystem system, string intro)
    {
        _system = system;
        _info.Text = intro;
        Text = CheatEditing.PasteTitle;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(620, 400);
        MinimumSize = new Size(420, 240);
        ShowInTaskbar = false;
        var ok = new Button { Text = "Import", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        _tips.SetToolTip(ok, CheatEditing.PasteImportTip);
        _tips.SetToolTip(cancel, CheatEditing.CancelTip);
        Disposed += (_, _) => _tips.Dispose();
        ok.Click += (_, _) => Result = CheatImport.Parse(_text.Text, _system);
        _text.TextChanged += (_, _) => _info.Text = CheatEditing.PastePreview(_text.Text, _system);
        var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(6), FlowDirection = FlowDirection.RightToLeft };
        row.Controls.AddRange(new Control[] { cancel, ok, _info });
        Controls.Add(_text);
        Controls.Add(row);
        AcceptButton = null;
        CancelButton = cancel;
        Theme.Apply(this);
        this.AutoScale96();
    }

    /// <summary>Selftest: prefill the box.</summary>
    public void SetText(string s) => _text.Text = s;
}
