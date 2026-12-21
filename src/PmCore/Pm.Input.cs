using NesCore;

namespace PmCore;

// The keys (KEY_PAD $52, active low: bit 0 A, B, C, Up, Down, Left, Right, Power) raise their interrupts (15h Power .. 1Ch A) when
// pressed, and the shock sensor raises 10h when shaken (Interrupt Hardware: events latch on their rising edge). Edges are taken
// at the start of each frame, so a frame's input acts the same however the host set it.
public sealed partial class Pm
{
    /// <summary>The pressed buttons, <see cref="PmInputLayout"/> bits.</summary>
    ushort _buttons;
    ushort _lastButtons;
    [NonState] bool _polled;
    /// <summary>The console is off (the BIOS's shutdown / suspend) until the power key is pressed.</summary>
    bool _poweredOff;

    /// <summary>The pressed buttons (<see cref="PmInputLayout"/> bits).</summary>
    public ushort Buttons
    {
        get => _buttons;
        set => _buttons = (ushort)(value & 0x1FF);
    }

    /// <summary>The last frame never read the key pad.</summary>
    public bool LagFrame => !_polled;

    void KeyEdges()
    {
        int pressed = _buttons & ~_lastButtons;
        _lastButtons = _buttons;
        if (pressed == 0) return;
        if (_poweredOff)
        {
            if ((pressed & PmInputLayout.Power) != 0) Reset();
            return;
        }
        for (int k = 0; k < 8; k++)
            if ((pressed & (1 << k)) != 0) RaiseIrq(0x1C - k);
        if ((pressed & PmInputLayout.Shake) != 0) RaiseIrq(IrqShock);
    }
}
