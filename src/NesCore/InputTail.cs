using System.Runtime.CompilerServices;
using NesCore.Systems;

namespace NesCore;

/// <summary>
/// The bytes of an <see cref="InputFrame"/> after its first <see cref="InputFrame.PadBytes"/> (a computer's keyboard, extra axes),
/// carried by <see cref="PortInput"/> so the hosts' input path, movies and the TAS editor keep them with the frame. The NES's own
/// 12-byte serialisation (<see cref="PortInput.WriteTo"/>) leaves them out, so NES files are unchanged.
/// </summary>
[InlineArray(InputFrame.TailBytes)]
public struct InputTail
{
    byte _first;

    /// <summary>The hosts' tail for a core: <paramref name="own"/> (what the sampler put there: the PlayStation's pad 2 right stick)
    /// with the bytes of <paramref name="keyboard"/> and the media command taken from <paramref name="keysAndMedia"/> (the
    /// keyboard's and the media queue's fill). The devices are filled after this, into their own bytes.</summary>
    public static InputTail WithKeysAndMedia(in InputTail own, in InputTail keysAndMedia, InputKeyboard? keyboard)
    {
        var t = own;
        if (keyboard != null)
            for (int i = keyboard.Offset; i < keyboard.Offset + keyboard.Bytes; i++)
                if (i >= InputFrame.PadBytes) t[i - InputFrame.PadBytes] = keysAndMedia[i - InputFrame.PadBytes];
        for (int i = InputFrame.MediaOffset; i < InputFrame.Size; i++) t[i - InputFrame.PadBytes] = keysAndMedia[i - InputFrame.PadBytes];
        return t;
    }
}
