namespace NesCore;

/// <summary>
/// The save-state walker (<see cref="StateSerializer"/>, raw flavour) for consoles other than the NES: every instance field
/// reachable from <c>root</c> whose type lives in NesCore or in an assembly marked <see cref="StateAssemblyAttribute"/> is
/// written, except <see cref="NonStateAttribute"/> fields and the arrays listed as excluded (ROM data). Loading restores the
/// values in place into the same, already built object graph, so it is meant for the running build only (rewind, run-ahead,
/// files that carry <see cref="LayoutSignature"/> to refuse other builds).
/// </summary>
public static class StateSnapshot
{
    /// <summary>Writes the state reachable from <paramref name="root"/> into <paramref name="body"/> (cleared first).</summary>
    public static void Save(object root, MemoryStream body, IEnumerable<Array> excludedArrays)
    {
        body.SetLength(0);
        using var bw = new BinaryWriter(body, System.Text.Encoding.UTF8, true);
        new StateSerializer(bw, excludedArrays).Run(root);
    }

    /// <summary>Reads a snapshot made by <see cref="Save"/> back into <paramref name="root"/>. A truncated or foreign snapshot
    /// throws (<see cref="EndOfStreamException"/>, <see cref="InvalidDataException"/>) and may leave the graph half loaded: callers
    /// keep an undo snapshot. <paramref name="isValid"/> checks the values once the walk is done; false refuses the state
    /// (InvalidDataException) and the walker keeps the undo data, so the caller's undo load restores the console.</summary>
    public static void Load(object root, ReadOnlyMemory<byte> data, IEnumerable<Array> excludedArrays, Func<bool>? isValid = null)
    {
        var seg = System.Runtime.InteropServices.MemoryMarshal.TryGetArray(data, out var arr)
            ? new MemoryStream(arr.Array!, arr.Offset, arr.Count, false) : new MemoryStream(data.ToArray());
        using var br = new BinaryReader(seg);
        new StateSerializer(br, excludedArrays).RunLoad(root, isValid);
    }

    /// <summary>Hash of the type and field layout reachable from <paramref name="root"/> (changes when a build adds, removes or
    /// renames saved fields), for refusing snapshots of another build.</summary>
    public static uint LayoutSignature(object root, IEnumerable<Array> excludedArrays)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, System.Text.Encoding.UTF8, true);
        var ser = new StateSerializer(bw, excludedArrays, named: true);
        ser.Run(root);
        return ser.Signature;
    }
}
