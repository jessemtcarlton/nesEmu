using NesCore;

namespace NesEmu;

// Rewind's settings (speed, history length, save states that keep the history) are on the Settings window's Speed and rewind
// page (SettingsModel); the menus keep only Emulation > Rewind (on / off).
public sealed partial class MainForm
{
    /// <summary>Puts the saved rewind settings on the host (they are changed on the Settings window's Speed and rewind page).</summary>
    void ApplyRewindSettings()
    {
        Host.RewindSpeed = _settings.RewindSpeed = RewindBuffer.ValidSpeed(_settings.RewindSpeed);
        Host.RewindSeconds = _settings.RewindSeconds = RewindBuffer.ValidLength(_settings.RewindSeconds);
        Host.RewindInStates = _settings.RewindInStates;
    }
}
