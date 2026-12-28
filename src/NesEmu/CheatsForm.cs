using NesCore;

namespace NesEmu;

/// <summary>Tools > Cheats: Game Genie / raw ROM / RAM-freeze code list for the current ROM (saved to &lt;rom&gt;.cht).</summary>
public sealed class CheatsForm : Form
{
    readonly EmulatorHost _host;
    readonly ListView _list = new() { View = View.Details, CheckBoxes = true, FullRowSelect = true, MultiSelect = false, Dock = DockStyle.Fill, HideSelection = false };
    readonly TextBox _code = new() { Width = 200, PlaceholderText = "SXIOPO / 8123:AD / 0075=09" };
    readonly TextBox _desc = new() { Width = 200, PlaceholderText = "Description (optional)" };
    /// <summary>The tip of the code box (selftest: the dialog's tooltips are there).</summary>
    internal string? CodeTip => _tips.GetToolTip(_code);
    readonly ToolTip _tips = Tips.Track(new ToolTip { InitialDelay = 400, AutoPopDelay = 15000 }); // the dialog's one tooltip
    readonly Label _error = new() { AutoSize = true, ForeColor = Theme.Amber, Text = "" };
    bool _loading;

    public CheatsForm(EmulatorHost host)
    {
        _host = host;
        Text = "Cheats - " + (host.IsLoaded ? host.RomName : "(no ROM)");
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
            c.Enabled = e.Item.Checked;
            _host.CheatsChanged();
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
        _tips.SetToolTip(_code, "Game Genie (6 or 8 letters); ROM AAAA:VV or AAAA?CC:VV at $8000-$FFFF; RAM AAAA=VV at $0000-$1FFF or $6000-$7FFF.");
        _tips.SetToolTip(_desc, "An optional name for the code.");
        _tips.SetToolTip(add, "Add the code to the list for this game.");
        _tips.SetToolTip(remove, "Remove the selected code from the list.");
        _tips.SetToolTip(import, "Add the codes from a RetroArch .cht file.");
        _tips.SetToolTip(paste, "Paste a list of codes, one per line.");
        _tips.SetToolTip(browse, "Open the cheat database to add codes.");
        _tips.SetToolTip(close, "Close the window; the codes and their ticks are kept.");
        Tips.Columns(_list, _tips, "The code as typed. Tick it to turn it on.", "What the code changes: the address, the value and the compare value.",
            "Your name for the code.");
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

        if (!host.IsLoaded) { _code.Enabled = _desc.Enabled = add.Enabled = remove.Enabled = import.Enabled = paste.Enabled = browse.Enabled = false; _error.Text = "Open a game first."; }
        Theme.Apply(this);
        this.AutoScale96();
    }

    void Refill()
    {
        _loading = true;
        _list.Items.Clear();
        foreach (var c in _host.Nes.Cheats.Items.ToArray())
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
        if (!CheatImport.TryParseCode(_code.Text, out var c, out var err)) { _error.Text = err; return; }
        _error.Text = "";
        c!.Description = _desc.Text.Trim();
        lock (_host.EmuLock) _host.Nes.Cheats.Items.Add(c);
        _host.CheatsChanged();
        Refill();
        _code.Clear(); _desc.Clear(); _code.Focus();
    }

    /// <summary>Adds imported cheats (disabled unless the source enabled them; duplicates skipped) and shows a summary.</summary>
    void AddImported(CheatImportResult r, string source)
    {
        int added;
        lock (_host.EmuLock) added = _host.Nes.Cheats.AddNew(r.Cheats);
        _host.CheatsChanged();
        Refill();
        int dup = r.Cheats.Count - added;
        _error.ForeColor = r.Cheats.Count == 0 ? Theme.Amber : Theme.Ink;
        _error.Text = $"{source}: {added} cheat(s) imported" + (dup > 0 ? $", {dup} already in the list" : "") + $", {r.Skipped} skipped.";
    }

    void ImportFile()
    {
        using var dlg = new OpenFileDialog { Filter = "Cheat files (*.cht;*.txt)|*.cht;*.txt|All files (*.*)|*.*", Title = "Import cheats (RetroArch .cht or a code list)" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        string text;
        try { text = File.ReadAllText(dlg.FileName); }
        catch (Exception ex) { _error.Text = "Cannot read file: " + ex.Message; return; }
        AddImported(CheatImport.Parse(text), Path.GetFileName(dlg.FileName));
    }

    /// <summary>Names the database matcher gets for the loaded ROM: file name (or patched-game name) and the ROM inside a zip.</summary>
    string?[] RomNames() => new[] { _host.RomName, _host.RomPath != null ? Path.GetFileName(_host.RomPath) : null, _host.Nes.Cart?.Path };

    void BrowseDatabase()
    {
        using var f = new CheatDbForm(RomNames());
        if (f.ShowDialog(this) != DialogResult.OK || f.Chosen.Count == 0) return;
        var r = new CheatImportResult();
        r.Cheats.AddRange(f.Chosen);
        AddImported(r, "Cheat database");
    }

    /// <summary>Selftest: the database browser for the loaded ROM (shown modeless by the caller).</summary>
    public CheatDbForm CreateDatabaseForm() => new(RomNames());

    void PasteList()
    {
        using var f = new CheatPasteForm();
        if (f.ShowDialog(this) != DialogResult.OK || f.Result == null) return;
        AddImported(f.Result, "Pasted list");
    }

    void RemoveSelected()
    {
        if (_list.SelectedItems.Count == 0 || _list.SelectedItems[0].Tag is not Cheat c) return;
        lock (_host.EmuLock) _host.Nes.Cheats.Items.Remove(c);
        _host.CheatsChanged();
        Refill();
    }
}

/// <summary>Paste box for cheat lists (GameHacking.org copies, one code per line, RetroArch .cht text) with a live preview count.</summary>
public sealed class CheatPasteForm : Form
{
    readonly TextBox _text = new() { Multiline = true, ScrollBars = ScrollBars.Both, AcceptsReturn = true, AcceptsTab = true, WordWrap = false, Dock = DockStyle.Fill, Font = new Font(FontFamily.GenericMonospace, 9f) };
    readonly Label _info = new() { AutoSize = true, Margin = new Padding(0, 6, 12, 0), Text = "Paste codes: one per line, description before or after (Game Genie, AAAA:VV, AAAA?CC:VV, AAAA=VV, PAR 00AAAAVV)." };
    readonly ToolTip _tips = Tips.Track(new ToolTip { InitialDelay = 400, AutoPopDelay = 15000 }); // the dialog's one tooltip
    public CheatImportResult? Result { get; private set; }

    public CheatPasteForm()
    {
        Text = "Paste cheat list";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(620, 400);
        MinimumSize = new Size(420, 240);
        ShowInTaskbar = false;
        var ok = new Button { Text = "Import", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        _tips.SetToolTip(ok, "Add the codes read from the text to the game's cheat list.");
        _tips.SetToolTip(cancel, "Close without adding anything.");
        Disposed += (_, _) => _tips.Dispose();
        ok.Click += (_, _) => Result = CheatImport.Parse(_text.Text);
        _text.TextChanged += (_, _) =>
        {
            var r = CheatImport.Parse(_text.Text);
            _info.Text = _text.TextLength == 0 ? "" : r.Summary + (r.Notes.Count > 0 ? " (first: " + r.Notes[0] + ")" : "");
        };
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
