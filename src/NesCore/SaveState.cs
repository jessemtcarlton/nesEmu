using System.Collections.Concurrent;
using System.IO.Compression;
using System.Reflection;
using System.Globalization;
using System.Linq.Expressions;

namespace NesCore;

/// <summary>Marks a field that must not be written to / restored from save states (caches, audio buffers, ROM data...).</summary>
[AttributeUsage(AttributeTargets.Field)]
public sealed class NonStateAttribute : Attribute { }

/// <summary>Marks a class or array field that the console may legitimately not have (set to null by a load, a power-on or an
/// unload in normal operation, e.g. a cartridge's optional chip). A save state may null any other such field only if the live
/// console has it null already: a null in a field the console always has is refused (InvalidDataException) before the console
/// changes, since the next frame would fail on it.</summary>
[AttributeUsage(AttributeTargets.Field)]
public sealed class StateNullableAttribute : Attribute { }

/// <summary>Marks an array field whose length is part of the state (a buffer that grows, a snapshot of the media, a drive
/// channel's data): a state of another build brings its own length, where the named format otherwise keeps this build's length
/// (StateFormat.cs). On an array of arrays it holds for the items too. Code that indexes such an array checks its length.</summary>
[AttributeUsage(AttributeTargets.Field)]
public sealed class StateSizedAttribute : Attribute { }

/// <summary>Marks another emulation core's assembly (GbCore) whose classes and structs the save-state walker may serialize
/// like NesCore's own (see <see cref="StateSnapshot"/>).</summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class StateAssemblyAttribute : Attribute { }

/// <summary>
/// Reflection-based save-state serializer. Walks every instance field (public/private, all base classes) of
/// objects whose type lives in the NesCore assembly, starting from a root (the Nes). Fields are visited in a
/// deterministic order (base first, then by name). Objects are visited once (back-references are written as tags),
/// so loading restores values IN PLACE into the already-constructed object graph.
/// Skipped: static fields, [NonState] fields, strings, delegates, plain System.Object (locks), System.Threading types,
/// the cartridge ROM arrays. Two flavours: raw (rewind, run-ahead, rollback: no type information, same running build only) and
/// named (save-state files: objects carry a type number and back-references an object number, so that another build can read
/// them with the layout table stored next to them, see StateFormat.cs). Unsupported field types (List, Dictionary, ...) throw so they get noticed in tests.
/// </summary>
sealed class StateSerializer
{
    internal const byte TagNull = 0, TagNew = 1, TagSeen = 2, TagExcluded = 3;
    static readonly Assembly Core = typeof(StateSerializer).Assembly;
    static readonly ConcurrentDictionary<Assembly, bool> StateAssemblies = new();
    /// <summary>NesCore, or an assembly marked with <see cref="StateAssemblyAttribute"/>.</summary>
    static bool IsStateAssembly(Assembly a) => a == Core || StateAssemblies.GetOrAdd(a, static x => x.IsDefined(typeof(StateAssemblyAttribute), false));
    static readonly ConcurrentDictionary<Type, FieldInfo[]> FieldCache = new();
    /// <summary>How <see cref="Process"/> handles a field or element type (cached per type: the Type checks are slow next to
    /// the copying, and run-ahead and rewind walk the whole console every frame).</summary>
    enum Kind : byte { Enum, Primitive, Struct, Array, Class }
    static readonly ConcurrentDictionary<Type, Kind[]> FieldKindCache = new();
    /// <summary>Compiled readers and writers for the number and enum fields of classes (null where there is none), so that a
    /// snapshot neither boxes each value through FieldInfo.GetValue / SetValue nor allocates: run-ahead, rewind and rollback take
    /// one or more every frame, and the garbage they made cost collection pauses on phones. They write the same bytes as
    /// <see cref="Prim"/>. Not used where code cannot be compiled at run time (the interpreted fallback would be slower).</summary>
    static readonly ConcurrentDictionary<Type, FieldCodec?[]> CodecCache = new();
    static readonly bool CanCompile = System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeCompiled;
    /// <summary>The visited / excluded sets, kept per thread between runs (cleared, not reallocated).</summary>
    [ThreadStatic] static HashSet<object>? _seenPool, _excludedPool;

