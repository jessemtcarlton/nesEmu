using NesCore;

namespace NesEmu;

/// <summary>Tools > Cheats: Game Genie / raw ROM / RAM-freeze code list for the current ROM (saved to &lt;rom&gt;.cht).</summary>
public sealed class CheatsForm : Form
{
    readonly EmulatorHost _host;
    readonly ListView _list = new() { View = View.Details, CheckBoxes = true, FullRowSelect = true, MultiSelect = false, Dock = DockStyle.Fill, HideSelection = false };
    readonly TextBox _code = new() { Width = 150, PlaceholderText = "SXIOPO / 8123:AD / 0075=09" };
    readonly TextBox _desc = new() { Width = 200, PlaceholderText = "Description (optional)" };
    readonly Label _error = new() { AutoSize = true, ForeColor = Color.Firebrick, Text = "" };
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
        DpiUi.ScaleColumns(_list);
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
        _code.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; AddCheat(); } };
        _desc.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; AddCheat(); } };

        var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(6) };
        row.Controls.AddRange(new Control[] { new Label { Text = "Code:", AutoSize = true, Margin = new Padding(0, 6, 0, 0) }, _code, _desc, add, remove, close });
        var errRow = new Panel { Dock = DockStyle.Bottom, Height = 22, Padding = new Padding(8, 2, 0, 0) };
        errRow.Controls.Add(_error);

        Controls.Add(_list);
        Controls.Add(errRow);
        Controls.Add(row);
        AcceptButton = null;
        CancelButton = close;
        _list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) RemoveSelected(); };
        Refill();

        if (!host.IsLoaded) { _code.Enabled = _desc.Enabled = add.Enabled = remove.Enabled = false; _error.Text = "Load a ROM first."; }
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
        if (!CheatSet.TryParse(_code.Text, out var c, out var err)) { _error.Text = err; return; }
        _error.Text = "";
        c!.Description = _desc.Text.Trim();
        lock (_host.EmuLock) _host.Nes.Cheats.Items.Add(c);
        _host.CheatsChanged();
        Refill();
        _code.Clear(); _desc.Clear(); _code.Focus();
    }

    void RemoveSelected()
    {
        if (_list.SelectedItems.Count == 0 || _list.SelectedItems[0].Tag is not Cheat c) return;
        lock (_host.EmuLock) _host.Nes.Cheats.Items.Remove(c);
        _host.CheatsChanged();
        Refill();
    }
}
