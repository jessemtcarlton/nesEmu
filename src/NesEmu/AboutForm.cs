using System.Diagnostics;
using NesCore;

namespace NesEmu;

/// <summary>Help > About BeamRacer: the version, build number (the git commit count) and commit (<see cref="BuildInfo"/>).</summary>
sealed class AboutForm : Form
{
    public AboutForm()
    {
        Text = "About BeamRacer";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        var text = BuildInfo.AboutText("Windows app");
        var table = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding(16), Dock = DockStyle.Fill };
        table.Controls.Add(new Label { Text = "BeamRacer " + BuildInfo.Version, AutoSize = true, Font = Theme.Font(FontRole.Title, 14f), Margin = new Padding(0, 0, 0, 8) });
        table.Controls.Add(new Label { Text = text[(text.IndexOf('\n', StringComparison.Ordinal) + 1)..].TrimStart('\n'), AutoSize = true, MaximumSize = new Size(460, 0) });
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0, 12, 0, 0) };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
        var copy = new Button { Text = "Copy", AutoSize = true };
        copy.Click += (_, _) => { try { Clipboard.SetText(BuildInfo.Line); } catch (System.Runtime.InteropServices.ExternalException) { } };
        var tips = Tips.Of(this);
        tips.SetToolTip(ok, "Close the window.");
        tips.SetToolTip(copy, "Copy the version, build number and commit, for a bug report.");
        buttons.Controls.Add(ok);
        buttons.Controls.Add(copy);
        if (BuildInfo.CommitUrl is { } url)
        {
            var open = new Button { Text = "View commit", AutoSize = true };
            tips.SetToolTip(open, "Open the commit this build was made from in the browser.");
            open.Click += (_, _) => { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (System.ComponentModel.Win32Exception) { } };
            buttons.Controls.Add(open);
        }
        table.Controls.Add(buttons);
        Controls.Add(table);
        AcceptButton = ok;
        CancelButton = ok;
        Theme.Apply(this, keepFont: true);
    }
}
