using System.Collections.Concurrent;
using System.IO.Compression;
using System.Reflection;
using System.Globalization;

namespace NesCore;

/// <summary>
/// A former name of a save-state field or class. Put it on anything that is renamed, so states made before the rename
/// still find it: the bare old field name on a field, the old full type name ("NesCore.Mappers.OldName") on a class.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = true, Inherited = false)]
public sealed class FormerNameAttribute(string name) : Attribute { public string Name => name; }

// Save states that survive emulator updates.
//
// A version 2 state carries the field layout (class -> field names and types) of the build that wrote it. Loading parses the
// whole body with THAT layout into a tree (StateDocument) before the running game is touched, then copies the values into the
// live objects by field name:
//   - a field this build no longer has is skipped;
//   - a field the state does not have keeps its power-on value (the console is power-cycled first when there is any);
//   - numbers are converted when a field's type changed; arrays that changed size keep this build's size, except [StateSized] ones.
// Version 1 states had no layout, only a hash of it. The layouts of every build that wrote version 1 states were recovered from
// the git history (Resources/state-layouts-v1.txt.gz); the one whose hash matches is used.
//
// What this cannot see is a change of MEANING under an unchanged name (units, reordered enum members, ...): use a new field
// name for that. `NesTest statecompat` loads states of earlier builds.

/// <summary>One serialized field. <see cref="Kind"/>: "p" + TypeCode (primitives, enums), "a" + element kind, "s" + struct name, "c" + class name.</summary>
sealed record StateField(string Declaring, string Name, string Kind);

/// <summary>The serialized fields of a class / struct, in stream order.</summary>
sealed class StateLayout(string name, StateField[] fields)
{
    public readonly string Name = name;
    public readonly StateField[] Fields = fields;

    static readonly ConcurrentDictionary<Type, StateLayout> Cache = new();

    /// <summary>The layout of a type in this build.</summary>
    public static StateLayout Of(Type type) => Cache.GetOrAdd(type, static t => new StateLayout(t.FullName!,
        StateSerializer.FieldsOf(t).Select(f => new StateField(f.DeclaringType!.FullName!, f.Name, KindOf(f.FieldType))).ToArray()));

    static string KindOf(Type t)
    {
        if (t.IsEnum) t = Enum.GetUnderlyingType(t);
        if (t.IsPrimitive) return "p" + (int)Type.GetTypeCode(t);
        if (t.IsArray) return "a" + KindOf(t.GetElementType()!);
        return (t.IsValueType ? "s" : "c") + t.FullName;
    }

    public bool SameAs(StateLayout o) => Name == o.Name && Fields.AsSpan().SequenceEqual(o.Fields);

    /// <summary>Index of the field that holds this build's field <paramref name="f"/>, or -1.</summary>
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Save states walk NesCore's own types by reflection; the Android app roots the whole NesCore assembly (TrimmerRootAssembly) and is not AOT-compiled, so every field, type and array type exists at run time")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Save states walk NesCore's own types by reflection; the Android app roots the whole NesCore assembly (TrimmerRootAssembly) and is not AOT-compiled, so every field, type and array type exists at run time")]
    public int Find(FieldInfo f)
    {
        string decl = f.DeclaringType!.FullName!;
        int i = Array.FindIndex(Fields, x => x.Name == f.Name && x.Declaring == decl);
        if (i >= 0) return i;
        // moved to another class of the hierarchy, or renamed (only when unambiguous)
        foreach (var n in f.GetCustomAttributes<FormerNameAttribute>(false).Select(a => a.Name).Prepend(f.Name))
        {
            i = Array.FindIndex(Fields, x => x.Name == n);
            if (i < 0 || Array.FindIndex(Fields, i + 1, x => x.Name == n) >= 0) continue;
            // not moved if its old home still has it: then this is a new field that happens to share the name
            const BindingFlags own = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            var home = f.DeclaringType!.Assembly.GetType(Fields[i].Declaring) ?? typeof(StateLayout).Assembly.GetType(Fields[i].Declaring);
            if (home?.GetField(n, own) == null) return i;
        }
        return -1;
    }

    public void Write(BinaryWriter w)
    {
        w.Write(Name);
        w.Write((ushort)Fields.Length);
        foreach (var f in Fields) { w.Write(f.Declaring == Name ? "" : f.Declaring); w.Write(f.Name); w.Write(f.Kind); }
    }