    readonly BinaryWriter? _w;
    readonly BinaryReader? _r;
    readonly HashSet<object> _seen;
    readonly HashSet<object> _excluded;
    uint _sig = 2166136261;
    // named flavour only
    readonly Dictionary<object, int>? _ids;
    readonly Dictionary<Type, int> _typeIds = new();
    readonly List<Type> _types = new();

    bool Writing => _w != null;
    /// <summary>Hash of the visited type/field layout (detects states from a different build).</summary>
    public uint Signature => _sig;

    public StateSerializer(BinaryWriter w, IEnumerable<Array> excludedArrays, bool named = false) : this(excludedArrays)
    {
        _w = w;
        if (named) _ids = new(ReferenceEqualityComparer.Instance);
    }
    public StateSerializer(BinaryReader r, IEnumerable<Array> excludedArrays) : this(excludedArrays) { _r = r; }

    StateSerializer(IEnumerable<Array> excludedArrays)
    {
        _seen = _seenPool ?? new(ReferenceEqualityComparer.Instance); _seenPool = null; // a nested serializer on this thread gets its own
        _excluded = _excludedPool ?? new(ReferenceEqualityComparer.Instance); _excludedPool = null;
        foreach (var a in excludedArrays) _excluded.Add(a);
    }

    void Mix(string s) { foreach (char c in s) _sig = (_sig ^ c) * 16777619; _sig = (_sig ^ 0xFF) * 16777619; }

    /// <summary>A raw load that failed: the class fields it set to null (by owner and field), kept for the undo load that follows
    /// on the same root. The state cannot rebuild an object, so without them the undo meets a null field with data for it and
    /// leaves the console broken. Cleared by the next load that succeeds.</summary>
    [ThreadStatic] static (object Root, Dictionary<(object Owner, FieldInfo Field), object> Nulled)? _failedLoad;
    /// <summary>Class fields the load in progress on this thread set to null (read path only; null until one is). Thread-static,
    /// not a field of the serializer: a load makes one serializer, and a serializer is kept as small as it was.</summary>
    [ThreadStatic] static Dictionary<(object Owner, FieldInfo Field), object>? _nulled;
    /// <summary>The nulled fields of a failed load on the same root, handed back to the load in progress (see <see cref="_failedLoad"/>).</summary>
    [ThreadStatic] static Dictionary<(object Owner, FieldInfo Field), object>? _revive;

