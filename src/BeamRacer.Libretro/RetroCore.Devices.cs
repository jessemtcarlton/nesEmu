using System.Runtime.InteropServices;
using BeamRacer.Libretro.Abi;
using NesCore.Systems;

namespace BeamRacer.Libretro;

// The ports' devices for a frontend (RETRO_ENVIRONMENT_SET_CONTROLLER_INFO): each choice of a core's port (NesCore InputPlug) is
// a device id: a pad RETRO_DEVICE_JOYPAD, a mouse RETRO_DEVICE_MOUSE, a light gun RETRO_DEVICE_LIGHTGUN, a multitap a joypad,
// a trackball or a dial RETRO_DEVICE_MOUSE, a paddle or a twist RETRO_DEVICE_ANALOG, each subclassed by the choice
// (RETRO_DEVICE_SUBCLASS(base, choice)) so the frontend's choice names it. The frame's devices are read from the frontend's
// mouse, light gun and analog sticks of the slot's player: a paddle the left stick's X (0-255), an arcade cabinet's axes (no
// plug) the left stick's X and Y and the right analog trigger, in the order the layout lists them.
public sealed unsafe partial class RetroCore
{
    /// <summary>The ports' device lists, kept for the frontend while the game runs.</summary>
    IntPtr _controllerInfo, _controllerTypes;

    /// <summary>RETRO_DEVICE_INDEX_ANALOG_BUTTON and RETRO_DEVICE_ID_JOYPAD_R2 (an analog trigger, 0-7FFFh).</summary>
    const uint AnalogButton = 2, JoypadR2 = 13;

    /// <summary>RETRO_DEVICE_SUBCLASS(base, id).</summary>
    public static uint Subclass(uint device, int id) => (uint)(id + 1) << 8 | device;