    public static StateLayout Read(BinaryReader r)
    {
        string name = r.ReadString();
        var fields = new StateField[r.ReadUInt16()];
        for (int i = 0; i < fields.Length; i++)
        {
            string d = r.ReadString();
            fields[i] = new StateField(d.Length == 0 ? name : d, r.ReadString(), r.ReadString());
        }
        return new StateLayout(name, fields);
    }

    static readonly Lazy<Dictionary<string, StateLayout>[]> V1 = new(() => LoadBuilds(typeof(StateLayout).Assembly, "NesCore.state-layouts-v1.txt.gz"));
    /// <summary>The layouts of the builds that wrote version 1 states, newest first.</summary>
    public static Dictionary<string, StateLayout>[] Version1Builds => V1.Value;

    static readonly ConcurrentDictionary<(Assembly, string), Dictionary<string, StateLayout>[]> BuildTables = new();
    /// <summary>The layouts of earlier builds kept as a resource of another core's assembly (the same format as NesCore's), in
    /// the file's order.</summary>
    public static Dictionary<string, StateLayout>[] Builds(Assembly assembly, string resource) =>
        BuildTables.GetOrAdd((assembly, resource), static k => LoadBuilds(k.Item1, k.Item2));

    // "T <type>" + its fields ("declaring|name|kind") = one layout, numbered in file order; "B <commit> <n,n,...>" = one build.
    static Dictionary<string, StateLayout>[] LoadBuilds(Assembly assembly, string resource)
    {
        using var s = assembly.GetManifestResourceStream(resource);
        if (s == null) return [];
        using var r = new StreamReader(new GZipStream(s, CompressionMode.Decompress));
        var all = new List<StateLayout>(); var builds = new List<Dictionary<string, StateLayout>>();
        string? type = null; var fields = new List<StateField>();
        void Flush() { if (type != null) all.Add(new StateLayout(type, fields.ToArray())); type = null; fields.Clear(); }
        while (r.ReadLine() is { } line)
        {
            if (line.StartsWith("T ", StringComparison.Ordinal)) { Flush(); type = line[2..]; }
            else if (line.StartsWith("B ", StringComparison.Ordinal))
            {
                Flush();
                builds.Add(line.Split(' ')[2].Split(',').Select(n => all[int.Parse(n, CultureInfo.InvariantCulture)]).ToDictionary(l => l.Name));
            }
            else { var p = line.Split('|'); fields.Add(new StateField(p[0], p[1], p[2])); }
        }
        return builds.ToArray();
    }
}

/// <summary>A save state's body parsed with the layout it was written with; see the notes at the top of this file.</summary>
sealed class StateDocument
{
    sealed class Obj(StateLayout layout, object?[] values) { public readonly StateLayout Layout = layout; public readonly object?[] Values = values; public bool Applied; }
    sealed class Arr(string elem, int length) { public readonly string Elem = elem; public readonly int Length = length; public byte[]? Raw; public object?[]? Items; public bool Applied; }
    /// <summary>Not in the state: ROM data, or (version 1) an object stored elsewhere in it.</summary>
    static readonly object Keep = new();

    readonly BinaryReader _r;
    /// <summary>The class at the root of the state (the console), and the assembly its types live in besides NesCore.</summary>
    readonly Type _rootType;
    readonly Dictionary<string, StateLayout> _layouts;
    readonly StateLayout[]? _types; // version 2: by type number
    readonly List<object> _objects = new(); // version 2: by object number
    readonly HashSet<StateLayout> _used = new();
    uint _sig = 2166136261;
    Obj _root = null!;
    bool _sameLayout;
    object? _applyRoot; // the console Apply copies into: the undo key of the fields it empties
    /// <summary>Values the body may still make: each field value and each item of an array of objects takes heap (a boxed number,
    /// a slot, an object). The layout comes from the file, so a few bytes of Brotli could ask for millions of them.</summary>
    long _valueBudget;

    /// <summary>One value per this many bytes of the body at most. Measured on the 526 NES state loads of statecompat (fixtures from
    /// earlier builds): the densest holds one value per 663 bytes (Castlevania III, its MMC5), so 64 leaves a wide margin, and the objects a hostile body can make
    /// stay about its own size.</summary>
    const int BodyBytesPerValue = 64;
    /// <summary>The budget of a small body: a chip's own part of a state (the Super NES MSU-1's, about 60 values in 400 bytes of
    /// layout and data) holds more values than its size by the rule above; this many values take well under a megabyte.</summary>
    const int MinValueBudget = 4096;