    /// <summary>The owner and field of a nulled field, compared by reference (an object's own Equals is not what decides which
    /// object a state means).</summary>
    sealed class OwnerField : IEqualityComparer<(object Owner, FieldInfo Field)>
    {
        public static readonly OwnerField Instance = new();
        public bool Equals((object Owner, FieldInfo Field) x, (object Owner, FieldInfo Field) y) => ReferenceEquals(x.Owner, y.Owner) && ReferenceEquals(x.Field, y.Field);
        public int GetHashCode((object Owner, FieldInfo Field) k) => HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(k.Owner), System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(k.Field));
    }

    /// <summary>Reads a raw snapshot into <paramref name="root"/>. <paramref name="valid"/> runs after the walk, inside the same
    /// transaction: false refuses the load (InvalidDataException). A failure, whatever its cause, keeps what it nulled for the
    /// undo load (see <see cref="_failedLoad"/>); a failed undo keeps nothing, so no console stays alive on this thread.</summary>
    public void RunLoad(object root, Func<bool>? valid = null)
    {
        var failed = _failedLoad;
        _failedLoad = null;
        _revive = failed is { } f && ReferenceEquals(f.Root, root) ? f.Nulled : null;
        _nulled = null;
        try
        {
            Run(root);
            if (valid != null && !valid()) throw new InvalidDataException("Save state values out of range");
        }
        catch
        {
            if (_nulled != null && _revive == null) _failedLoad = (root, _nulled);
            throw;
        }
        finally
        {
            _nulled = null;
            _revive = null;
        }
    }

    /// <summary>A named-format load nulled <paramref name="owner"/>.<paramref name="f"/> (a field that may be null, see
    /// <see cref="StateNullableAttribute"/>): the object is kept for the undo load on the same root, as a failed raw load keeps it.</summary>
    internal static void KeepForUndo(object root, object owner, FieldInfo f, object old)
    {
        var nulled = _failedLoad is { } p && ReferenceEquals(p.Root, root) ? p.Nulled : new Dictionary<(object Owner, FieldInfo Field), object>(OwnerField.Instance);
        nulled[(owner, f)] = old;
        _failedLoad = (root, nulled);
    }

    /// <summary>A named-format load succeeded: nothing is left to undo.</summary>
    internal static void ClearUndo() => _failedLoad = null;

    /// <summary>Walks the graph from <paramref name="root"/>. Once per serializer.</summary>
    public void Run(object root)
    {
        try
        {
            _seen.Add(root);
            if (_ids != null) { _ids.Add(root, 0); TypeId(root.GetType()); }
            ProcessFields(root);
        }
        finally
        {
            _seen.Clear(); _excluded.Clear(); // hand the sets back for the next run (they hold no references now)
            _seenPool = _seen; _excludedPool = _excluded;
        }
    }

    /// <summary>Named flavour: the layouts of the types met, in type-number order.</summary>
    public IEnumerable<StateLayout> Layouts => _types.Select(StateLayout.Of);

    int TypeId(Type t)
    {
        if (_typeIds.TryGetValue(t, out int id)) return id;
        _typeIds[t] = id = _types.Count;
        _types.Add(t);
        foreach (var f in FieldsOf(t)) // structs are stored inline, without a number: list them too
        {
            var e = f.FieldType;
            while (e.IsArray) e = e.GetElementType()!;
            if (e.IsValueType && !e.IsPrimitive && !e.IsEnum) TypeId(e);
        }
        return id;
    }

    void WriteNew(object o)
    {
        _w!.Write(TagNew);
        if (_ids == null) return;
        _ids.Add(o, _ids.Count);
        if (o is not Array) _w.Write((ushort)TypeId(o.GetType()));
    }

    void WriteSeen(object o)
    {
        _w!.Write(TagSeen);
        if (_ids != null) _w.Write(_ids[o]);
    }

    static bool Skipped(FieldInfo f)
    {
        if (f.IsStatic || f.IsLiteral || f.IsDefined(typeof(NonStateAttribute), false)) return true;
        var t = f.FieldType;
        if (t == typeof(string) || t == typeof(object) || typeof(Delegate).IsAssignableFrom(t)) return true;
        if (t.Namespace != null && t.Namespace.StartsWith("System.Threading", StringComparison.Ordinal)) return true;
        return false;
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Save states walk NesCore's own types by reflection; the Android app roots the whole NesCore assembly (TrimmerRootAssembly) and is not AOT-compiled, so every field, type and array type exists at run time")]
    internal static FieldInfo[] FieldsOf(Type type) => FieldCache.GetOrAdd(type, static t =>
    {
        var list = new List<FieldInfo>();
        var chain = new Stack<Type>();
        for (var b = t; b != null && b != typeof(object); b = b.BaseType) chain.Push(b);
        foreach (var ty in chain)
            list.AddRange(ty.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(f => !Skipped(f)).OrderBy(f => f.Name, StringComparer.Ordinal));
        return list.ToArray();
    });

    static Kind KindOf(Type t) =>
        t.IsEnum ? Kind.Enum : t.IsPrimitive ? Kind.Primitive : t.IsValueType ? Kind.Struct : t.IsArray ? Kind.Array : Kind.Class;

    static Kind[] FieldKindsOf(Type type) =>
        FieldKindCache.GetOrAdd(type, static t => FieldsOf(t).Select(f => KindOf(f.FieldType)).ToArray());

    /// <summary><see cref="Struct"/>: the field is a struct, written inline (the named flavour, which signs each struct's layout,
    /// takes the reflection path for it instead).</summary>
    sealed class FieldCodec(Action<object, BinaryWriter> write, Action<object, BinaryReader> read, bool isStruct)
    {
        public readonly Action<object, BinaryWriter> Write = write;
        public readonly Action<object, BinaryReader> Read = read;
        public readonly bool Struct = isStruct;
    }

    static FieldCodec?[]? CodecsOf(Type type) => !CanCompile || type.IsValueType ? null : CodecCache.GetOrAdd(type, static t =>
    {
        var fields = FieldsOf(t);
        var kinds = FieldKindsOf(t);
        var codecs = new FieldCodec?[fields.Length];
        for (int i = 0; i < fields.Length; i++)
            if (kinds[i] is Kind.Primitive or Kind.Enum or Kind.Struct && !fields[i].IsInitOnly) codecs[i] = Compile(fields[i], kinds[i]);
        return codecs;
    });

    /// <summary>
    /// Compiled ((T)o).f: a number or enum written as / read from its primitive exactly as <see cref="Prim"/> does (enums as their
    /// underlying type, char as UInt16); a NesCore struct of only such fields as those fields in order, as
    /// <see cref="ProcessFields"/> would. Null: not compiled (the reflection path handles it, or throws for what it does not support).
    /// </summary>
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Only used when RuntimeFeature.IsDynamicCodeCompiled is true")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Save states walk NesCore's own types by reflection; the Android app roots the whole NesCore assembly (TrimmerRootAssembly)")]
    static FieldCodec? Compile(FieldInfo f, Kind kind)
    {
        var o = Expression.Parameter(typeof(object), "o");
        var w = Expression.Parameter(typeof(BinaryWriter), "w");
        var r = Expression.Parameter(typeof(BinaryReader), "r");
        var field = Expression.Field(Expression.Convert(o, f.DeclaringType!), f);
        var writes = new List<Expression>(); var reads = new List<Expression>();
        if (kind == Kind.Struct)
        {
            var st = f.FieldType;
            if (!IsStateAssembly(st.Assembly)) return null;
            var inner = FieldsOf(st); var innerKinds = FieldKindsOf(st);
            if (inner.Length == 0) return null;
            for (int i = 0; i < inner.Length; i++)
                if (innerKinds[i] is not (Kind.Primitive or Kind.Enum) || inner[i].IsInitOnly || !Leaf(Expression.Field(field, inner[i]), w, r, writes, reads)) return null;
        }
        else if (!Leaf(field, w, r, writes, reads)) return null;
        var write = Expression.Lambda<Action<object, BinaryWriter>>(Expression.Block(writes), o, w).Compile();
        var load = Expression.Lambda<Action<object, BinaryReader>>(Expression.Block(reads), o, r).Compile();
        return new FieldCodec(write, load, kind == Kind.Struct);
    }

    /// <summary>The write and the read of one number or enum <paramref name="member"/>; false for a type <see cref="Prim"/> does not support.</summary>
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "BinaryWriter / BinaryReader methods of the primitive types are part of the framework's public surface")]
    static bool Leaf(MemberExpression member, ParameterExpression w, ParameterExpression r, List<Expression> writes, List<Expression> reads)
    {
        var ft = member.Type;
        var prim = ft.IsEnum ? Enum.GetUnderlyingType(ft) : ft;
        var wire = prim == typeof(char) ? typeof(ushort) : prim;
        string? read = Type.GetTypeCode(wire) switch
        {
            TypeCode.Boolean => "ReadBoolean", TypeCode.Byte => "ReadByte", TypeCode.SByte => "ReadSByte",
            TypeCode.Int16 => "ReadInt16", TypeCode.UInt16 => "ReadUInt16", TypeCode.Int32 => "ReadInt32", TypeCode.UInt32 => "ReadUInt32",
            TypeCode.Int64 => "ReadInt64", TypeCode.UInt64 => "ReadUInt64", TypeCode.Single => "ReadSingle", TypeCode.Double => "ReadDouble",
            _ => null,
        };
        var writeMethod = typeof(BinaryWriter).GetMethod(nameof(BinaryWriter.Write), [wire]);
        var readMethod = read == null ? null : typeof(BinaryReader).GetMethod(read, Type.EmptyTypes);
        if (writeMethod == null || readMethod == null) return false;
        writes.Add(Expression.Call(w, writeMethod, Expression.Convert(member, wire)));
        reads.Add(Expression.Assign(member, Expression.Convert(Expression.Call(r, readMethod), ft)));
        return true;
    }

    /// <summary>Processes the fields of a class instance or a boxed struct.</summary>
    void ProcessFields(object o)
    {
        var type = o.GetType();
        bool sign = _ids != null; // only the named flavour reports a layout signature
        if (sign) Mix(type.FullName ?? type.Name);
        var fields = FieldsOf(type);
        var kinds = FieldKindsOf(type);
        var codecs = CodecsOf(type);
        for (int i = 0; i < fields.Length; i++)
        {
            var f = fields[i];
            if (sign) Mix(f.Name);
            if (codecs?[i] is { } codec && !(sign && codec.Struct))
            {
                if (Writing) codec.Write(o, _w!); else codec.Read(o, _r!);
                continue;
            }
            var cur = f.GetValue(o);
            var kind = kinds[i];
            // a field a failed load nulled gets its object back: the state has data for it, and the object holds the undo's values
            bool revived = false;
            if (!Writing && cur == null && kind is Kind.Class or Kind.Array && _revive != null && _revive.Remove((o, f), out var old)) { cur = old; revived = true; }
            var nv = Process(kind, f.FieldType, cur, f);
            if (!Writing && cur != null && nv == null && kind is Kind.Class or Kind.Array)
            {
                // the state empties a field the console has: the next frame would fail on it unless the field may be null
                if (!f.IsDefined(typeof(StateNullableAttribute), false))
                    throw new InvalidDataException($"Save state is corrupt: {f.DeclaringType!.Name}.{f.Name} is empty in the state, but the console always has it");
                (_nulled ??= new(OwnerField.Instance))[(o, f)] = cur;
            }
            // writing changes nothing; a read stores values (boxed copies) and replaced arrays back
            if (!Writing && (revived || !ReferenceEquals(nv, cur) || kind is Kind.Enum or Kind.Primitive or Kind.Struct)) f.SetValue(o, nv);
        }
    }

    object? Process(Kind kind, Type t, object? cur, FieldInfo? ctx)
    {
        switch (kind)
        {
            case Kind.Enum:
            {
                var u = Enum.GetUnderlyingType(t);
                return Enum.ToObject(t, Prim(u, cur != null ? Convert.ChangeType(cur, u, CultureInfo.InvariantCulture) : null));
            }
            case Kind.Primitive: return Prim(t, cur);
            case Kind.Struct:
                if (!IsStateAssembly(t.Assembly)) throw new NotSupportedException($"Save state: unsupported value type {t} ({ctx?.DeclaringType}.{ctx?.Name}); mark it [NonState]");
                ProcessFields(cur!);
                return cur;
            case Kind.Array: return ProcessArray(t, (Array?)cur, ctx);
            default: return ProcessClass(cur, ctx);
        }
    }

    object? ProcessClass(object? cur, FieldInfo? ctx)
    {
        if (Writing)
        {
            if (cur == null) { _w!.Write(TagNull); return cur; }
            CheckSupported(cur.GetType(), ctx);
            if (!_seen.Add(cur)) { WriteSeen(cur); return cur; }
            WriteNew(cur);
            ProcessFields(cur);
            return cur;
        }
        byte tag = _r!.ReadByte();
        switch (tag)
        {
            case TagNull: return null;
            case TagSeen: return cur;
            default:
                if (cur == null) throw new InvalidDataException($"Save state: field {ctx?.DeclaringType}.{ctx?.Name} is null but the state has data for it");
                _seen.Add(cur);
                ProcessFields(cur);
                return cur;
        }
    }

    static void CheckSupported(Type rt, FieldInfo? ctx)
    {
        if (!IsStateAssembly(rt.Assembly) || typeof(Delegate).IsAssignableFrom(rt))
            throw new NotSupportedException($"Save state: unsupported type {rt} in {ctx?.DeclaringType}.{ctx?.Name}; mark the field [NonState] or use arrays/NesCore classes");
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Save states walk NesCore's own types by reflection; the Android app roots the whole NesCore assembly (TrimmerRootAssembly) and is not AOT-compiled, so every field, type and array type exists at run time")]
    object? ProcessArray(Type at, Array? cur, FieldInfo? ctx)
    {
        var et = at.GetElementType()!;
        if (at.GetArrayRank() != 1) throw new NotSupportedException($"Save state: multi-dimensional array in {ctx?.DeclaringType}.{ctx?.Name}");
        if (Writing)
        {
            if (cur == null) { _w!.Write(TagNull); return cur; }
            if (_excluded.Contains(cur)) { _w!.Write(TagExcluded); return cur; }
            if (!_seen.Add(cur)) { WriteSeen(cur); return cur; }
            WriteNew(cur);
            _w!.Write(cur.Length);
            if (et.IsPrimitive) _w.Write(RawBytes(cur));
            else
            {
                var ek = KindOf(et);
                for (int i = 0; i < cur.Length; i++) Process(ek, et, cur.GetValue(i), ctx);
            }
            return cur;
        }
        byte tag = _r!.ReadByte();
        if (tag == TagNull) return null;
        if (tag == TagSeen || tag == TagExcluded) return cur;
        int len = _r.ReadInt32();
        // The length comes from the file or a netplay peer: check it against the bytes left before anything is allocated
        // (a 0x7FFFFFFF length would be gigabytes). Every element of a non-primitive array takes at least one byte.
        long left = _r.BaseStream.Length - _r.BaseStream.Position;
        if (len < 0 || (et.IsPrimitive ? (long)len * PrimitiveSize(et) : len) > left)
            throw new InvalidDataException($"Save state is truncated or corrupt: array length {len} in {ctx?.DeclaringType}.{ctx?.Name} does not fit the data");
        if (cur == null || cur.Length != len) cur = Array.CreateInstance(et, len);
        _seen.Add(cur);
        if (et.IsPrimitive)
        {
            var bytes = RawBytes(cur);
            for (int got = 0, n; got < bytes.Length; got += n)
                if ((n = _r.Read(bytes[got..])) == 0) throw new EndOfStreamException("Save state ends inside an array");
        }
        else
        {
            var ek = KindOf(et);
            // an array of arrays marked [StateNullable] may hold empty items (drive channels, open files): the state may empty one the console
            // has, and the item is kept for the undo load. An array of objects keeps its items: a state that empties one is refused.
            for (int i = 0; i < len; i++)
            {
                var old = cur.GetValue(i);
                if (!Writing && old == null && ek == Kind.Array && _revive != null
                    && _revive.TryGetValue((cur, ctx!), out var kept) && kept is List<(int Index, object Item)> kepts)
                {
                    // no lambda here: a closure over the loop variable would be allocated for every item of every array
                    int pos = -1;
                    for (int q = 0; q < kepts.Count && pos < 0; q++) if (kepts[q].Index == i) pos = q;
                    if (pos >= 0)
                    {
                        old = kepts[pos].Item; // the undo of a failed load gives the item back
                        kepts.RemoveAt(pos);
                    }
                    if (kepts.Count == 0) _revive.Remove((cur, ctx!));
                }
                var nv = Process(ek, et, old, ctx);
                if (!Writing && old != null && nv == null && ek is Kind.Class or Kind.Array)
                {
                    if (ek == Kind.Class || ctx == null || !ctx.IsDefined(typeof(StateNullableAttribute), false)) // read only here: a reflection call allocates
                        throw new InvalidDataException($"Save state is corrupt: an item of {ctx?.DeclaringType?.Name}.{ctx?.Name} is empty in the state, but the console has it");
                    var nulled = _nulled ??= new(OwnerField.Instance);
                    if (!nulled.TryGetValue((cur, ctx!), out var list)) nulled[(cur, ctx!)] = list = new List<(int Index, object Item)>();
                    ((List<(int Index, object Item)>)list).Add((i, old));
                }
                cur.SetValue(nv, i);
            }
        }
        return cur;
    }

    /// <summary>Bytes one element of a primitive array takes in a state (bool is one byte here, not the marshalling size).</summary>
    static int PrimitiveSize(Type t) => Type.GetTypeCode(t) switch
    {
        TypeCode.Boolean or TypeCode.Byte or TypeCode.SByte => 1,
        TypeCode.Char or TypeCode.Int16 or TypeCode.UInt16 => 2,
        TypeCode.Int32 or TypeCode.UInt32 or TypeCode.Single => 4,
        TypeCode.Int64 or TypeCode.UInt64 or TypeCode.Double => 8,
        _ => throw new NotSupportedException($"Save state: unsupported primitive {t}"),
    };

    /// <summary>The bytes of an array of primitives, in place (no copy).</summary>
    static Span<byte> RawBytes(Array a)
        => System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(a), Buffer.ByteLength(a));

    object Prim(Type t, object? cur)
    {
        if (Writing)
        {
            var w = _w!;
            switch (Type.GetTypeCode(t))
            {
                case TypeCode.Boolean: w.Write((bool)cur!); break;
                case TypeCode.Byte: w.Write((byte)cur!); break;
                case TypeCode.SByte: w.Write((sbyte)cur!); break;
                case TypeCode.Char: w.Write((ushort)(char)cur!); break;
                case TypeCode.Int16: w.Write((short)cur!); break;
                case TypeCode.UInt16: w.Write((ushort)cur!); break;
                case TypeCode.Int32: w.Write((int)cur!); break;
                case TypeCode.UInt32: w.Write((uint)cur!); break;
                case TypeCode.Int64: w.Write((long)cur!); break;
                case TypeCode.UInt64: w.Write((ulong)cur!); break;
                case TypeCode.Single: w.Write((float)cur!); break;
                case TypeCode.Double: w.Write((double)cur!); break;
                default: throw new NotSupportedException($"Save state: unsupported primitive {t}");
            }
            return cur!;
        }
        var r = _r!;
        return Type.GetTypeCode(t) switch
        {
            TypeCode.Boolean => r.ReadBoolean(),
            TypeCode.Byte => r.ReadByte(),
            TypeCode.SByte => r.ReadSByte(),
            TypeCode.Char => (char)r.ReadUInt16(),
            TypeCode.Int16 => r.ReadInt16(),
            TypeCode.UInt16 => r.ReadUInt16(),
            TypeCode.Int32 => r.ReadInt32(),
            TypeCode.UInt32 => r.ReadUInt32(),
            TypeCode.Int64 => r.ReadInt64(),
            TypeCode.UInt64 => r.ReadUInt64(),
            TypeCode.Single => r.ReadSingle(),
            TypeCode.Double => r.ReadDouble(),
            _ => throw new NotSupportedException($"Save state: unsupported primitive {t}"),
        };
    }
}

