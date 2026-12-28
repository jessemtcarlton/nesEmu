namespace NesEmu.Viewers;

/// <summary>Debug > CPU / PPU Status on the NES: <see cref="DebugToolsModel.NesStatus"/>, updated live.</summary>
public sealed class StatusForm : ViewerForm
{
    readonly TextBox _text = new()
    {
        Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, Font = new Font("Consolas", 10f),
        BorderStyle = BorderStyle.None, BackColor = Color.White, ScrollBars = ScrollBars.Vertical,
    };

    public StatusForm(EmulatorHost host) : base(host, "CPU / PPU Status")
    {
        ClientSize = new Size(520, 780);
        Controls.Add(_text);
        Theme.Apply(this, keepFont: true);
        this.AutoScale96();
    }

    protected override void RefreshView()
    {
        string s = DebugToolsModel.NesStatus(Host, "\r\n");
        if (_text.Text != s) _text.Text = s;
    }
}