    StateDocument(BinaryReader r, Type rootType, Dictionary<string, StateLayout> layouts, StateLayout[]? types)
    {
        _r = r; _rootType = rootType; _layouts = layouts; _types = types;
        _valueBudget = Math.Max(r.BaseStream.Length / BodyBytesPerValue, MinValueBudget);
    }

    static InvalidDataException Corrupt() => new("Save state is truncated or corrupt");

    /// <summary>Takes <paramref name="n"/> values from the budget, before they are allocated. A state whose layout asks for more than
    /// its body can carry is corrupt (or hostile), and is refused before the memory is taken.</summary>
    void Charge(long n)
    {
        if ((_valueBudget -= n) < 0) throw new InvalidDataException("Save state is corrupt: it holds more values than its size allows");
    }

    /// <summary>Parses a version 2 body (layout table, then the data).</summary>
    public static StateDocument Read(byte[] body) => Read(body, typeof(Nes));

    /// <summary>Parses a named body (layout table, then the data) whose root is a <paramref name="rootType"/>.</summary>
    public static StateDocument Read(byte[] body, Type rootType)
    {
        try
        {
            var r = new BinaryReader(new MemoryStream(body, false));
            var types = new StateLayout[r.ReadUInt16()];
            for (int i = 0; i < types.Length; i++) types[i] = StateLayout.Read(r);
            var d = new StateDocument(r, rootType, types.ToDictionary(t => t.Name), types);
            d.ReadRoot(null);
            return d;
        }
        catch (Exception e) when (e is IOException or KeyNotFoundException or ArgumentException or IndexOutOfRangeException or FormatException) { throw Corrupt(); } // IOException: a string length that is negative (BinaryReader), or the end of the data
    }

    /// <summary>Parses a version 1 body: tries the layouts of the builds that wrote that format until the hash matches.</summary>
    public static StateDocument ReadV1(byte[] body, uint signature, Nes live) => ReadUnnamed(body, signature, live, StateLayout.Version1Builds);

    /// <summary>Parses a body without a layout (the raw flavour, <see cref="StateSnapshot.Save"/>) written by one of the builds in
    /// <paramref name="builds"/>: tries their layouts until the hash matches <paramref name="signature"/>, the layout signature
    /// the file carries. <paramref name="live"/> is the running console, whose objects tell which class each one is.</summary>
    public static StateDocument ReadUnnamed(byte[] body, uint signature, object live, Dictionary<string, StateLayout>[] builds) =>
        ReadUnnamed(body, signature, live, builds, exact: true);

    /// <summary>As above; with <paramref name="exact"/> false the body may go on past the state (a console's own sections),
    /// and <see cref="Used"/> says where the state ended.</summary>
    public static StateDocument ReadUnnamed(byte[] body, uint signature, object live, Dictionary<string, StateLayout>[] builds, bool exact)
    {
        foreach (var layouts in builds)
            try
            {
                var d = new StateDocument(new BinaryReader(new MemoryStream(body, false)), live.GetType(), layouts, null);
                d.ReadRoot(live, exact);
                if (d._sig == signature) return d;
            }
            catch (Exception e) when (e is IOException or InvalidDataException or KeyNotFoundException or ArgumentException or IndexOutOfRangeException or FormatException) { }
        throw new InvalidDataException("This save state was made by an incompatible emulator build");
    }

    /// <summary>The bytes of the body the state took.</summary>
    public int Used { get; private set; }

    /// <summary>The state holds an object of the class <paramref name="typeName"/> (full name, as the build that wrote it named it).</summary>
    public bool Holds(string typeName) => _used.Any(l => l.Name == typeName);

    void ReadRoot(object? live, bool exact = true)
    {
        if (!_layouts.TryGetValue(_rootType.FullName!, out var l)) throw new InvalidDataException("This save state is not for this system");
        _root = ReadFields(l, live, register: true);
        Used = (int)_r.BaseStream.Position;
        if (exact && _r.BaseStream.Position != _r.BaseStream.Length) throw Corrupt();
    }

    void Mix(string s) { foreach (char c in s) _sig = (_sig ^ c) * 16777619; _sig = (_sig ^ 0xFF) * 16777619; }