public sealed partial class Nes
{
    const uint StateMagic = 0x53534E45; // "ENSS"
    const int StateVersion = 2; // 2: the body starts with the layout table (StateFormat.cs); version 1 states still load

    IEnumerable<byte[]> StateExcludedArrays()
    {
        yield return Cart!.Prg;
        if (!Cart.ChrIsRam) yield return Cart.Chr;
    }

    /// <summary>Serializes the complete emulation state (not the ROM) to a compressed blob. Call between frames.</summary>
    public byte[] SaveState()
    {
        if (Cart == null) throw new InvalidOperationException("No cartridge loaded");
        var data = new MemoryStream(); var body = new MemoryStream();
        uint sig;
        using (var dw = new BinaryWriter(data, System.Text.Encoding.UTF8, true))
        using (var bw = new BinaryWriter(body, System.Text.Encoding.UTF8, true))
        {
            var ser = new StateSerializer(dw, StateExcludedArrays(), named: true);
            ser.Run(this);
            sig = ser.Signature;
            var layouts = ser.Layouts.ToArray();
            bw.Write((ushort)layouts.Length);
            foreach (var l in layouts) l.Write(bw);
            bw.Write(data.GetBuffer(), 0, (int)data.Length);
        }
        var outMs = new MemoryStream();
        using (var hw = new BinaryWriter(outMs, System.Text.Encoding.UTF8, true))
        {
            hw.Write(StateMagic); hw.Write(StateVersion); hw.Write(Cart.Crc); hw.Write(sig); hw.Write((int)body.Length);
        }
        using (var z = new BrotliStream(outMs, CompressionLevel.Fastest, true)) z.Write(body.GetBuffer(), 0, (int)body.Length);
        return outMs.ToArray();
    }

