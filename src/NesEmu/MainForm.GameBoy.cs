namespace NesEmu;

// What changes in the window when the running system changes (UpdateSystemUi). Emulation > Game Boy itself is the shared
// SystemMenusModel's (MainForm.SettingsMenus.cs), with this window's camera and tilt items (MainForm.GameBoySensors.cs).
public sealed partial class MainForm
{
    /// <summary>Picture size the window was last sized for (the NES's until a Game Boy game runs).</summary>
    (int, int, NesCore.Systems.ConsoleSystem) _sizedFor = (NesCore.Ppu.Width, NesCore.Ppu.Height, NesCore.Systems.ConsoleSystem.Nes);

    /// <summary>After a game was loaded: shows the menus of the running console, closes NES-only windows when another system runs (the Lua window stays: scripts run on every system),
    /// and sizes the window for the console's picture.</summary>
    void UpdateSystemUi()
    {
        bool nes = Host.NesActive;
        ApplySystemScope(); // MainForm.SystemMenus.cs: only the running system's menus while a game is loaded
        if (!nes)
        {
            foreach (var v in OpenViewers.Where(v => v is Viewers.DebuggerForm or Viewers.StatusForm or Viewers.CdlForm).ToList()) v.Close(); // the NES's own debugger, status and logger (the shared viewers close with their system)
            if (_tas is { IsDisposed: false }) _tas.Close();
        }
        var source = (Host.FrameSource.Width, Host.FrameSource.Height, Host.RunningSystem);
        if (source != _sizedFor && !_fullscreen && WindowState == FormWindowState.Normal) ApplyScale(_settings.Scale); // only when the picture size (or its frame: Game Boy or Color) changed
        _sizedFor = source;
        RefreshPointerDevice(); // MainForm.Consoles.cs
        UpdateKeyboardUi(); // MainForm.Keyboard.cs
        SettingsWindow?.RunningChanged(RunningOrNone); // the running system's page first (MainForm.Settings.cs)
        _display.Invalidate();
    }
}
