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
    /// (InvalidDataException) and the walker keeps the undo data, so the caller's undo load restores the console. Returns the number
    /// of bytes the snapshot took: what follows it in <paramref name="data"/> belongs to the caller (a console's own sections).</summary>
    public static int Load(object root, ReadOnlyMemory<byte> data, IEnumerable<Array> excludedArrays, Func<bool>? isValid = null)
    {
        var seg = System.Runtime.InteropServices.MemoryMarshal.TryGetArray(data, out var arr)
            ? new MemoryStream(arr.Array!, arr.Offset, arr.Count, false) : new MemoryStream(data.ToArray());
        using (var br = new BinaryReader(seg, System.Text.Encoding.UTF8, true))
            new StateSerializer(br, excludedArrays).RunLoad(root, isValid);
        return (int)seg.Position;
    }

    /// <summary>
    /// The Brotli body of a save-state file, inflated, refusing one that comes out over <paramref name="max"/> bytes: a few
    /// kilobytes of Brotli can stand for gigabytes of zeros, so nothing is allocated past the cap. A damaged stream is an
    /// InvalidDataException. The file's bytes from <paramref name="offset"/> on are the body.
    /// </summary>
    public static byte[] InflateBody(byte[] file, int offset, int max)
    {
        using var raw = new MemoryStream();
        try
        {
            using var br = new System.IO.Compression.BrotliStream(new MemoryStream(file, offset, file.Length - offset), System.IO.Compression.CompressionMode.Decompress);
            var buf = new byte[81920];
            int n;
            while ((n = br.Read(buf)) > 0)
            {
                raw.Write(buf, 0, n);
                if (raw.Length > max) throw new InvalidDataException("Save state too large");
            }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException) { throw new InvalidDataException("Damaged save state", e); }
        return raw.ToArray();
    }

    /// <summary>
    /// The named flavour, for files that must load in later builds (StateFormat.cs): the field layout of every class met, then
    /// the data. <paramref name="signature"/> is the <see cref="LayoutSignature"/> of this build.
    /// </summary>
    public static byte[] SaveNamed(object root, IEnumerable<Array> excludedArrays, out uint signature)
    {
        var data = new MemoryStream();
        var body = new MemoryStream();
        using (var dw = new BinaryWriter(data, System.Text.Encoding.UTF8, true))
        using (var bw = new BinaryWriter(body, System.Text.Encoding.UTF8, true))
        {
            var ser = new StateSerializer(dw, excludedArrays, named: true);
            ser.Run(root);
            signature = ser.Signature;
            var layouts = ser.Layouts.ToArray();
            bw.Write((ushort)layouts.Length);
            foreach (var l in layouts) l.Write(bw);
            bw.Write(data.GetBuffer(), 0, (int)data.Length);
        }
        return body.ToArray();
    }

    /// <summary>Parses a body from <see cref="SaveNamed"/> of this or another build, whose root is a <paramref name="rootType"/>;
    /// nothing is changed until <see cref="NamedState.Apply"/>. A damaged body is an InvalidDataException.</summary>
    public static NamedState ReadNamed(byte[] body, Type rootType) => new(StateDocument.Read(body, rootType));

    /// <summary>Parses a raw body (<see cref="Save"/>) that a file of an earlier build carries with that build's
    /// <see cref="LayoutSignature"/>: the layouts of the earlier builds are a resource of <paramref name="assembly"/> in
    /// StateFormat's format, and the one whose signature matches is used. <paramref name="live"/> is the running console.</summary>
    public static NamedState ReadEarlier(byte[] body, uint signature, object live, System.Reflection.Assembly assembly, string resource) =>
        ReadEarlier(body, signature, live, assembly, resource, out _, exact: true);

    /// <summary>As above; with <paramref name="exact"/> false the body may go on past the state (a console's own sections, as
    /// <see cref="Load"/> allows), and <paramref name="used"/> is the number of bytes the state took.</summary>
    public static NamedState ReadEarlier(byte[] body, uint signature, object live, System.Reflection.Assembly assembly, string resource, out int used, bool exact)
    {
        ArgumentNullException.ThrowIfNull(live);
        var doc = StateDocument.ReadUnnamed(body, signature, live, StateLayout.Builds(assembly, resource), exact);
        used = doc.Used;
        return new(doc);
    }

    /// <summary>The body of a console's state file: format <paramref name="version"/> 2 is the named body (<see cref="SaveNamed"/>)
    /// of this or another build; 1 is the raw body (<see cref="Save"/>) of an earlier build, with that build's
    /// <see cref="LayoutSignature"/> in <paramref name="signature"/>, read through the layouts of the earlier builds kept as the
    /// resource <paramref name="resource"/> of <paramref name="live"/>'s assembly. <paramref name="live"/> is the running console,
    /// the root of the state. Nothing is changed until <see cref="NamedState.Apply"/>; a damaged body, or one of a build whose layout
    /// is not kept, is an InvalidDataException.</summary>
    public static NamedState ReadFile(int version, byte[] body, uint signature, object live, string resource)
    {
        ArgumentNullException.ThrowIfNull(live);
        return version >= 2 ? ReadNamed(body, live.GetType()) : ReadEarlier(body, signature, live, live.GetType().Assembly, resource);
    }

    /// <summary>A load by <see cref="NamedState.Apply"/> went through: the undo data a failed one keeps is not needed.</summary>
    public static void NamedLoadSucceeded() => StateSerializer.ClearUndo();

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

/// <summary>A save state's body parsed by <see cref="StateSnapshot.ReadNamed"/> or <see cref="StateSnapshot.ReadEarlier(byte[], uint, object, System.Reflection.Assembly, string)"/>.</summary>
public sealed class NamedState
{
    readonly StateDocument _doc;
    internal NamedState(StateDocument doc) { _doc = doc; }

    /// <summary>Copies the values into <paramref name="root"/> by field name: fields this build no longer has are skipped, and
    /// when the state lacks some of this build's fields <paramref name="powerOn"/> runs first, so those get power-on values. May
    /// throw half way: the caller keeps an undo snapshot (<see cref="StateSnapshot.Save"/>) and loads it back.</summary>
    public void Apply(object root, Action powerOn) => _doc.Apply(root, powerOn);

    /// <summary>The state holds an object of the class <paramref name="typeName"/> (its full name in the build that wrote it): an
    /// optional part such as a drive, so a console can say why a state does not fit before it is applied.</summary>
    public bool Holds(string typeName) => _doc.Holds(typeName);
}