    /// <summary>
    /// Restores a state produced by <see cref="SaveState"/> for the same ROM, by this or an earlier build (StateFormat.cs).
    /// Throws InvalidDataException if it does not fit; the running game is then unchanged.
    /// </summary>
    public void LoadState(byte[] data)
    {
        if (Cart == null) throw new InvalidOperationException("No cartridge loaded");
        const int HeaderSize = 20;
        if (data.Length < HeaderSize) throw new InvalidDataException("Not a save state (too short)");
        using var hr = new BinaryReader(new MemoryStream(data, 0, HeaderSize));
        if (hr.ReadUInt32() != StateMagic) throw new InvalidDataException("Not a save state (bad magic)");
        int ver = hr.ReadInt32();
        if (ver > StateVersion) throw new InvalidDataException("This save state was made by a newer version of the emulator");
        if (ver < 1) throw new InvalidDataException($"Unsupported save state version {ver}");
        uint crc = hr.ReadUInt32(), sig = hr.ReadUInt32();
        int len = hr.ReadInt32();
        if (crc != Cart.Crc) throw new InvalidDataException("This save state belongs to a different ROM");
        if (len is < 0 or > 64 << 20) throw new InvalidDataException("Save state is truncated or corrupt");

        var body = new byte[len];
        using (var z = new BrotliStream(new MemoryStream(data, HeaderSize, data.Length - HeaderSize), CompressionMode.Decompress))
        {
            int got = 0, n;
            try { while (got < len && (n = z.Read(body, got, len - got)) > 0) got += n; }
            catch (InvalidOperationException) { got = -1; } // invalid Brotli data
            if (got != len) throw new InvalidDataException("Save state is truncated or corrupt");
        }
        var doc = ver == 1 ? StateDocument.ReadV1(body, sig, this) : StateDocument.Read(body); // the whole file is checked before anything changes

        var undo = new MemoryStream();
        SaveStateRaw(undo);
        var undoPicture = (uint[])Ppu.FrameBuffer.Clone();
        int sampleRate = Apu.SampleRate; // host audio setting, not emulation state
        var (reg, cpuRev, ppuRev) = (Region, CpuRevision, PpuRevision);
        try
        {
            doc.Apply(this);
            if (!StateIsConsistent()) throw new InvalidDataException("Save state is corrupt (impossible clock or PPU position)");
            if (_mapper is Mappers.FdsMapper fds) fds.UseStateBios(); // last: the disk game goes on with the BIOS it was saved with, or is refused
        }
        catch
        {
            LoadStateRaw(undo.ToArray(), keepAudio: true);
            undoPicture.CopyTo(Ppu.FrameBuffer, 0);
            throw;
        }
        StateSerializer.ClearUndo(); // the named load went through: the nulled fields it kept are not needed
        Apu.SampleRate = sampleRate;
        AfterStateLoad(reg, cpuRev, ppuRev);
        Apu.ClearAudioBuffer();
    }

