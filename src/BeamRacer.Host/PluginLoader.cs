using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Security.Cryptography;
using BeamRacer.Sdk;
using NesCore.Systems;

namespace NesEmu;

/// <summary>What the loader found out about one DLL (Help &gt; Plugins lists these).</summary>
public sealed class PluginRecord
{
    public required string Path { get; init; }
    /// <summary>SHA-256 of the file's bytes, hex (what the user approved).</summary>
    public string Sha256 { get; init; } = "";
    /// <summary>From the assembly's metadata, before anything ran: product, company, version.</summary>
    public string Name { get; set; } = "";
    public string Author { get; set; } = "";
    public string Version { get; set; } = "";
    /// <summary>The SDK version the plugin was built against (its reference to BeamRacer.Sdk).</summary>
    public Version? SdkVersion { get; init; }
    public PluginState State { get; set; }
    /// <summary>Why it is not loaded, or "" when it is.</summary>
    public string Reason { get; set; } = "";
    /// <summary>The platforms it registered.</summary>
    public List<PlatformEntry> Platforms { get; } = [];
    /// <summary>What the plugin says about itself once loaded.</summary>
    public PluginInfo? Info { get; set; }
}

/// <summary>The state of a plugin DLL.</summary>
public enum PluginState { Loaded, Disabled, NotApproved, Incompatible, Failed }

/// <summary>
/// Finds, checks and loads platform plugins (docs/PLUGINS.md): DLLs in the app's folder and in its plugins\ folder (and one
/// folder level below it) that carry <see cref="BeamRacerPluginAttribute"/> in their metadata. Nothing of a DLL runs before it
/// passed every check: the metadata is read with a PE reader, the SDK version it was built against is compared with the app's,
/// the user's decision for this file and these bytes is looked up (or asked for), and only then is it loaded, from the bytes that
/// were hashed, into an <see cref="AssemblyLoadContext"/> of its own that shares only BeamRacer.Sdk with the app. A plugin that
/// throws while starting is recorded as failed and the app carries on. No WinForms here: NesTest runs it headless.
/// </summary>
public static class PluginLoader
{
    /// <summary>Every DLL looked at in the last <see cref="LoadAll"/>, plugin or failed (not the app's own assemblies).</summary>
    public static IReadOnlyList<PluginRecord> Records => _records;
    static List<PluginRecord> _records = [];

    /// <summary>The folders searched: the app's own folder and its plugins\ folder (the recommended place: one folder per plugin
    /// with its dependencies, plugins\Name\Name.dll).</summary>
    public static IEnumerable<string> SearchFolders(string appFolder)
    {
        yield return appFolder;
        string plugins = System.IO.Path.Combine(appFolder, "plugins");
        if (!Directory.Exists(plugins)) yield break;
        yield return plugins;
        string[] subs;
        try { subs = Directory.GetDirectories(plugins); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var d in subs) yield return d;
    }

    /// <summary>The assembly names of the plugins built into the app (registered by <see cref="RegisterBuiltIn"/>): their DLLs
    /// beside the exe are part of the app, not plugins to ask about.</summary>
    static readonly HashSet<string> BuiltInNames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Registers the platforms compiled into the app (the [assembly: AssemblyMetadata("BeamRacerPlugin", name)] of the
    /// exe: the Atari consoles). Returns the log lines.</summary>
    public static List<string> RegisterBuiltIn(System.Reflection.Assembly app, string dataFolder)
    {
        ArgumentNullException.ThrowIfNull(app);
        foreach (var m in app.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false).Cast<System.Reflection.AssemblyMetadataAttribute>())
            if (m.Key == NesCore.Systems.Platforms.BuiltInPluginKey && !string.IsNullOrEmpty(m.Value)) BuiltInNames.Add(m.Value);
        return NesCore.Systems.Platforms.RegisterBuiltInPlugins(app, info => new Host(info, dataFolder, info.Name));
    }

