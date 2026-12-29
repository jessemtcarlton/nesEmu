using NesCore;

namespace NesEmu;

// Rewind's settings (speed, history length, save states that keep the history) are on the Settings window's Speed and rewind
// page (SettingsModel); Emulation > Rewind settings stays for one release as an entry that opens it (MainForm.Settings.cs).
public sealed partial class MainForm
{
    /// <summary>Emulation &gt; Rewind settings (moved to Settings &gt; Speed and rewind); puts the saved rewind settings on the host.</summary>
    ToolStripMenuItem BuildRewindMenu()
    {
        Host.RewindSpeed = _settings.RewindSpeed = RewindBuffer.ValidSpeed(_settings.RewindSpeed);
        Host.RewindSeconds = _settings.RewindSeconds = RewindBuffer.ValidLength(_settings.RewindSeconds);
        Host.RewindInStates = _settings.RewindInStates;
        return MovedItem("Rewind settings", "speed");
    }
}