    /// <summary>Fast internal snapshot: same serializer, no header and no compression, written into a reusable stream. Used by rewind.</summary>
    public void SaveStateRaw(MemoryStream body)
    {
        if (Cart == null) throw new InvalidOperationException("No cartridge loaded");
        body.SetLength(0);
        using var bw = new BinaryWriter(body, System.Text.Encoding.UTF8, true);
        new StateSerializer(bw, StateExcludedArrays().Cast<Array>().Append(Ppu.FrameBuffer)).Run(this);
    }

    /// <summary>Restores a snapshot made by <see cref="SaveStateRaw"/> on this same Nes instance (no layout/ROM checks). The PPU frame buffer is NOT part of raw snapshots (run a frame to re-render).
    /// <paramref name="keepAudio"/>: leave the queued output samples alone (run-ahead keeps the real frame's audio).</summary>
    public void LoadStateRaw(ReadOnlyMemory<byte> data, bool keepAudio = false)
    {
        if (Cart == null) throw new InvalidOperationException("No cartridge loaded");
        var seg = System.Runtime.InteropServices.MemoryMarshal.TryGetArray(data, out var arr)
            ? new MemoryStream(arr.Array!, arr.Offset, arr.Count, false) : new MemoryStream(data.ToArray());
        using var br = new BinaryReader(seg);
        int sampleRate = Apu.SampleRate;
        var (reg, cpuRev, ppuRev) = (Region, CpuRevision, PpuRevision);
        new StateSerializer(br, StateExcludedArrays().Cast<Array>().Append(Ppu.FrameBuffer)).RunLoad(this);
        Apu.SampleRate = sampleRate;
        AfterStateLoad(reg, cpuRev, ppuRev);
        if (!keepAudio) Apu.ClearAudioBuffer();
    }
}