    /// <summary>The plugin DLLs of the search folders (by metadata), each read once; the app's own built-in plugin DLLs beside
    /// the exe are left out.</summary>
    public static List<PluginRecord> Discover(string appFolder)
    {
        var found = new List<PluginRecord>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in SearchFolders(appFolder))
        {
            string[] files;
            try { files = Directory.GetFiles(dir, "*.dll"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            bool exeFolder = string.Equals(System.IO.Path.GetFullPath(dir).TrimEnd('\\'), System.IO.Path.GetFullPath(appFolder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            foreach (var f in files)
            {
                if (exeFolder && BuiltInNames.Contains(System.IO.Path.GetFileNameWithoutExtension(f))) continue;
                if (seen.Add(System.IO.Path.GetFullPath(f)) && Inspect(f) is { } rec) found.Add(rec);
            }
        }
        return found;
    }

    /// <summary>Reads a DLL's metadata without loading it: null when it is not a .NET assembly carrying
    /// <see cref="BeamRacerPluginAttribute"/>.</summary>
    public static PluginRecord? Inspect(string path)
    {
        byte[] bytes;
        try { bytes = File.ReadAllBytes(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        return Inspect(path, bytes);
    }

    static PluginRecord? Inspect(string path, byte[] bytes)
    {
        try
        {
            using var pe = new PEReader(new MemoryStream(bytes, false));
            if (!pe.HasMetadata) return null;
            var md = pe.GetMetadataReader();
            if (!md.IsAssembly) return null;
            bool isPlugin = false;
            string product = "", company = "", version = "", title = "";
            foreach (var h in md.GetAssemblyDefinition().GetCustomAttributes())
            {
                var ca = md.GetCustomAttribute(h);
                string type = AttributeTypeName(md, ca);
                if (type == "BeamRacer.Sdk.BeamRacerPluginAttribute") isPlugin = true;
                else if (type == "System.Reflection.AssemblyProductAttribute") product = StringArg(md, ca);
                else if (type == "System.Reflection.AssemblyCompanyAttribute") company = StringArg(md, ca);
                else if (type == "System.Reflection.AssemblyInformationalVersionAttribute") version = StringArg(md, ca);
                else if (type == "System.Reflection.AssemblyTitleAttribute") title = StringArg(md, ca);
            }
            if (!isPlugin) return null;
            Version? sdk = null;
            foreach (var rh in md.AssemblyReferences)
            {
                var r = md.GetAssemblyReference(rh);
                if (md.GetString(r.Name) == "BeamRacer.Sdk") sdk = r.Version;
            }
            var def = md.GetAssemblyDefinition();
            int plus = version.IndexOf('+', StringComparison.Ordinal); // drop the source revision the SDK appends
            return new PluginRecord
            {
                Path = System.IO.Path.GetFullPath(path),
                Sha256 = Convert.ToHexString(SHA256.HashData(bytes)),
                Name = product.Length > 0 ? product : title.Length > 0 ? title : md.GetString(def.Name),
                Author = company,
                Version = plus > 0 ? version[..plus] : version.Length > 0 ? version : def.Version.ToString(),
                SdkVersion = sdk,
            };
        }
        catch (Exception e) when (e is BadImageFormatException or InvalidOperationException or ArgumentException) { return null; } // not an assembly
    }

    static string AttributeTypeName(MetadataReader md, CustomAttribute ca)
    {
        EntityHandle type = ca.Constructor.Kind switch
        {
            HandleKind.MemberReference => md.GetMemberReference((MemberReferenceHandle)ca.Constructor).Parent,
            HandleKind.MethodDefinition => md.GetMethodDefinition((MethodDefinitionHandle)ca.Constructor).GetDeclaringType(),
            _ => default,
        };
        return type.Kind switch
        {
            HandleKind.TypeReference => md.GetString(md.GetTypeReference((TypeReferenceHandle)type).Namespace) + "." + md.GetString(md.GetTypeReference((TypeReferenceHandle)type).Name),
            HandleKind.TypeDefinition => md.GetString(md.GetTypeDefinition((TypeDefinitionHandle)type).Namespace) + "." + md.GetString(md.GetTypeDefinition((TypeDefinitionHandle)type).Name),
            _ => "",
        };
    }

    /// <summary>The single string argument of an attribute (prolog 0001, then a SerString).</summary>
    static string StringArg(MetadataReader md, CustomAttribute ca)
    {
        var b = md.GetBlobReader(ca.Value);
        if (b.Length < 3 || b.ReadUInt16() != 1) return "";
        string? s = b.ReadSerializedString();
        return s == null ? "" : s.Length > 100 ? s[..100] : s;
    }

    /// <summary>The user's decisions about plugin files (stored in settings.json).</summary>
    public interface ITrustStore
    {
        /// <summary>The file is switched off in Help &gt; Plugins.</summary>
        bool IsDisabled(string path);
        /// <summary>The user allowed these bytes at this path: true; refused them: false; never asked: null.</summary>
        bool? Decision(string path, string sha256);
        void Remember(string path, string sha256, bool allowed);
    }

    /// <summary>
    /// Discovers and loads every plugin. <paramref name="ask"/> is called for a plugin the user has not decided on (a new file, or
    /// one whose bytes changed): true loads it and remembers that, false skips it and remembers that, null skips it this time only.
    /// Returns the records (also in <see cref="Records"/>).
    /// </summary>
    public static IReadOnlyList<PluginRecord> LoadAll(string appFolder, ITrustStore trust, Func<PluginRecord, bool?> ask, string dataFolder)
    {
        ArgumentNullException.ThrowIfNull(trust);
        ArgumentNullException.ThrowIfNull(ask);
        var records = Discover(appFolder);
        foreach (var rec in records)
        {
            if (trust.IsDisabled(rec.Path)) { rec.State = PluginState.Disabled; rec.Reason = "switched off in Help > Plugins"; continue; }
            if (rec.SdkVersion == null) { rec.State = PluginState.Incompatible; rec.Reason = "it does not reference BeamRacer.Sdk"; continue; }
            if (BeamRacer.Sdk.SdkVersion.WhyIncompatible(rec.SdkVersion) is { } why) { rec.State = PluginState.Incompatible; rec.Reason = "Not loaded: " + why + "."; continue; }
            bool? ok = trust.Decision(rec.Path, rec.Sha256);
            if (ok == null)
            {
                ok = ask(rec);
                if (ok is { } decided) trust.Remember(rec.Path, rec.Sha256, decided);
            }
            if (ok != true) { rec.State = PluginState.NotApproved; rec.Reason = ok == false ? "you chose not to load it (Help > Plugins to allow it)" : "not allowed yet"; continue; }
            Load(rec, dataFolder);
        }
        _records = records;
        return records;
    }

    /// <summary>Loads one approved plugin: the bytes that were hashed, re-read and compared (a file changed since the check is not
    /// loaded), into its own load context; creates it, initialises it and registers its platforms.</summary>
    public static void Load(PluginRecord rec, string dataFolder)
    {
        ArgumentNullException.ThrowIfNull(rec);
        try
        {
            var bytes = File.ReadAllBytes(rec.Path);
            if (Convert.ToHexString(SHA256.HashData(bytes)) != rec.Sha256) { Fail(rec, "the file changed while BeamRacer was starting"); return; }
            var alc = new PluginLoadContext(rec.Path);
            var asm = alc.LoadFromStream(new MemoryStream(bytes, false));
            var plugin = NesCore.Systems.Platforms.CreatePlugin(asm);
            var info = plugin.Info ?? throw new InvalidOperationException("the plugin has no Info");
            rec.Info = info;
            rec.Name = string.IsNullOrWhiteSpace(info.Name) ? rec.Name : info.Name;
            rec.Version = string.IsNullOrWhiteSpace(info.Version) ? rec.Version : info.Version;
            rec.Author = string.IsNullOrWhiteSpace(info.Author) ? rec.Author : info.Author;
            var platforms = plugin.Initialize(new Host(info, dataFolder, System.IO.Path.GetFileNameWithoutExtension(rec.Path)));
            if (platforms == null || platforms.Count == 0) { Fail(rec, "it provides no platform"); return; }
            var errors = new List<string>();
            foreach (var p in platforms)
            {
                try { rec.Platforms.Add(NesCore.Systems.Platforms.Register(p, info, rec.Path)); }
                catch (ArgumentException e) { errors.Add(e.Message); }
            }
            if (rec.Platforms.Count == 0) { Fail(rec, string.Join("; ", errors)); return; }
            rec.State = PluginState.Loaded;
            rec.Reason = errors.Count == 0 ? "" : "some platforms refused: " + string.Join("; ", errors);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // anything a broken plugin throws while it starts (a missing dependency, a type load error, its own exception)
            Fail(rec, (e is TargetInvocationException { InnerException: { } inner } ? inner : e).Message);
        }
    }

    static void Fail(PluginRecord rec, string why) { rec.State = PluginState.Failed; rec.Reason = "Failed: " + why; }

    /// <summary>A plugin's own load context: BeamRacer.Sdk always resolves to the app's copy (one contract, one set of types);
    /// anything else the plugin brings is loaded from its folder; the framework comes from the app.</summary>
    sealed class PluginLoadContext(string path) : AssemblyLoadContext("Plugin " + System.IO.Path.GetFileName(path))
    {
        readonly string _folder = System.IO.Path.GetDirectoryName(path) ?? ".";

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name == "BeamRacer.Sdk") return typeof(IPlugin).Assembly;
            // the plugin's own dependencies, next to it (no .deps.json needed); everything else falls back to the app's context
            string candidate = System.IO.Path.Combine(_folder, assemblyName.Name + ".dll");
            if (assemblyName.Name is { Length: > 0 } && File.Exists(candidate) && !IsFramework(assemblyName.Name)) return LoadFromAssemblyPath(candidate);
            return null;
        }

        static bool IsFramework(string name) => name.StartsWith("System.", StringComparison.Ordinal) || name.StartsWith("Microsoft.", StringComparison.Ordinal)
            || name is "System" or "mscorlib" or "netstandard";
    }

    /// <summary>What the app offers a plugin.</summary>
    sealed class Host(PluginInfo info, string dataRoot, string fileName) : IPluginHost
    {
        public string HostName => "BeamRacer (Windows)";
        public Version SdkVersion => BeamRacer.Sdk.SdkVersion.Current;
        public string Language => System.Globalization.CultureInfo.CurrentUICulture.Name;

        public string DataFolder
        {
            get
            {
                string safe = string.Concat(fileName.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_'));
                string dir = System.IO.Path.Combine(dataRoot, "plugins", safe);
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public void Log(string message) => System.Diagnostics.Debug.WriteLine($"[{info.Name}] {message}");
    }
}
