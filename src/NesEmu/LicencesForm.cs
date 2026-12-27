using NesCore;

namespace NesEmu;

/// <summary>Help > Licences: BeamRacer's MIT licence and the third-party notices (<see cref="Licences.Text"/>).</summary>
sealed class LicencesForm : Form
{
    public LicencesForm()
    {
        Text = "Licences";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(720, 560);
        MinimizeBox = false;
        ShowInTaskbar = false;
        var box = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
            Font = Theme.Font(FontRole.Mono, 9f),
            Text = Licences.Text.Replace("\r\n", "\n").Replace("\n", "\r\n"),
        };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Dock = DockStyle.Bottom, Height = 32 };
        Tips.Of(this).SetToolTip(ok, "Close the window.");
        Controls.Add(box);
        Controls.Add(ok);
        AcceptButton = ok;
        CancelButton = ok;
        Shown += (_, _) => { box.SelectionStart = 0; box.SelectionLength = 0; };
        Theme.Apply(this, keepFont: true);
    }
}
