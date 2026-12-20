namespace NesCore.Systems;

/// <summary>What an <see cref="InputControl"/> is: a button (on / off), an axis (a number), or the bit that says the device's
/// axes mean something this frame (a light gun aimed at the screen).</summary>
public enum InputControlKind : byte { Button, Axis, Valid }

/// <summary>
/// A part of an input device that is not a port's button mask (<see cref="InputPort"/>): the NES light gun's aim and trigger, the
/// Arkanoid paddle, the Power Pad's mat, a tilt sensor. A device is the controls that share a <see cref="Device"/> name; the input
/// display and scripts (<c>input.layout()</c>) show every device the layout describes, so a new one appears by being described here.
/// <para><see cref="Offset"/> is the byte of the <see cref="InputFrame"/>; a button or valid bit is <see cref="Mask"/> there; an axis
/// is <see cref="Width"/> bytes (1 or 2, little endian), <see cref="Signed"/> or not, shown on the scale <see cref="Min"/> to
/// <see cref="Max"/>.</para>
/// </summary>
public sealed record InputControl(string Device, string Name, InputControlKind Kind, int Offset, byte Mask = 0, int Width = 1,
    bool Signed = false, int Min = 0, int Max = 255)
{
    /// <summary>The control's value in a frame: 0 or 1 for a button or valid bit, the number for an axis.</summary>
    public int Read(in InputFrame frame)
    {
        if (Kind != InputControlKind.Axis) return (frame[Offset] & Mask) != 0 ? 1 : 0;
        if (Width == 1) return Signed ? (sbyte)frame[Offset] : frame[Offset];
        int v = frame[Offset] | frame[Offset + 1] << 8;
        return Signed ? (short)v : v;
    }

    /// <summary>Writes the control's value into a frame (scripts' custom input tables): a button or valid bit is set when
    /// <paramref name="value"/> is not 0; an axis is clamped to what its bytes hold.</summary>
    public void Write(ref InputFrame frame, int value)
    {
        if (Kind != InputControlKind.Axis)
        {
            frame[Offset] = value != 0 ? (byte)(frame[Offset] | Mask) : (byte)(frame[Offset] & ~Mask);
            return;
        }
        if (Width == 1) { frame[Offset] = Signed ? (byte)(sbyte)Math.Clamp(value, sbyte.MinValue, sbyte.MaxValue) : (byte)Math.Clamp(value, 0, 255); return; }
        int v = Signed ? (ushort)(short)Math.Clamp(value, short.MinValue, short.MaxValue) : Math.Clamp(value, 0, ushort.MaxValue);
        frame[Offset] = (byte)v; frame[Offset + 1] = (byte)(v >> 8);
    }
}
