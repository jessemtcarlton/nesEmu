using CommodoreCore;
using MdCore;
using NesCore.Systems;
using PceCore;
using Ps1Core;
using SnesCore;

namespace NesEmu;

// Emulation > the system > Controller ports: what each port of the Super NES, the Mega Drive, the PC Engine, the PlayStation, the
// C64, the Master System and the Atari computers holds (pads, mice, light guns, paddles, trackballs, multitaps; NesCore InputPlug). Settings > Input's "Choose devices by the game" gives a game
// that public lists tie to a device that device at load. The NES keeps its own Input menu devices (the Zapper, the Four Score, ...).
public sealed partial class SystemMenusModel
{
    /// <summary>The ports of a system that have choices (empty for the others).</summary>
    public static IReadOnlyList<InputPlug> PortPlugs(ConsoleSystem system) => system switch
    {
        ConsoleSystem.SuperNes => SnesInputLayout.PlugList,
        ConsoleSystem.MegaDrive or ConsoleSystem.Sega32X or ConsoleSystem.SegaCd => MdInputLayout.PlugList,
        ConsoleSystem.PcEngine or ConsoleSystem.SuperGrafx or ConsoleSystem.PcEngineCd => [PceInputLayout.PortPlug],
        ConsoleSystem.PlayStation => Ps1InputLayout.PlugList,
        ConsoleSystem.Commodore64 => C64.MousePlugs,
        ConsoleSystem.MasterSystem or ConsoleSystem.Sg1000 => SmsCore.SmsInputLayout.PlugList,
        ConsoleSystem.Atari8Bit => AtariCore.Atari8.PortPlugs,
        _ => [],
    };

    /// <summary>The settings row of port <paramref name="index"/> of <paramref name="system"/>'s family ("snes-port2").</summary>
    public static string PortRow(ConsoleSystem system, int index) => EmulatorHost.PortFamily(system) + "-port" + (index + 1);

    static void ApplyPorts(Settings s, EmulatorHost h)
    {
        h.PortDeviceChoices = new Dictionary<string, string>(s.PortDevices);
        h.AutoDevicesSetting = s.AutoDevices;
        h.Devices.AxisSpeed = h.Devices.DialSpeed = s.DeviceSpeed;
        h.Arcade4Way = s.Arcade4Way;
    }

    /// <summary>The Controller ports submenu of <paramref name="system"/>'s menu: a list of choices per port (Settings &gt; Input's
    /// "Choose devices by the game" lets a game's own device win at load). A change applies from the next frame (no restart).</summary>
    SettingsMenuItem PortsMenu(ConsoleSystem system, IReadOnlyList<InputPlug>? own = null)
    {
        var plugs = own ?? PortPlugs(system);
        var items = new List<SettingsMenuItem>();
        var keys = new HashSet<char>();
        for (int i = 0; i < plugs.Count; i++)
        {
            var plug = plugs[i];
            string key = EmulatorHost.PlugKey(system, plug), row = PortRow(system, i);
            string now = _settings.PortDevices.TryGetValue(key, out var v) && plug.IndexOf(v) >= 0 ? v : plug.Choices[0];
            var list = new List<SettingsMenuItem>();
            var used = new HashSet<char>();
            foreach (var choice in plug.Choices)
            {
                var c = choice;
                list.Add(new SettingsMenuItem(AccessKey(c, used), c == now, true, () =>
                {
                    if (c == plug.Choices[0]) _settings.PortDevices.Remove(key);
                    else _settings.PortDevices[key] = c;
                    PortsChanged();
                }, Row: row));
            }
            items.Add(Menu(AccessKey(plug.Port, keys), list, "What is plugged in. The game's own device wins at load when the game picks."));
        }
        return Menu("Controller p&orts", items, "Pads, mice, light guns and multitaps in the console's ports.");
    }

    void PortsChanged()
    {
        ApplyPorts(_settings, _host);
        _settings.Save();
        _host.ReloadDevices();
        _ui.RefreshPointer();
    }

    /// <summary><paramref name="text"/> with an access key: the first letter not yet in <paramref name="used"/> (a name's own
    /// &amp; doubled).</summary>
    static string AccessKey(string text, HashSet<char> used)
    {
        string t = text.Replace("&", "&&", StringComparison.Ordinal);
        for (int i = 0; i < t.Length; i++)
        {
            char c = char.ToUpperInvariant(t[i]);
            if (!char.IsLetterOrDigit(c) || !used.Add(c)) continue;
            return t[..i] + "&" + t[i..];
        }
        return t;
    }
}