    /// <summary>The device id of choice <paramref name="choice"/> of a port: by what the layout's slots of that choice are.</summary>
    public static uint DeviceOf(InputLayout layout, int plug, int choice)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (choice == 0) return RetroDevice.Joypad;
        foreach (var s in layout.Slots)
        {
            if (s.Plug != plug || (s.Choices >> choice & 1) == 0) continue;
            return Subclass(KindDevice(s.Kind), choice);
        }
        return Subclass(RetroDevice.Joypad, choice); // a multitap
    }

    /// <summary>The frontend's device type of a slot's kind (a dial reads the mouse's X).</summary>
    public static uint KindDevice(InputDeviceKind kind) => kind switch
    {
        InputDeviceKind.LightGun => RetroDevice.Lightgun,
        InputDeviceKind.Mouse or InputDeviceKind.Trackball or InputDeviceKind.Dial => RetroDevice.Mouse,
        _ => RetroDevice.Analog,
    };

    /// <summary>The choice the frontend's device id names for a plug (a plain RetroPad: the first).</summary>
    static int ChoiceOf(InputPlug plug, uint device)
    {
        int c = (int)(device >> 8) - 1;
        return c > 0 && c < plug.Choices.Count ? c : 0;
    }

    /// <summary>Tells the frontend each port's devices (a core without choices says nothing).</summary>
    void DescribeControllers()
    {
        var layout = _core.Input;
        if (layout.Plugs.Count == 0) return;
        int types = 0;
        foreach (var p in layout.Plugs) types += p.Choices.Count;
        _controllerTypes = Marshal.AllocHGlobal(sizeof(RetroControllerDescription) * types);
        _controllerInfo = Marshal.AllocHGlobal(sizeof(RetroControllerInfo) * (layout.Plugs.Count + 1));
        var d = (RetroControllerDescription*)_controllerTypes;
        var info = (RetroControllerInfo*)_controllerInfo;
        int k = 0;
        for (int i = 0; i < layout.Plugs.Count; i++)
        {
            var plug = layout.Plugs[i];
            info[i] = new RetroControllerInfo { Types = (IntPtr)(d + k), NumTypes = (uint)plug.Choices.Count };
            for (int c = 0; c < plug.Choices.Count; c++)
                d[k++] = new RetroControllerDescription { Description = Cached(plug.Choices[c]), Id = DeviceOf(layout, i, c) };
        }
        info[layout.Plugs.Count] = default;
        Frontend.Env(RetroEnvironment.SetControllerInfo, info);
    }

    void FreeControllers()
    {
        if (_controllerInfo != IntPtr.Zero) Marshal.FreeHGlobal(_controllerInfo);
        if (_controllerTypes != IntPtr.Zero) Marshal.FreeHGlobal(_controllerTypes);
        _controllerInfo = _controllerTypes = IntPtr.Zero;
    }

    /// <summary>The plugs from the frontend's port devices, and each live slot from the frontend's mouse or light gun of the
    /// slot's port (light gun: RETRO_DEVICE_ID_LIGHTGUN_SCREEN_X / Y, -7FFFh..7FFFh, IS_OFFSCREEN, TRIGGER, RELOAD, AUX_A-C,
    /// START; mouse: X / Y relative, LEFT, RIGHT, MIDDLE).</summary>
    void ReadDevices(ref InputFrame frame, delegate* unmanaged<uint, uint, uint, uint, short> state)
    {
        var layout = _core.Input;
        for (int i = 0; i < layout.Plugs.Count; i++) layout.Plugs[i].Write(ref frame, ChoiceOf(layout.Plugs[i], i < _devices.Length ? _devices[i] : 0));
        Span<int> seen = stackalloc int[8 * 5];
        foreach (var s in layout.Slots)
        {
            if (!s.Live(layout, frame)) continue;
            // the frontend's device of the slot's port (a second gun on the same port, the pink Justifier: the next port's)
            int at = s.Plug < 0 ? s.Player : s.Plug;
            int n = (uint)at < 8 ? seen[at * 5 + (int)s.Kind]++ : 0;
            uint port = (uint)(at + n);
            switch (s.Kind)
            {
                case InputDeviceKind.LightGun:
                {
                    int x = state(port, RetroDevice.Lightgun, 0, 13), y = state(port, RetroDevice.Lightgun, 0, 14);
                    bool off = state(port, RetroDevice.Lightgun, 0, 15) != 0 || state(port, RetroDevice.Lightgun, 0, 16) != 0;
                    int b = 0;
                    if (state(port, RetroDevice.Lightgun, 0, 2) != 0 || state(port, RetroDevice.Lightgun, 0, 16) != 0) b |= InputDeviceSlot.GunTrigger;
                    if (!off) b |= InputDeviceSlot.GunOnScreen;
                    if (state(port, RetroDevice.Lightgun, 0, 3) != 0) b |= InputDeviceSlot.GunA;
                    if (state(port, RetroDevice.Lightgun, 0, 4) != 0) b |= InputDeviceSlot.GunB;
                    if (state(port, RetroDevice.Lightgun, 0, 8) != 0) b |= InputDeviceSlot.GunC;
                    if (state(port, RetroDevice.Lightgun, 0, 6) != 0) b |= InputDeviceSlot.GunStart;
                    s.WriteGun(ref frame, off ? 0 : Math.Clamp((x + 0x7FFF) / 2, 0, 65535), off ? 0 : Math.Clamp((y + 0x7FFF) / 2, 0, 65535), (byte)b);
                    break;
                }
                case InputDeviceKind.Mouse or InputDeviceKind.Trackball:
                {
                    int dx = state(port, RetroDevice.Mouse, 0, 0), dy = state(port, RetroDevice.Mouse, 0, 1);
                    int b = (state(port, RetroDevice.Mouse, 0, 2) != 0 ? InputDeviceSlot.MouseLeft : 0) | (state(port, RetroDevice.Mouse, 0, 3) != 0 ? InputDeviceSlot.MouseRight : 0)
                        | (state(port, RetroDevice.Mouse, 0, 6) != 0 ? InputDeviceSlot.MouseMiddle : 0);
                    s.WriteMotion(ref frame, Math.Clamp(dx, -127, 127), Math.Clamp(dy, -127, 127), (byte)b);
                    break;
                }
                case InputDeviceKind.Dial:
                    s.WriteMotion(ref frame, Math.Clamp((int)state(port, RetroDevice.Mouse, 0, 0), -127, 127), 0,
                        (byte)(state(port, RetroDevice.Mouse, 0, 2) != 0 ? 1 : 0));
                    break;
                default:
                {
                    // a port's paddles take a port each; a cabinet's axes (no plug) the player's stick X, Y and the right trigger
                    uint at2 = s.Plug < 0 ? (uint)at : port;
                    int v = s.Plug >= 0 || n == 0 ? (state(at2, RetroDevice.Analog, RetroDevice.AnalogLeft, RetroDevice.AnalogX) + 0x8000) >> 8
                        : n == 1 ? (state(at2, RetroDevice.Analog, RetroDevice.AnalogLeft, RetroDevice.AnalogY) + 0x8000) >> 8
                        : state(at2, RetroDevice.Analog, AnalogButton, JoypadR2) >> 7;
                    s.WriteMotion(ref frame, Math.Clamp(v, 0, 255), 0, (byte)(state(at2, RetroDevice.Joypad, 0, RetroDevice.B) != 0 ? 1 : 0));
                    break;
                }
            }
        }
    }
}
