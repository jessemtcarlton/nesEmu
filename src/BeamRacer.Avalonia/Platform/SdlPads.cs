using NesCore;
using NesEmu;
using SDL;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// Controllers through SDL's gamepad API, which gives every known pad in one layout (south / east / west / north face buttons,
/// shoulders, sticks, triggers): that is the app's normalized layout (<see cref="PadElem"/>: A = south). Polled by the emulation
/// thread once per frame (and by the window's hotkey timer); the list of pads is rescanned once a second.
/// </summary>
sealed unsafe class SdlPads : IPadBackend, IDisposable
{
    readonly object _lock = new();
    readonly Dictionary<SDL_JoystickID, (IntPtr Pad, PadDevice Dev)> _open = [];
    PadDevice[] _connected = [];
    int _version;
    long _nextScan;
    bool _started, _broken;
    string _status = "";

    public SdlPads(bool allowOutput) => AllowOutput = allowOutput;

    public PadDevice[] Connected => Volatile.Read(ref _connected);
    public int Version => Volatile.Read(ref _version);
    public string Status => _status;
    public bool AllowOutput { get; }

    // SDL's buttons in the order of PadElem's first sixteen elements
    static readonly (SDL_GamepadButton Button, int Elem)[] Buttons =
    [
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH, PadElem.A), (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_EAST, PadElem.B),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_WEST, PadElem.X), (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_NORTH, PadElem.Y),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_SHOULDER, PadElem.LB), (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_SHOULDER, PadElem.RB),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_BACK, PadElem.Back), (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START, PadElem.Start),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_STICK, PadElem.LS), (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_STICK, PadElem.RS),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_GUIDE, PadElem.Guide), (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_UP, PadElem.DUp),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_DOWN, PadElem.DDown), (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_LEFT, PadElem.DLeft),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_RIGHT, PadElem.DRight), (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_MISC1, PadElem.Misc),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_TOUCHPAD, PadElem.ExtraBase),
    ];

    public void Poll()
    {
        lock (_lock)
        {
            if (!Started()) return;
            SDL3.SDL_UpdateGamepads();
            long now = Environment.TickCount64;
            if (now >= _nextScan) { _nextScan = now + 1000; Rescan(); }
            foreach (var (pad, dev) in _open.Values) Read((SDL_Gamepad*)pad, dev);
        }
    }

    bool Started()
    {
        if (_started || _broken) return _started;
        try { SdlRuntime.Start(SDL_InitFlags.SDL_INIT_GAMEPAD); _started = true; }
        catch (Exception e) when (e is InvalidOperationException or DllNotFoundException) { _broken = true; _status = "Controllers unavailable: " + e.Message; }
        return _started;
    }

    /// <summary>Opens pads that appeared, closes those that went (under the lock).</summary>
    void Rescan()
    {
        int count;
        SDL_JoystickID* ids = SDL3.SDL_GetGamepads(&count);
        var present = new HashSet<SDL_JoystickID>();
        bool changed = false;
        if (ids != null)
        {
            for (int i = 0; i < count; i++)
            {
                var id = ids[i];
                present.Add(id);
                if (_open.ContainsKey(id)) continue;
                var pad = SDL3.SDL_OpenGamepad(id);
                if (pad == null) continue;
                _open[id] = ((IntPtr)pad, Describe(id, pad));
                if (AllowOutput) EnableMotion(pad); // a test run never changes a real pad's state
                changed = true;
            }
            SDL3.SDL_free(ids);
        }
        foreach (var id in _open.Keys.Where(k => !present.Contains(k)).ToList())
        {
            var (pad, dev) = _open[id];
            dev.Connected = false;
            dev.State = default;
            SDL3.SDL_CloseGamepad((SDL_Gamepad*)pad);
            _open.Remove(id);
            changed = true;
        }
        if (!changed) return;
        var list = _open.Values.Select(v => v.Dev).OrderBy(d => d.Id, StringComparer.Ordinal).ToArray();
        Volatile.Write(ref _connected, list);
        PadLabels.Default = PadLabels.Common(list.Select(x => x.Family));
        Interlocked.Increment(ref _version);
    }

    static PadDevice Describe(SDL_JoystickID id, SDL_Gamepad* pad)
    {
        var guid = SDL3.SDL_GetGamepadGUIDForID(id);
        byte* text = stackalloc byte[33];
        SDL3.SDL_GUIDToString(guid, text, 33);
        string g = new((sbyte*)text);
        var type = SDL3.SDL_GetGamepadType(pad);
        return new PadDevice
        {
            // the GUID names the model (vendor, product); the instance id tells two of the same model apart this session
            Id = "sdl:" + g + ":" + ((uint)id).ToString(System.Globalization.CultureInfo.InvariantCulture),
            TypeKey = "sdl:" + g,
            Name = (SDL3.SDL_GetGamepadName(pad) ?? "Controller") + " (SDL)",
            Family = type switch
            {
                SDL_GamepadType.SDL_GAMEPAD_TYPE_XBOX360 or SDL_GamepadType.SDL_GAMEPAD_TYPE_XBOXONE => PadFamily.Xbox,
                SDL_GamepadType.SDL_GAMEPAD_TYPE_PS4 => PadFamily.DualShock4,
                SDL_GamepadType.SDL_GAMEPAD_TYPE_PS5 => PadFamily.DualSense,
                SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_PRO or SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_PAIR => PadFamily.Nintendo,
                _ => PadFamily.Generic,
            },
            Connected = true,
        };
    }

    /// <summary>Switches on a pad's accelerometer and gyro when it has both (DualSense, DualShock 4, Switch Pro): Game Boy
    /// tilt cartridges then follow the pad (Emulation &gt; Game Boy: tilt with the controller's motion sensor).</summary>
    static void EnableMotion(SDL_Gamepad* pad)
    {
        if (!SDL3.SDL_GamepadHasSensor(pad, SDL_SensorType.SDL_SENSOR_ACCEL) || !SDL3.SDL_GamepadHasSensor(pad, SDL_SensorType.SDL_SENSOR_GYRO)) return;
        SDL3.SDL_SetGamepadSensorEnabled(pad, SDL_SensorType.SDL_SENSOR_ACCEL, true);
        SDL3.SDL_SetGamepadSensorEnabled(pad, SDL_SensorType.SDL_SENSOR_GYRO, true);
    }

    const float StandardGravity = 9.80665f, DegreesPerRadian = 57.29578f;

    /// <summary>The pad's motion as the shared <see cref="PadMotion"/> wants it: SDL gives m/s² and rad/s on the axes its
    /// documentation names for a pad held in front of you (X right, Y up, Z towards you), the same axes as the PlayStation
    /// reports' (a pad lying flat reads about (0, +1, 0) g). Unverified on a real pad.</summary>
    static void ReadMotion(SDL_Gamepad* pad, PadDevice dev)
    {
        float* a = stackalloc float[3];
        float* g = stackalloc float[3];
        if (!SDL3.SDL_GetGamepadSensorData(pad, SDL_SensorType.SDL_SENSOR_ACCEL, a, 3) || !SDL3.SDL_GetGamepadSensorData(pad, SDL_SensorType.SDL_SENSOR_GYRO, g, 3))
        {
            dev.Motion = default;
            return;
        }
        dev.Motion = new PadMotion
        {
            Valid = true,
            AccelX = a[0] / StandardGravity, AccelY = a[1] / StandardGravity, AccelZ = a[2] / StandardGravity,
            GyroX = g[0] * DegreesPerRadian, GyroY = g[1] * DegreesPerRadian, GyroZ = g[2] * DegreesPerRadian,
            TimestampUs = Environment.TickCount64 * 1000,
        };
    }

    static void Read(SDL_Gamepad* pad, PadDevice dev)
    {
        ReadMotion(pad, dev);
        uint b = 0;
        foreach (var (button, elem) in Buttons) if (SDL3.SDL_GetGamepadButton(pad, button)) b |= 1u << elem;
        static int Up(short v) => Math.Clamp(-(int)v, -32768, 32767); // SDL: down is positive; the layout: up is positive
        dev.State = new PadState
        {
            Buttons = b,
            LX = SDL3.SDL_GetGamepadAxis(pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX),
            LY = Up(SDL3.SDL_GetGamepadAxis(pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY)),
            RX = SDL3.SDL_GetGamepadAxis(pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTX),
            RY = Up(SDL3.SDL_GetGamepadAxis(pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTY)),
            LT = Math.Max(0, (int)SDL3.SDL_GetGamepadAxis(pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFT_TRIGGER)),
            RT = Math.Max(0, (int)SDL3.SDL_GetGamepadAxis(pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHT_TRIGGER)),
        };
    }

    SDL_Gamepad* Find(PadDevice d)
    {
        foreach (var (pad, dev) in _open.Values) if (ReferenceEquals(dev, d)) return (SDL_Gamepad*)pad;
        return null;
    }

    /// <summary>Light bars (PlayStation pads) in the player's colour, as the Windows app sets them; pads that drive nobody dim.</summary>
    public void ShowPlayers(PadDevice[] devs, int[][] assign, bool on)
    {
        ArgumentNullException.ThrowIfNull(devs);
        ArgumentNullException.ThrowIfNull(assign);
        if (!AllowOutput) return;
        uint[] colours = [Brand.Cyan, Brand.Magenta, Brand.Amber, Brand.Green];
        lock (_lock)
            for (int i = 0; i < devs.Length; i++)
            {
                if (devs[i].Family is not (PadFamily.DualShock4 or PadFamily.DualSense)) continue;
                var pad = Find(devs[i]);
                if (pad == null) continue;
                int player = -1;
                for (int p = 0; p < assign.Length && player < 0; p++) if (Array.IndexOf(assign[p], i) >= 0) player = p;
                uint c = on && player is >= 0 and < 4 ? colours[player] : 0x000018;
                SDL3.SDL_SetGamepadLED(pad, (byte)(c >> 16), (byte)(c >> 8), (byte)c);
            }
    }

    public bool Rumble(PadDevice d, float strong, float weak)
    {
        if (!AllowOutput) return false;
        lock (_lock)
        {
            var pad = Find(d);
            if (pad == null) return false;
            ushort lo = (ushort)Math.Clamp(strong * 65535f, 0, 65535), hi = (ushort)Math.Clamp(weak * 65535f, 0, 65535);
            // a long duration: the host turns the motors off itself (the Pokémon Mini's motor follows the game)
            return SDL3.SDL_RumbleGamepad(pad, lo, hi, lo == 0 && hi == 0 ? 0u : 10_000u);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            foreach (var (pad, _) in _open.Values) SDL3.SDL_CloseGamepad((SDL_Gamepad*)pad);
            _open.Clear();
        }
    }
}
