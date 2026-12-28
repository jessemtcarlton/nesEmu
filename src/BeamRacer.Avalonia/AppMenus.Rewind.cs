using NesCore;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// Emulation > Rewind settings (speed, length with the running game's memory, save states that keep the history) and the shoulder
// buttons' roles on consoles without them, as in the Windows app (MainForm.Rewind.cs, ControllersForm's hotkeys tab).
static partial class AppMenus
{
    static MenuNode RewindMenu(AppCommands c)
    {
        var s = c.Session;
        var menu = new MenuNode { Text = "Rewind settings" };
        var speed = new MenuNode { Text = "Speed" };
        foreach (int v in RewindBuffer.Speeds)
        {
            int sp = v;
            speed.Items.Add(new MenuNode { Text = RewindPlan.SpeedName(sp), Checked = () => s.Settings.RewindSpeed == sp,
                Click = () => c.Set(x => x.RewindSpeed = sp, (h, x) => h.RewindSpeed = x.RewindSpeed) });
        }
        var length = new MenuNode { Text = "History length" };
        foreach (int v in RewindBuffer.Lengths)
        {
            int sec = v;
            length.Items.Add(new MenuNode { Text = RewindPlan.LengthName(sec), Checked = () => s.Settings.RewindSeconds == sec,
                Click = () => c.Set(x => x.RewindSeconds = sec, (h, x) => h.RewindSeconds = x.RewindSeconds) });
        }
        menu.Items.Add(speed);
        menu.Items.Add(length);
        menu.Items.Add(new MenuNode { Text = "Memory", LiveText = () => s.Host.RewindMemoryText(s.Settings.RewindSeconds), Enabled = () => false });
        menu.Items.Add(MenuNode.Separator());
        menu.Items.Add(new MenuNode { Text = "Save states keep rewind history", Checked = () => s.Settings.RewindInStates,
            Click = () => c.Set(x => x.RewindInStates = !x.RewindInStates, (h, x) => h.RewindInStates = x.RewindInStates) });
        menu.Items.Add(new MenuNode { Text = "State size", LiveText = () => s.Host.RewindStateText(), Enabled = () => false });
        menu.Items.Add(MenuNode.Separator());
        menu.Items.Add(ShoulderMenu(c, "LB / RB on consoles without them", m => m.UpperShoulders, (m, r) => m.UpperShoulders = r));
        menu.Items.Add(ShoulderMenu(c, "LT / RT on consoles without them", m => m.LowerShoulders, (m, r) => m.LowerShoulders = r));
        return menu;
    }

    static MenuNode ShoulderMenu(AppCommands c, string text, Func<InputMap, ShoulderRole> get, Action<InputMap, ShoulderRole> set)
    {
        var s = c.Session;
        var menu = new MenuNode { Text = text };
        foreach (var (role, name) in new[] { (ShoulderRole.None, "Nothing"), (ShoulderRole.RewindFastForward, "Rewind / fast-forward"), (ShoulderRole.SaveLoadState, "Load state / save state") })
        {
            var r = role;
            menu.Items.Add(new MenuNode { Text = name, Checked = () => get(s.Map) == r, Click = () =>
            {
                set(s.Map, r);
                c.Set(x => x.InputMap = s.Map.ToSettings(), (h, _) => h.Input.Resolver = new InputResolver(s.Map));
            } });
        }
        return menu;
    }
}
