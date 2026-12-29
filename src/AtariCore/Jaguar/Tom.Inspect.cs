using NesCore;

namespace AtariCore;

// What the sprite viewer needs of the Object Processor (Jaguar.Inspect.cs). The Object Processor writes each bit-mapped object's
// header back as it draws it (the height down, the data on), so the list in memory after a frame no longer says what was shown.
// Once a viewer has asked, the first line each object draws in a frame notes its header phrases as they were then, with the
// line; the frame's notes are kept when it ends. Until a viewer asks nothing is noted (one null check an object a line).
public sealed partial class Tom
{
    /// <summary>A bit-mapped object as it began to draw: its address, its header phrases and the half line (VC) and picture row
    /// it began on (-1: not on a shown line).</summary>
    internal sealed record ObjectEntry(uint Address, ulong P0, ulong P1, ulong P2, int Vc, int Row);

    [NonState] List<ObjectEntry>? _objLog;
    [NonState] HashSet<uint>? _objSeen;
    [NonState] List<ObjectEntry> _objShown = [];

    /// <summary>The bit-mapped objects of the last finished frame, in list order of their first line.</summary>
    internal IReadOnlyList<ObjectEntry> LastFrameObjects => _objShown;

    /// <summary>Starts noting the objects drawn (from the next line).</summary>
    internal void LogObjects()
    {
        _objLog ??= [];
        _objSeen ??= [];
    }

    /// <summary>The line at half line <paramref name="vc"/> is shown as picture row <paramref name="row"/>.</summary>
    internal void ShownRow(int vc, int row)
    {
        if (_objLog == null) return;
        foreach (var i in _pendingRows) if (_objLog[i].Vc == vc) _objLog[i] = _objLog[i] with { Row = row };
        _pendingRows.Clear();
    }

    [NonState] readonly List<int> _pendingRows = [];

    void LogObject(uint addr, ulong p0, ulong p1, ulong p2, int vc)
    {
        if (!_objSeen!.Add(addr)) return;
        _pendingRows.Add(_objLog!.Count); // the row is known once the line is shown (ShownRow, after the list ran)
        _objLog.Add(new ObjectEntry(addr, p0, p1, p2, vc, -1));
    }

    /// <summary>The frame is over: its objects become the list the viewer shows.</summary>
    internal void EndLogFrame()
    {
        if (_objLog == null) return;
        _objShown = _objLog;
        _objLog = new List<ObjectEntry>(_objShown.Count);
        _objSeen!.Clear();
        _pendingRows.Clear();
    }
}
