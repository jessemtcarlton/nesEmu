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
}
