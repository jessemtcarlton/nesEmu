using NesEmu;

namespace BeamRacer.CrossPlatform;

// View > VR headset and Recenter VR view, as the Windows app's (MainForm.Vr.cs; the texts are the shared VrSettingsModel's). The
// headset runs on OpenXR with Direct3D 11 (src/BeamRacer.D3D/Vr), so on Linux and macOS the items say why they are off.
static partial class AppMenus
{
    static void VrItems(AppCommands c, MenuNode view)
    {
        view.Items.Add(MenuNode.Separator());
        view.Items.Add(new MenuNode
        {
            Text = VrSettingsModel.HeadsetText.Replace('&', '_'), Checked = () => c.VrRunning, Click = c.ToggleVr, Enabled = () => AppCommands.CanVr,
            DisabledReason = () => " - Windows only", Description = VrSettingsModel.HeadsetTip,
        });
        view.Items.Add(new MenuNode
        {
            Text = VrSettingsModel.RecenterText.Replace('&', '_'), Click = c.RecenterVr, Enabled = () => c.VrRunning,
            DisabledReason = () => AppCommands.CanVr ? " - no headset session" : " - Windows only", Shortcut = () => "Ctrl+Shift+R",
            Description = VrSettingsModel.RecenterTip,
        });
    }
}
