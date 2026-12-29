using NesCore;

namespace AtariCore;

// What the debug viewers see of the TIA (Atari2600.Inspect.cs): once a viewer has asked, each pixel also records which objects
// were on (playfield, ball, players, missiles) and the colour registers then, so the viewers can show each object of the last
// frame by itself. Until a viewer asks, nothing is recorded (one null check a pixel).
public sealed partial class Tia
{
    /// <summary>Object bits of <see cref="ObjectWord"/>.</summary>
    internal const int ObjPf = 1, ObjBl = 2, ObjP0 = 4, ObjP1 = 8, ObjM0 = 16, ObjM1 = 32, ObjScore = 64;

    [NonState] uint[]? _objLines, _objFinished;

    /// <summary>The object words of the last finished frame (null until <see cref="RecordObjects"/>), one per pixel: the object
    /// bits in bits 0-6, COLUP0, COLUP1 and COLUPF in bits 8-15, 16-23 and 24-31.</summary>
    internal uint[]? ObjectFrame => _objFinished;

    /// <summary>Starts recording the objects of each pixel (from the next pixel drawn).</summary>
    internal void RecordObjects()
    {
        _objLines ??= new uint[MaxLines * Width];
        _objFinished ??= new uint[MaxLines * Width];
    }

    uint ObjectWord(bool p0, bool p1, bool m0, bool m1, bool bl, bool pf)
    {
        uint bits = (pf ? ObjPf : 0u) | (bl ? ObjBl : 0u) | (p0 ? ObjP0 : 0u) | (p1 ? ObjP1 : 0u) | (m0 ? ObjM0 : 0u) | (m1 ? ObjM1 : 0u);
        if ((Ctrlpf & 2) != 0 && (Ctrlpf & 4) == 0) bits |= ObjScore;
        return bits | (uint)Colup0 << 8 | (uint)Colup1 << 16 | (uint)Colupf << 24;
    }

    void FinishObjects(int lines)
    {
        Array.Copy(_objLines!, _objFinished!, lines * Width);
        if (lines < MaxLines) Array.Clear(_objFinished!, lines * Width, (MaxLines - lines) * Width);
    }
}