    // live: version 1 only - that format does not say which class an object is, so the running game's objects tell
    // register: give it the next object number - before its fields are read, they can refer back to it
    Obj ReadFields(StateLayout l, object? live, bool register = false)
    {
        _used.Add(l);
        if (_types == null) Mix(l.Name);
        var values = new object?[l.Fields.Length];
        var o = new Obj(l, values);
        if (register) _objects.Add(o);
        for (int i = 0; i < values.Length; i++)
        {
            Charge(1);
            var f = l.Fields[i];
            object? lv = null;
            if (_types == null)
            {
                Mix(f.Name);
                if (live != null && f.Kind[0] is 'c' or 'a')
                    lv = Array.Find(StateSerializer.FieldsOf(live!.GetType()), x => x.Name == f.Name && x.DeclaringType!.FullName == f.Declaring)?.GetValue(live);
            }
            values[i] = ReadValue(f.Kind, lv);
        }
        return o;
    }

    object? ReadValue(string kind, object? live)
    {
        switch (kind[0])
        {
            case 'p': return ReadPrim((TypeCode)int.Parse(kind.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture));
            case 's':
            {
                // a struct with no fields reads no bytes, so an array of them would have no size limit but the allocation
                var sl = _layouts[kind[1..]];
                if (sl.Fields.Length == 0) throw Corrupt();
                return ReadFields(sl, null);
            }
            case 'c' or 'a': break;
            default: throw Corrupt();
        }
        switch (_r.ReadByte())
        {
            case StateSerializer.TagNull: return null;
            case StateSerializer.TagExcluded: return Keep;
            case StateSerializer.TagSeen: return _types == null ? Keep : _objects[_r.ReadInt32()];
            case StateSerializer.TagNew: break;
            default: throw Corrupt();
        }
        if (kind[0] == 'c')
            return ReadFields(_types != null ? _types[_r.ReadUInt16()] : V1Layout(live?.GetType(), kind[1..]), live, register: true);
        string elem = kind[1..];
        int len = _r.ReadInt32();
        long left = _r.BaseStream.Length - _r.BaseStream.Position;
        if (len < 0 || len > left) throw Corrupt(); // every element takes at least one byte
        var a = new Arr(elem, len);
        _objects.Add(a);
        // enum arrays have the same bytes as arrays of their number type
        if (elem[0] == 'p')
        {
            long bytes = (long)len * SizeOf((TypeCode)int.Parse(elem.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture));
            if (bytes > left) throw Corrupt(); // checked before ReadBytes allocates: an Int64 array takes 8 bytes an element
            a.Raw = _r.ReadBytes((int)bytes);
            if (a.Raw.Length != bytes) throw Corrupt();
        }
        else
        {
            Charge(len); // before the item array is allocated: 8 bytes an item, and each item may be an object
            a.Items = new object?[len];
            var la = live as Array;
            for (int i = 0; i < len; i++) a.Items[i] = ReadValue(elem, la != null && i < la.Length ? la.GetValue(i) : null);
        }
        return a;
    }

    StateLayout V1Layout(Type? live, string declared)
    {
        foreach (var n in live == null ? [declared] : NamesOf(live))
            if (_layouts.TryGetValue(n, out var l)) return l;
        throw Corrupt();
    }

    static IEnumerable<string> NamesOf(Type t) => t.GetCustomAttributes<FormerNameAttribute>(false).Select(a => a.Name).Prepend(t.FullName!);

    static int SizeOf(TypeCode t) => t switch
    {
        TypeCode.Boolean or TypeCode.Byte or TypeCode.SByte => 1,
        TypeCode.Char or TypeCode.Int16 or TypeCode.UInt16 => 2,
        TypeCode.Int32 or TypeCode.UInt32 or TypeCode.Single => 4,
        TypeCode.Int64 or TypeCode.UInt64 or TypeCode.Double => 8,
        _ => throw Corrupt(),
    };

    object ReadPrim(TypeCode t) => t switch
    {
        TypeCode.Boolean => (object)_r.ReadBoolean(),
        TypeCode.Byte => _r.ReadByte(),
        TypeCode.SByte => _r.ReadSByte(),
        TypeCode.Char => (char)_r.ReadUInt16(),
        TypeCode.Int16 => _r.ReadInt16(),
        TypeCode.UInt16 => _r.ReadUInt16(),
        TypeCode.Int32 => _r.ReadInt32(),
        TypeCode.UInt32 => _r.ReadUInt32(),
        TypeCode.Int64 => _r.ReadInt64(),
        TypeCode.UInt64 => _r.ReadUInt64(),
        TypeCode.Single => _r.ReadSingle(),
        TypeCode.Double => _r.ReadDouble(),
        _ => throw Corrupt(),
    };

