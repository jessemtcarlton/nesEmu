using System.Reflection;
using System.Runtime.Loader;

// statelayouts <dir> [--core <name>] [--state <rom> <stem>] : the save-state layouts of the NesCore.dll and <name>.dll (default
//                                SnesCore) in <dir> (an earlier build's, built by scripts/snes-state-layouts.sh or
//                                scripts/state-layouts.sh), as "T <type>" then "declaring|name|kind" lines, the format of
//                                src/<name>/Resources/state-layouts.txt.gz. With --state (Super NES only), that build also runs
//                                <rom> for 600 frames and writes its state (<stem>.ss), its StateHash then (<stem>.loaded.txt)
//                                and 60 frames later (<stem>.txt): a statecompat fixture of that build.
static class SnesStateLayouts
{
    public static int Run(string[] a)
    {
        if (a.Length < 2) { Console.Error.WriteLine("usage: statelayouts <dir with NesCore.dll and the core's dll> [--core <name>] [--state <rom> <stem>]"); return 2; }
        string dir = Path.GetFullPath(a[1]);
        // the earlier build's assemblies in a context of their own: this process has its own NesCore loaded already
        var alc = new EarlierContext(dir);
        int ci = Array.IndexOf(a, "--core");
        string core = ci > 0 && ci + 1 < a.Length ? a[ci + 1] : "SnesCore";
        var nes = alc.LoadFromAssemblyPath(Path.Combine(dir, "NesCore.dll"));
        var own = alc.LoadFromAssemblyPath(Path.Combine(dir, core + ".dll"));
        int si = Array.IndexOf(a, "--state");
        if (si > 0 && si + 2 < a.Length) return State(own, a[si + 1], a[si + 2]);
        Dump(nes, own, alc);
        return 0;
    }

    /// <summary>Every type of the core's assembly the walk can meet, and the types of other assemblies (NesCore, a shared CPU
    /// core) their fields refer to, through that build's own StateLayout.Of (the field order its raw walker used), sorted by type
    /// name.</summary>
    static void Dump(Assembly nes, Assembly snes, AssemblyLoadContext alc)
    {
        var layoutType = nes.GetType("NesCore.StateLayout", true)!;
        var of = layoutType.GetMethod("Of", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
        var done = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        var todo = new Queue<Type>();
        Type[] all;
        try { all = snes.GetTypes(); } catch (ReflectionTypeLoadException e) { all = e.Types.Where(t => t != null).ToArray()!; }
        foreach (var t in all) if (Wanted(t)) todo.Enqueue(t);
        while (todo.Count > 0)
        {
            var t = todo.Dequeue();
            if (done.ContainsKey(t.FullName!)) continue;
            object l;
            try { l = of.Invoke(null, [t])!; }
            catch (TargetInvocationException) { continue; } // a type the walker refuses (it is never saved)
            var name = (string)layoutType.GetField("Name")!.GetValue(l)!;
            var fields = (Array)layoutType.GetField("Fields")!.GetValue(l)!;
            var lines = new List<string>();
            foreach (var f in fields)
            {
                var ft = f!.GetType();
                string decl = (string)ft.GetProperty("Declaring")!.GetValue(f)!, fn = (string)ft.GetProperty("Name")!.GetValue(f)!,
                    kind = (string)ft.GetProperty("Kind")!.GetValue(f)!;
                lines.Add($"{decl}|{fn}|{kind}");
                string k = kind.TrimStart('a');
                if (k[0] is 'c' or 's' && Find(alc, nes, snes, k[1..]) is { } rt && Wanted(rt)) todo.Enqueue(rt);
            }
            done[name] = lines;
        }
        foreach (var (n, ls) in done)
        {
            Console.WriteLine("T " + n);
            foreach (var x in ls) Console.WriteLine(x);
        }
    }

    /// <summary>A type by its full name in NesCore, the core, or another assembly of that build the walk has loaded.</summary>
    static Type? Find(AssemblyLoadContext alc, Assembly nes, Assembly core, string name) =>
        nes.GetType(name) ?? core.GetType(name) ?? alc.Assemblies.Select(x => x.GetType(name)).FirstOrDefault(t => t != null);

    static bool Wanted(Type t) => !t.FullName!.Contains('<', StringComparison.Ordinal) && !t.IsGenericTypeDefinition && !t.IsInterface
        && !t.IsEnum && !(t.IsAbstract && t.IsSealed) && (t.IsClass || (t.IsValueType && !t.IsPrimitive));

    /// <summary>Runs <paramref name="rom"/> on that build's console through reflection (its public Load, RunFrame, SaveState and
    /// StateHash) and writes the fixture files.</summary>
    static int State(Assembly snes, string rom, string stem)
    {
        var type = snes.GetType("SnesCore.Snes", true)!;
        object s = Activator.CreateInstance(type)!;
        void Call(string name, params object[] args) => type.GetMethod(name, args.Select(x => x.GetType()).ToArray())!.Invoke(s, args);
        uint Hash() => (uint)type.GetMethod("StateHash", Type.EmptyTypes)!.Invoke(s, null)!;
        Call("Load", File.ReadAllBytes(rom));
        for (int i = 0; i < 600; i++) Call("RunFrame");
        File.WriteAllBytes(stem + ".ss", (byte[])type.GetMethod("SaveState", Type.EmptyTypes)!.Invoke(s, null)!);
        File.WriteAllText(stem + ".loaded.txt", $"0x{Hash():X8}\n");
        for (int i = 0; i < 60; i++) Call("RunFrame");
        File.WriteAllText(stem + ".txt", $"0x{Hash():X8}\n");
        return 0;
    }
}

/// <summary>An earlier build's assemblies (those in its folder: NesCore, the cores, the shared CPU cores) in a context of their own,
/// so they never bind to this process's copies of the same names; the framework's come from the default context.</summary>
sealed class EarlierContext(string dir) : AssemblyLoadContext("earlier build " + dir, isCollectible: true)
{
    protected override Assembly? Load(AssemblyName name)
    {
        string p = Path.Combine(dir, name.Name + ".dll");
        return File.Exists(p) ? LoadFromAssemblyPath(p) : null;
    }
}
