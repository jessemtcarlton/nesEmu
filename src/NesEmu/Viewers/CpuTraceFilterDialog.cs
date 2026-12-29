using NesCore.Inspect.Cpu;

namespace NesEmu.Viewers;

/// <summary>
/// What the processor debugger's trace keeps (<see cref="CpuTraceFilter"/>): one processor or all, an address range and a
/// condition. OK makes <see cref="Filter"/>; a range or condition it cannot read keeps the dialog open with the reason.
/// </summary>
public sealed class CpuTraceFilterDialog : Form
{
    readonly ComboBox _cpu = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    readonly TextBox _range = new() { Width = 220, Font = new Font("Consolas", 10f), PlaceholderText = "first-last (hex)" };
    readonly TextBox _cond = new() { Width = 220, Font = new Font("Consolas", 10f), PlaceholderText = "condition, e.g. A == 0" };
    readonly Label _error = new() { AutoSize = true, ForeColor = Theme.Amber };
    readonly ToolTip _tips = Tips.Track(new ToolTip());

    /// <summary>The filter made by OK.</summary>
    public CpuTraceFilter? Filter { get; private set; }

    public CpuTraceFilterDialog(CpuDebugSession session, int selected)
    {
        ArgumentNullException.ThrowIfNull(session);
        Disposed += (_, _) => _tips.Dispose();
        Text = "Trace filter";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _cpu.Items.Add("Every processor");
        foreach (var h in session.Hooks) _cpu.Items.Add(h.Cpu.Name);
        _cpu.SelectedIndex = session.Hooks.Count > 1 ? 0 : Math.Clamp(selected + 1, 0, _cpu.Items.Count - 1);
        _tips.SetToolTip(_cpu, DebugToolsModel.CpuTraceCpuTip);
        _tips.SetToolTip(_range, DebugToolsModel.CpuTraceRangeTip);
        _tips.SetToolTip(_cond, DebugToolsModel.CpuTraceCondTip);
        var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Padding = new Padding(8), Dock = DockStyle.Fill };
        void Row(string label, Control c) { grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }); grid.Controls.Add(c); }
        Row("Processor", _cpu);
        Row("Addresses", _range);
        Row("Condition", _cond);
        var ok = new Button { Text = "OK", AutoSize = true };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        ok.Click += (_, _) =>
        {
            try
            {
                Filter = CpuTraceFilter.Parse(_cpu.SelectedIndex - 1, _range.Text, _cond.Text);
                DialogResult = DialogResult.OK;
            }
            catch (FormatException ex) { _error.Text = ex.Message; }
        };
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
        buttons.Controls.AddRange([cancel, ok]);
        grid.Controls.Add(_error);
        grid.SetColumnSpan(_error, 2);
        grid.Controls.Add(buttons);
        grid.SetColumnSpan(buttons, 2);
        Controls.Add(grid);
        AcceptButton = ok;
        CancelButton = cancel;
        Theme.Apply(this, keepFont: true);
    }
}