    // ------------------------------------------------------------------------------------------------ into the live objects

    /// <summary>
    /// Copies the state into <paramref name="nes"/>. May throw half way (an object changed its class); the caller restores.
    /// </summary>
    public void Apply(Nes nes) => Apply(nes, nes.PowerOn);

    /// <summary>
    /// Copies the state into <paramref name="root"/>, a console of the class the state was read for. <paramref name="powerOn"/>
    /// is called first when this build has fields the state lacks, so they get power-on values. May throw half way; the caller
    /// restores.
    /// </summary>
    public void Apply(object root, Action powerOn)
    {
        var live = _used.Select(l => (Old: l, Now: FindType(l.Name) is { } t ? StateLayout.Of(t) : null, Type: FindType(l.Name))).ToList();
        _sameLayout = live.All(x => x.Now != null && x.Now.SameAs(x.Old));
        // fields the state knows nothing about get their power-on values, not whatever the running game left in them
        if (!_sameLayout && live.Any(x => x.Type != null && StateSerializer.FieldsOf(x.Type).Any(f => x.Old.Find(f) < 0))) powerOn();
        _applyRoot = root;
        ApplyFields(_root, root);
    }

    static readonly ConcurrentDictionary<Assembly, Dictionary<string, Type>> Renamed = new();
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Save states walk NesCore's own types by reflection; the Android app roots the whole NesCore assembly (TrimmerRootAssembly) and is not AOT-compiled, so every field, type and array type exists at run time")]
    static Dictionary<string, Type> RenamedTypes(Assembly a) =>
        a.GetTypes().SelectMany(t => t.GetCustomAttributes<FormerNameAttribute>(false).Select(x => (x.Name, t))).ToDictionary(x => x.Name, x => x.t);
    /// <summary>A class of the state by its full name, in NesCore or in the root's assembly (another core's), renames included.</summary>
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Save states walk NesCore's own types by reflection; the Android app roots the whole NesCore assembly (TrimmerRootAssembly) and is not AOT-compiled, so every field, type and array type exists at run time")]
    Type? FindType(string name)
    {
        var core = typeof(StateDocument).Assembly;
        var own = _rootType.Assembly;
        return core.GetType(name) ?? own.GetType(name)
            ?? Renamed.GetOrAdd(core, RenamedTypes).GetValueOrDefault(name) ?? Renamed.GetOrAdd(own, RenamedTypes).GetValueOrDefault(name);
    }

    void ApplyFields(Obj src, object target)
    {
        var type = target.GetType();
        if (!NamesOf(type).Contains(src.Layout.Name))
            throw new InvalidDataException($"This save state does not fit this version of the emulator ({src.Layout.Name} is now {type.FullName})");
        var fields = StateSerializer.FieldsOf(type);
        bool same = src.Layout.SameAs(StateLayout.Of(type));
        for (int k = 0; k < fields.Length; k++)
        {
            var f = fields[k];
            int i = same ? k : src.Layout.Find(f);
            if (i < 0) continue;
            var cur = f.GetValue(target);
            var nv = Convert(src.Layout.Fields[i].Kind, src.Values[i], f.FieldType, cur, f.IsDefined(typeof(StateNullableAttribute), false),
                f.IsDefined(typeof(StateSizedAttribute), false));
            // readonly arrays and parts are made by the constructor and never null: a state that says otherwise is damaged
            // (or hostile) and would only fail later, in the middle of a frame
            if (nv == null && cur != null && f.IsInitOnly) throw new InvalidDataException($"Save state is corrupt ({type.Name}.{f.Name} is missing)");
            if (nv == null && cur != null && !f.FieldType.IsValueType)
            {
                // a class or array the console has: the state may empty it only where the field may be null (see StateNullableAttribute)
                if (!f.IsDefined(typeof(StateNullableAttribute), false))
                    throw new InvalidDataException($"Save state is corrupt: {type.Name}.{f.Name} is empty in the state, but the console always has it");
                StateSerializer.KeepForUndo(_applyRoot!, target, f, cur);
            }
            if (!ReferenceEquals(nv, cur) || f.FieldType.IsValueType) f.SetValue(target, nv); // a struct is changed in its box
        }
    }

