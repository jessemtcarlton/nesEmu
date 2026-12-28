using NesCore;

namespace NesEmu;

/// <summary>
/// Cheats > Browse cheat database: the built-in libretro-database cheats (CC-BY-SA 4.0) for the loaded game, matched by name,
/// with a search box to pick another game. Checked cheats are added to the game's cheat list, disabled.
/// </summary>
public sealed class CheatDbForm : Form
{
    readonly TextBox _search = new() { Dock = DockStyle.Top, PlaceholderText = "Search all games…" };
    readonly ListBox _games = new() { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true };
    readonly ListView _cheats = new() { View = View.Details, CheckBoxes = true, FullRowSelect = true, Dock = DockStyle.Fill, HideSelection = false, ShowItemToolTips = true };
    readonly Label _status = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    readonly List<CheatDatabase.MatchResult> _matches;
    bool _filling;
    readonly ToolTip _tips = Tips.Track(new ToolTip { InitialDelay = 400, AutoPopDelay = 15000 }); // the dialog's one tooltip

    /// <summary>Cheats the user chose (set when the dialog closes with OK).</summary>
    public List<Cheat> Chosen { get; } = new();

    public CheatDbForm(params string?[] romNames)
    {
        Text = "Cheat database";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(820, 480);
        MinimumSize = new Size(560, 300);
        ShowInTaskbar = false;

        _cheats.Columns.Add("Cheat", 380);
        _cheats.Columns.Add("Code", 200);
        Tips.Columns(_cheats, _tips, "What the cheat does. Tick the ones to add.", "The code as the database has it.");
        // the cheat's name takes the width the code leaves: no sideways scroll bar
        _cheats.Resize += (_, _) => FitColumns();
        _cheats.HandleCreated += (_, _) => FitColumns();

        var left = new Panel { Dock = DockStyle.Left, Width = 280, Padding = new Padding(6, 6, 3, 6) };
        left.Controls.Add(_games);
        left.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 4 });
        left.Controls.Add(_search);
        var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(3, 6, 6, 6) };
        right.Controls.Add(_cheats);

        var add = new Button { Text = "Add ticked", AutoSize = true, DialogResult = DialogResult.OK };
        var all = new Button { Text = "Tick all", AutoSize = true };
        var none = new Button { Text = "Untick all", AutoSize = true };
        var close = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        _tips.SetToolTip(_search, "Find a game in the database by words of its name.");
        _tips.SetToolTip(add, "Add the ticked cheats to this game's cheat list, turned off.");
        _tips.SetToolTip(all, "Tick every cheat of the game.");
        _tips.SetToolTip(none, "Untick every cheat.");
        _tips.SetToolTip(close, "Close without adding anything.");
        Disposed += (_, _) => _tips.Dispose();
        all.Click += (_, _) => SetAll(true);
        none.Click += (_, _) => SetAll(false);
        add.Click += (_, _) =>
        {
            foreach (ListViewItem it in _cheats.Items) if (it.Checked && it.Tag is Cheat c) Chosen.Add(c);
        };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
        buttons.Controls.AddRange(new Control[] { all, none, add, close });
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 36, Padding = new Padding(8, 2, 4, 2) };
        bottom.Controls.Add(_status);
        bottom.Controls.Add(buttons);
        var credit = new Label
        {
            Dock = DockStyle.Bottom, Height = 18, Padding = new Padding(8, 0, 0, 0), ForeColor = Theme.Dim,
            Text = "Cheats from libretro-database (CC-BY-SA 4.0). Nothing is enabled until you tick it in the Cheats window.",
        };

        Controls.Add(right);
        Controls.Add(left);
        Controls.Add(credit);
        Controls.Add(bottom);
        CancelButton = close;

        _matches = CheatDatabase.Match(romNames);
        _search.TextChanged += (_, _) => FillGames();
        _games.SelectedIndexChanged += (_, _) => FillCheats();
        _cheats.ItemChecked += (_, _) => { if (!_filling) UpdateStatus(); };
        FillGames();
        Theme.Apply(this);
        this.AutoScale96();
    }

    void FitColumns()
    {
        if (_cheats.Columns.Count < 2) return;
        int code = _cheats.LogicalToDeviceUnits(160);
        int rest = _cheats.ClientSize.Width - code;
        if (rest < _cheats.LogicalToDeviceUnits(120)) return;
        _cheats.Columns[1].Width = code;
        _cheats.Columns[0].Width = rest;
    }

    sealed class GameItem
    {
        public readonly CheatDbGame Game; readonly string _text;
        public GameItem(CheatDbGame g, string text) { Game = g; _text = text; }
        public override string ToString() => _text;
    }

    void FillGames()
    {
        _games.BeginUpdate();
        _games.Items.Clear();
        string q = _search.Text.Trim();
        if (q.Length == 0)
        {
            foreach (var m in _matches.Take(30)) _games.Items.Add(new GameItem(m.Game, m.Game.Name));
            if (_games.Items.Count == 0)
                foreach (var g in CheatDatabase.Games) _games.Items.Add(new GameItem(g, g.Name));
        }
        else foreach (var g in CheatDatabase.Search(q, 500)) _games.Items.Add(new GameItem(g, g.Name));
        _games.EndUpdate();
        if (_games.Items.Count > 0) _games.SelectedIndex = 0; else FillCheats();
    }

    void FillCheats()
    {
        _filling = true;
        _cheats.BeginUpdate();
        _cheats.Items.Clear();
        if (_games.SelectedItem is GameItem gi)
            foreach (var c in CheatDatabase.Cheats(gi.Game))
            {
                var it = new ListViewItem(c.Description.Length > 0 ? c.Description : "(no description)") { Tag = c };
                it.SubItems.Add(c.Code);
                it.ToolTipText = c.Describe();
                _cheats.Items.Add(it);
            }
        _cheats.EndUpdate();
        _filling = false;
        UpdateStatus();
    }

    void UpdateStatus()
    {
        if (_games.SelectedItem is not GameItem gi)
        {
            _status.Text = _search.Text.Length > 0 ? "No game matches the search." : "No matching game found - search for it above.";
            return;
        }
        int n = _cheats.CheckedItems.Count;
        string how = _search.Text.Length == 0 && _matches.Count > 0 && _matches[0].Game == gi.Game ? " (best match for this ROM)" : "";
        _status.Text = $"{gi.Game.Name}{how}: {_cheats.Items.Count} cheats, {n} checked";
    }

    void SetAll(bool on)
    {
        _filling = true;
        foreach (ListViewItem it in _cheats.Items) it.Checked = on;
        _filling = false;
        UpdateStatus();
    }

    /// <summary>Selftest: the current match list text.</summary>
    public string MatchSummary => _matches.Count == 0 ? "(no match)" : string.Join(" | ", _matches.Take(3).Select(m => $"{m.Game.Name} [{m.How} {m.Score}]"));
}
