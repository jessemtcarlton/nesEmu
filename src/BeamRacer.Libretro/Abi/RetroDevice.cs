namespace BeamRacer.Libretro.Abi;

/// <summary>Input devices and their ids (libretro.h <c>RETRO_DEVICE_*</c>).</summary>
public static class RetroDevice
{
    public const uint None = 0, Joypad = 1, Mouse = 2, Keyboard = 3, Lightgun = 4, Analog = 5, Pointer = 6;
    /// <summary>The device type of a subclassed device id (<c>RETRO_DEVICE_MASK</c>).</summary>
    public const uint Mask = 0xFF;
    /// <summary>RetroPad buttons (<c>RETRO_DEVICE_ID_JOYPAD_*</c>): the bit of each in a joypad bitmask.</summary>
    public const uint B = 0, Y = 1, Select = 2, Start = 3, Up = 4, Down = 5, Left = 6, Right = 7, A = 8, X = 9, L = 10, R = 11,
        L2 = 12, R2 = 13, L3 = 14, R3 = 15;
    /// <summary>Asks for every RetroPad button at once (<c>RETRO_DEVICE_ID_JOYPAD_MASK</c>), when the frontend answered
    /// <see cref="RetroEnvironment.GetInputBitmasks"/>.</summary>
    public const uint JoypadMask = 256;
    /// <summary>Analog stick indices and axes (<c>RETRO_DEVICE_INDEX_ANALOG_*</c>, <c>RETRO_DEVICE_ID_ANALOG_*</c>).</summary>
    public const uint AnalogLeft = 0, AnalogRight = 1, AnalogX = 0, AnalogY = 1;
    /// <summary>The RetroPad button names, by id (for reports and descriptors).</summary>
    public static readonly string[] ButtonNames = ["B", "Y", "Select", "Start", "Up", "Down", "Left", "Right", "A", "X", "L", "R", "L2", "R2", "L3", "R3"];
}
