namespace NesEmu;

/// <summary>The PC keyboard by key position (USB HID usages, <see cref="NesCore.Systems.HidKeys"/>) for the emulated computer
/// keyboards, whatever the layout (Windows: scan codes through the current layout, src/NesEmu/HidKeyboard.cs).</summary>
public interface IPositionalKeys
{
    /// <summary>The usages that have a key.</summary>
    int[] Ids { get; }
    /// <summary>The key at that position is down now.</summary>
    bool Down(int id);
    /// <summary>The virtual-key code (<see cref="Vk"/>) of the key at that position in the current layout (0 = none), to tell a
    /// key bound to a pad button or hotkey.</summary>
    int VirtualKey(int id);
}