    object? Convert(string kind, object? v, Type t, object? cur, bool nullableItems = false, bool sized = false)
    {
        if (ReferenceEquals(v, Keep)) return cur;
        bool prim = t.IsPrimitive || t.IsEnum;
        // number <-> number, struct -> struct, array -> array, class -> class; a field that became something else keeps its value
        if (prim != (kind[0] == 'p') || t.IsArray != (kind[0] == 'a') || (t.IsValueType && !prim) != (kind[0] == 's')) return cur;
        if (prim) return ToPrim(v!, t);
        if (v == null) return null;
        if (v is Arr a) return ApplyArray(a, t, (Array?)cur, nullableItems, sized);
        var o = (Obj)v;
        if (t.IsValueType) { ApplyFields(o, cur!); return cur; }
        if (cur == null) throw new InvalidDataException($"This save state does not fit the loaded game ({o.Layout.Name} is not in use)");
        if (!o.Applied) { o.Applied = true; ApplyFields(o, cur); }
        return cur;
    }

    static object ToPrim(object v, Type t)
    {
        if (t.IsEnum) return Enum.ToObject(t, ToPrim(v, Enum.GetUnderlyingType(t)));
        if (v.GetType() == t) return v;
        var to = Type.GetTypeCode(t);
        if (v is bool b) v = b ? 1 : 0;
        if (v is char c) v = (int)c;
        if (to == TypeCode.Boolean) return System.Convert.ToDouble(v, CultureInfo.InvariantCulture) != 0;
        if (v is float or double)
        {
            double d = System.Convert.ToDouble(v, CultureInfo.InvariantCulture);
            if (to == TypeCode.Single) return (float)d;
            if (to == TypeCode.Double) return d;
            v = (long)d;
        }
        long n = v is ulong u ? unchecked((long)u) : System.Convert.ToInt64(v, CultureInfo.InvariantCulture);
        unchecked
        {
            return to switch
            {
                TypeCode.Byte => (object)(byte)n, TypeCode.SByte => (sbyte)n, TypeCode.Char => (char)n, TypeCode.Int16 => (short)n, TypeCode.UInt16 => (ushort)n,
                TypeCode.Int32 => (int)n, TypeCode.UInt32 => (uint)n, TypeCode.Int64 => n, TypeCode.UInt64 => (ulong)n,
                TypeCode.Single => v is ulong x ? (float)x : (float)n, TypeCode.Double => v is ulong y ? (double)y : (double)n,
                _ => throw new InvalidDataException("Save state: unsupported number type " + t),
            };
        }
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Save states walk NesCore's own types by reflection; the Android app roots the whole NesCore assembly (TrimmerRootAssembly) and is not AOT-compiled, so every field, type and array type exists at run time")]
    Array? ApplyArray(Arr a, Type t, Array? cur, bool nullableItems, bool sized)
    {
        if (a.Applied) return cur;
        a.Applied = true;
        var et = t.GetElementType()!;
        // same build, or a [StateSized] field: the state's size. Another build: this build's size (its code relies on it), with
        // what fits.
        if (cur == null || ((_sameLayout || sized) && cur.Length != a.Length)) cur = Array.CreateInstance(et, a.Length);
        int n = Math.Min(cur.Length, a.Length);
        if (a.Raw != null)
        {
            var st = (TypeCode)int.Parse(a.Elem.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture);
            if (et.IsPrimitive && Type.GetTypeCode(et) == st) { Buffer.BlockCopy(a.Raw, 0, cur, 0, n * SizeOf(st)); return cur; }
            if (!et.IsPrimitive && !et.IsEnum) return cur;
            using var r = new BinaryReader(new MemoryStream(a.Raw, false));
            var d = new StateDocument(r, _rootType, _layouts, null);
            for (int i = 0; i < n; i++) cur.SetValue(ToPrim(d.ReadPrim(st), et), i);
            return cur;
        }
        for (int i = 0; i < n; i++)
        {
            var old = cur.GetValue(i);
            var nv = Convert(a.Elem, a.Items![i], et, old, sized: sized);
            // an item the console has is not emptied by a state unless its array field is [StateNullable] and the items are arrays (see StateSerializer's array
            // reader); the named load's undo is a whole raw restore, which gives the item back
            if (nv == null && old != null && !et.IsValueType && (!nullableItems || !et.IsArray)) throw new InvalidDataException("Save state is corrupt: an item of an array is empty in the state, but the console has it");
            cur.SetValue(nv, i);
        }
        return cur;
    }
}
