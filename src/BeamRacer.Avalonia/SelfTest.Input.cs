using NesCore;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// The Input menu and the mouse's devices with an NES game running (headless): Port 2 > Zapper aims with the pointer (shared
// NesEmu.PointerDevices: in-picture aim, right button = off-screen), the Arkanoid paddle follows the pointer across the picture,
// the choice is kept in the settings and ticked in the menu, the turbo hotkey steps the rate, and the pointer's place reaches the
// platform for mouse tilt. The setup is put back after.
static partial class SelfTest
{
    static bool _inputChecked;

    static void InputChecks(AppSession session, AppCommands commands, string tag)
    {
        _inputChecked = true;
        var host = session.Host;
        var before = host.Nes.InputConfig;
        int turbo0 = session.Settings.TurboRate;
        var menus = AppMenus.Build(commands);
        var input = menus.FirstOrDefault(m => m.Text == "_Input");
        var zapper = input?.Items.FirstOrDefault(n => n.Text == "Port _2")?.Items.FirstOrDefault(n => n.Text.StartsWith("Zapper", StringComparison.Ordinal));
        zapper?.Click?.Invoke();
        var p = host.Pointer;
        var view = session.View;
        const int W = 512, H = 480;
        p.Move(view, W, H, W / 2.0, H / 2.0);
        int ax = host.Sampler.AimX, ay = host.Sampler.AimY;
        p.Down(view, W, H, W / 2.0, H / 2.0, false, true, false);
        int offX = host.Sampler.AimX;
        p.Up(view, W, H, W / 2.0, H / 2.0, false, true, false);
        Check(host.Nes.InputConfig.Port2 == PortDevice.Zapper && p.Gun && zapper?.Checked?.Invoke() == true && session.Settings.Port2 == (int)PortDevice.Zapper
              && ax is > 100 and < 156 && ay is > 90 and < 150 && offX == -1 && host.Sampler.AimX == ax,
            $"{tag}: Input > Port 2 > Zapper aims with the mouse (aim {ax},{ay}, right button {offX}, kept {session.Settings.Port2}, gun {p.Gun})");
        commands.SetPortDevice(1, PortDevice.Arkanoid);
        p.Move(view, W, H, 0, H / 2.0);
        int left = host.Sampler.Paddle;
        p.Move(view, W, H, W - 1, H / 2.0);
        int right = host.Sampler.Paddle;
        Check(p.Paddle && !p.Gun && left < 40 && right > 215 && host.Sampler.AimX == -1,
            $"{tag}: the Arkanoid paddle follows the mouse across the picture ({left} - {right}, gun off {!p.Gun})");
        commands.RunHotkey(Hotkey.CycleTurboRate);
        int stepped = session.Settings.TurboRate;
        session.Platform.KeyBoard.SetCursor(123, 45);
        bool cursor = session.Platform.CursorPosition(out int cx, out int cy);
        Check(stepped != turbo0 && InputSetup.TurboRates.Contains(stepped) && host.Sampler.TurboPeriod == Math.Max(2, 60 / stepped) && cursor && cx == 123 && cy == 45,
            $"{tag}: the turbo hotkey steps the rate ({turbo0} -> {stepped}) and the pointer's place reaches mouse tilt ({cx},{cy})");
        InputSetup.SetTurbo(host, session.Settings, turbo0);
        commands.SetInputConfig(before, true);
        Check(host.Nes.InputConfig.Equals(before) && !p.Paddle, $"{tag}: the input setup is put back ({host.Nes.InputConfig})");
    }
}
