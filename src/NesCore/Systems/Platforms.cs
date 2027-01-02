using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text;
using BeamRacer.Sdk;

namespace NesCore.Systems;

/// <summary>
/// The platform registry: the built-in systems and the platforms of plugins (docs/PLUGINS.md), side by side. A plugin platform
/// gets a <see cref="ConsoleSystem"/> value from <see cref="FirstPluginValue"/> up when it is registered, so every service that
/// takes a <see cref="ConsoleSystem"/> works with it; that value lives only as long as the process, and everything that outlives
/// it (states, movies, netplay, the scan cache, settings) names a plugin platform by its <see cref="PlatformEntry.Id"/>
/// (<see cref="WriteSystem"/> / <see cref="ReadSystem"/>).
/// <para>The registry is additive: the built-in systems keep their own code paths, and the shared seams ask the registry only for
/// values they do not know (a <c>switch</c>'s default). Registration happens at start-up, before any game is opened; readers
/// see an immutable array and need no lock.</para>
/// </summary>
public static class Platforms
{
    /// <summary>The first and last <see cref="ConsoleSystem"/> values given to plugin platforms.</summary>
    public const byte FirstPluginValue = 128, LastPluginValue = 250;
    /// <summary>The system byte that stands for "a plugin platform, its id follows" in files and netplay messages.</summary>
    public const byte WireExternal = 254;
    /// <summary>Largest <see cref="PlatformInfo.ProbeBytes"/>.</summary>
    public const int MaxProbeBytes = 4096;

    static volatile PlatformEntry[] _plugins = [];
    static readonly object _lock = new();

    /// <summary>The platforms registered by plugins, in registration order.</summary>
    public static IReadOnlyList<PlatformEntry> Plugins => _plugins;

    /// <summary>The built-in systems as registry entries (for lists and ids; their code paths do not go through the registry).</summary>
    public static IReadOnlyList<PlatformEntry> BuiltIn => _builtIn;
    static readonly PlatformEntry[] _builtIn = MakeBuiltIn();

    /// <summary>Every platform: built-in, then plugins.</summary>
    public static IEnumerable<PlatformEntry> All => BuiltIn.Concat(_plugins);

    /// <summary>A plugin platform's value.</summary>
    public static bool IsPlugin(ConsoleSystem s) => (byte)s is >= FirstPluginValue and <= LastPluginValue;

    /// <summary>The largest probe of any registered plugin (bytes the library scan reads from a file's start).</summary>
    public static int ProbeBytesNeeded { get; private set; }

    /// <summary>The order of the bits of a standard-controller mask: bit n is the role n + 1 of <see cref="StandardButton"/>.</summary>
    public static int StandardBit(StandardButton role) => role == StandardButton.None ? 0 : 1 << ((int)role - 1);

    static PlatformEntry[] MakeBuiltIn()
    {
        static PlatformEntry B(ConsoleSystem s, string id, params string[] folders) =>
            new(s, id, ConsoleSystems.Name(s), RomFiles.Extensions(s)) { LibraryFolders = folders };
        return
        [
            B(ConsoleSystem.Nes, "nes", "Nintendo - Nintendo Entertainment System", "Nintendo - Family Computer", "Nintendo - Family Computer Disk System"),
            B(ConsoleSystem.GameBoy, "gb", "Nintendo - Game Boy"),
            B(ConsoleSystem.GameBoyColor, "gbc", "Nintendo - Game Boy Color"),
            B(ConsoleSystem.SuperNes, "snes", "Nintendo - Super Nintendo Entertainment System", "Nintendo - Satellaview", "Nintendo - Sufami Turbo"),
            B(ConsoleSystem.GameBoyAdvance, "gba", "Nintendo - Game Boy Advance"),
            B(ConsoleSystem.Sg1000, "sg1000", "Sega - SG-1000"),
            B(ConsoleSystem.MasterSystem, "sms", "Sega - Master System - Mark III"),
            B(ConsoleSystem.GameGear, "gg", "Sega - Game Gear"),
            B(ConsoleSystem.MegaDrive, "md", "Sega - Mega Drive - Genesis"),
            B(ConsoleSystem.Sega32X, "32x", "Sega - 32X"),
            B(ConsoleSystem.SegaCd, "segacd", "Sega - Mega-CD - Sega CD"),
            B(ConsoleSystem.VirtualBoy, "vb", "Nintendo - Virtual Boy"),
            B(ConsoleSystem.PokemonMini, "pokemini", "Nintendo - Pokemon Mini"),
            B(ConsoleSystem.GameAndWatch, "gw", "Nintendo - Game & Watch"),
            B(ConsoleSystem.PcEngine, "pce", "NEC - PC Engine - TurboGrafx-16"),
            B(ConsoleSystem.SuperGrafx, "sgx", "NEC - PC Engine SuperGrafx"),
            B(ConsoleSystem.PcEngineCd, "pcecd", "NEC - PC Engine CD-ROM2", "NEC - PC Engine CD & TurboGrafx CD"),
            B(ConsoleSystem.Vic20, "vic20", "Commodore - VIC-20"),
            B(ConsoleSystem.Commodore64, "c64", "Commodore - 64", "Commodore - 64 (Tapes)", "Commodore - 64 (PP)",
                "Commodore - Commodore 64", "Commodore - Commodore 64 (Tapes)", "Commodore - Commodore 64 (PP)"),
            B(ConsoleSystem.Atari8Bit, "atari8bit", "Atari - 8-bit Family"),
            B(ConsoleSystem.Msx, "msx", "Microsoft - MSX"),
            B(ConsoleSystem.Msx2, "msx2", "Microsoft - MSX2"),
            B(ConsoleSystem.FmTowns, "fmtowns", "Fujitsu - FM Towns"),
            B(ConsoleSystem.PlayStation, "ps1", "Sony - PlayStation"),
            B(ConsoleSystem.Saturn, "saturn", "Sega - Saturn"),
            B(ConsoleSystem.Nintendo64, "n64", "Nintendo - Nintendo 64 (BigEndian)", "Nintendo - Nintendo 64 (ByteSwapped)", "Nintendo - Nintendo 64"),
        ];
    }

    /// <summary>The stable id of a system: a built-in system's short name (also the Lua <c>emu.system()</c> id), a plugin
    /// platform's own id.</summary>
    public static string IdOf(ConsoleSystem s)
    {
        return Find(s) is { } e ? e.Id : "test";
    }

    /// <summary>The entry of a system, or null (a value no built-in or plugin has).</summary>
    public static PlatformEntry? Find(ConsoleSystem s)
    {
        if (IsPlugin(s))
        {
            var p = _plugins;
            int i = (byte)s - FirstPluginValue;
            return i < p.Length ? p[i] : null;
        }
        var b = _builtIn; // null while it is being made (its names and extensions); an array: no enumerator is allocated
        if (b != null) foreach (var e in b) if (e.System == s) return e;
        return null;
    }

    /// <summary>The entry with this id, or null.</summary>
    public static PlatformEntry? Find(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        foreach (var e in _builtIn) if (e.Id == id) return e;
        foreach (var e in _plugins) if (e.Id == id) return e;
        return null;
    }

    /// <summary>The plugin platform a bare file name's extension names, or null.</summary>
    public static ConsoleSystem? SystemOfName(string fileName)
    {
        var p = _plugins;
        if (p.Length == 0 || fileName == null) return null;
        string ext = Path.GetExtension(fileName);
        if (ext.Length == 0) return null;
        foreach (var e in p)
            foreach (var x in e.Extensions)
                if (ext.Equals(x, StringComparison.OrdinalIgnoreCase)) return e.System;
        return null;
    }

    /// <summary>
    /// The plugin platform whose probe claims a file: a content claim (<see cref="ProbeResult.ByContent"/>) wins; a claim by name
    /// only counts when <paramref name="byName"/> (the caller did not find the name's system some other way). A probe that throws
    /// says no. Null when no plugin claims it.
    /// </summary>
    public static ConsoleSystem? Probe(ReadOnlySpan<byte> head, string fileName, long fileSize, bool byName = true)
    {
        var p = _plugins;
        if (p.Length == 0) return null;
        ConsoleSystem? named = null;
        foreach (var e in p)
        {
            var r = ProbeOne(e, head, fileName ?? "", fileSize);
            if (r == ProbeResult.ByContent) return e.System;
            if (r == ProbeResult.ByName && byName) named ??= e.System;
        }
        return named;
    }

    static ProbeResult ProbeOne(PlatformEntry e, ReadOnlySpan<byte> head, string fileName, long fileSize)
    {
        int n = Math.Min(head.Length, e.Info!.ProbeBytes);
        try { return e.Platform!.Probe(head[..n], fileName, fileSize); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return ProbeResult.No; } // a broken probe claims nothing
    }

    /// <summary>The plugin platform a No-Intro / Redump folder name belongs to, or null.</summary>
    public static ConsoleSystem? FolderSystem(string folderName)
    {
        ArgumentNullException.ThrowIfNull(folderName);
        int paren = folderName.IndexOf(" (", StringComparison.Ordinal);
        string? bare = paren > 0 ? folderName[..paren] : null; // "Maker - System (2026-01-01)"
        foreach (var e in _plugins)
            foreach (var f in e.LibraryFolders)
                if (string.Equals(f, folderName, StringComparison.OrdinalIgnoreCase) || (bare != null && string.Equals(f, bare, StringComparison.OrdinalIgnoreCase))) return e.System;
        return null;
    }

    /// <summary>The extensions of every plugin platform (library scan, file dialogs).</summary>
    public static IEnumerable<string> PluginExtensions => _plugins.SelectMany(e => e.Extensions);

    /// <summary>The registered plugin platforms and their versions, for caches that must be redone when they change
    /// ("example.glimmer@1.0.0;..."); "" with none.</summary>
    public static string Signature => string.Join(";", _plugins.Select(e => e.Id + "@" + e.Plugin?.Version));

    /// <summary>Writes a system for a file or a netplay message: one byte, then for a plugin platform (byte <see cref="WireExternal"/>)
    /// its id as a length-prefixed UTF-8 string.</summary>
    public static void WriteSystem(BinaryWriter w, ConsoleSystem s)
    {
        ArgumentNullException.ThrowIfNull(w);
        if (!IsPlugin(s)) { w.Write((byte)s); return; }
        w.Write(WireExternal);
        w.Write(IdOf(s));
    }

    /// <summary>Reads what <see cref="WriteSystem"/> wrote. A plugin platform that is not installed here reads as
    /// <see cref="WireExternal"/> with its id in <paramref name="id"/> (for the message: <see cref="NameOf"/>).</summary>
    public static ConsoleSystem ReadSystem(BinaryReader r, out string? id)
    {
        ArgumentNullException.ThrowIfNull(r);
        byte b = r.ReadByte();
        id = null;
        if (b != WireExternal) return (ConsoleSystem)b;
        id = r.ReadString();
        if (id.Length > 64) throw new InvalidDataException("Platform id too long");
        return Find(id) is { IsBuiltIn: false } e ? e.System : (ConsoleSystem)WireExternal;
    }

    /// <summary>A system's name for messages, including a plugin platform that is not installed ("the platform example.glimmer").</summary>
    public static string NameOf(ConsoleSystem s, string? id = null) =>
        (byte)s == WireExternal ? $"platform \"{id}\" (a plugin that is not installed here)" : ConsoleSystems.Name(s);

    // ------------------------------------------------------------------ registration

    /// <summary>
    /// Registers a plugin's platform after checking its description (id, names, extensions, input layout, ranges). Throws
    /// <see cref="ArgumentException"/> with a message for the user when it is not valid or the id is taken. Not thread-safe with
    /// game loading: call at start-up.
    /// </summary>
    public static PlatformEntry Register(IPlatform platform, PluginInfo? plugin = null, string? source = null)
    {
        ArgumentNullException.ThrowIfNull(platform);
        var info = platform.Info ?? throw new ArgumentException("The platform has no description (Info is null)");
        string id = info.Id ?? "";
        if (!ValidId(id)) throw new ArgumentException($"Platform id \"{id}\" is not valid: 3-64 lower-case letters, digits, '.', '-' or '_', starting with a letter, with at least one '.'");
        if (string.IsNullOrWhiteSpace(info.Name)) throw new ArgumentException($"Platform {id} has no name");
        if (info.ProbeBytes is < 16 or > MaxProbeBytes) throw new ArgumentException($"Platform {id}: ProbeBytes must be 16 to {MaxProbeBytes}");
        if (info.MaxRomBytes is < 1 or > 256 << 20) throw new ArgumentException($"Platform {id}: MaxRomBytes must be 1 byte to 256 MiB");
        if (info.ContentHeaderBytes is < 0 or > 512) throw new ArgumentException($"Platform {id}: ContentHeaderBytes must be 0 to 512");
        if (!(info.NominalFrameRate is > 1 and < 1000)) throw new ArgumentException($"Platform {id}: NominalFrameRate must be 1 to 1000");
        if (info.Extensions == null || info.Extensions.Count == 0) throw new ArgumentException($"Platform {id} has no file extensions");
        foreach (var x in info.Extensions)
            if (x == null || x.Length < 2 || x[0] != '.' || x.Length > 16 || x.AsSpan(1).ContainsAny("./\\ *?") || !x.Equals(x.ToLowerInvariant(), StringComparison.Ordinal))
                throw new ArgumentException($"Platform {id}: extension \"{x}\" must be lower case and start with a dot (\".glim\")");
        if (info.Icon is { } icon && icon.Count != 256) throw new ArgumentException($"Platform {id}: the icon must be 16 x 16 = 256 pixels");
        var layout = MakeLayout(id, info.Input ?? throw new ArgumentException($"Platform {id} has no input layout"), out var roles, out bool four);
        var schema = WithBiosSettings(SafeGet(() => platform.Settings) ?? SettingsSchema.Empty, info);
        CheckSettings(id, schema);
        var drawing = SafeGet(() => platform.Controller) is { } d ? Shape(info.Name, d) : null;
        lock (_lock)
        {
            var p = _plugins;
            if (BuiltIn.Any(e => e.Id == id) || p.Any(e => e.Id == id)) throw new ArgumentException($"Platform id \"{id}\" is already registered");
            if (p.Length > LastPluginValue - FirstPluginValue) throw new ArgumentException("Too many plugin platforms");
            var builtInExt = new HashSet<string>(BuiltIn.SelectMany(e => e.Extensions).Append(".zip").Append(".bin"), StringComparer.OrdinalIgnoreCase);
            var taken = new HashSet<string>(p.SelectMany(e => e.Extensions), StringComparer.OrdinalIgnoreCase);
            var builtInFolders = new HashSet<string>(BuiltIn.SelectMany(e => e.LibraryFolders), StringComparer.OrdinalIgnoreCase);
            var entry = new PlatformEntry((ConsoleSystem)(FirstPluginValue + p.Length), id, info.Name.Trim(),
                info.Extensions.Where(x => !builtInExt.Contains(x) && !taken.Contains(x)).Distinct().ToArray())
            {
                ShortName = string.IsNullOrWhiteSpace(info.ShortName) ? info.Name.Trim() : info.ShortName.Trim(),
                LibraryFolders = (info.LibraryFolders ?? []).Where(f => !string.IsNullOrWhiteSpace(f) && !builtInFolders.Contains(f)).ToArray(),
                Platform = platform, Info = info, Plugin = plugin, Source = source, Layout = layout, Drawing = drawing, Settings = schema,
                Frame = SafeGet(() => platform.Frame), Commands = SafeGet(() => platform.Commands) ?? [],
                RoleBits = roles, FourFaceButtons = four,
            };
            _plugins = [.. p, entry];
            ProbeBytesNeeded = Math.Max(ProbeBytesNeeded, info.ProbeBytes);
            return entry;
        }
    }

    static T SafeGet<T>(Func<T> get)
    {
        try { return get(); }
        catch (Exception e) when (e is not OutOfMemoryException) { throw new ArgumentException("The platform failed while describing itself: " + e.Message, e); }
    }

    /// <summary>The length of a file's dump header (0 when it has none).</summary>
    public delegate int HeaderRule(ReadOnlySpan<byte> file);

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, HeaderRule> HeaderRules = new(StringComparer.Ordinal);

    /// <summary>For a platform built into the app from source whose files have a dump header only sometimes (the 7800's .a78, the
    /// Lynx's .lnx): <paramref name="rule"/> gives the header's length in a given file (0 when it has none), in place of the fixed
    /// <see cref="PlatformInfo.ContentHeaderBytes"/>. Not part of the plugin SDK.</summary>
    public static void SetContentHeaderRule(string id, HeaderRule rule)
    {
        ArgumentNullException.ThrowIfNull(id);
        HeaderRules[id] = rule ?? throw new ArgumentNullException(nameof(rule));
    }

    /// <summary>The dump header's length in <paramref name="raw"/>, a file of plugin platform <paramref name="entry"/>.</summary>
    public static int ContentHeaderLength(PlatformEntry entry, ReadOnlySpan<byte> raw)
    {
        ArgumentNullException.ThrowIfNull(entry);
        int max = entry.Info?.ContentHeaderBytes ?? 0;
        if (HeaderRules.TryGetValue(entry.Id, out var rule))
        {
            try { return Math.Clamp(rule(raw), 0, Math.Min(max, raw.Length)); }
            catch (Exception e) when (e is not OutOfMemoryException) { return 0; }
        }
        return Math.Min(max, raw.Length);
    }

    /// <summary>Removes every plugin platform (tests).</summary>
    public static void ResetPlugins()
    {
        lock (_lock) { _plugins = []; ProbeBytesNeeded = 0; }
    }

    /// <summary>"example.glimmer": lower case, a letter first, at least one '.' (ids without one are the app's).</summary>
    public static bool ValidId(string id)
    {
        if (id == null || id.Length is < 3 or > 64 || id[0] is < 'a' or > 'z' || !id.Contains('.', StringComparison.Ordinal)) return false;
        foreach (char c in id)
            if (!(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-' or '_')) return false;
        return true;
    }

    static InputLayout MakeLayout(string id, InputLayoutSpec spec, out uint[][] roles, out bool four)
    {
        if (spec.Ports == null || spec.Ports.Count is < 1 or > 8) throw new ArgumentException($"Platform {id}: the input layout needs 1 to 8 ports");
        var used = new byte[InputFrame.PadBytes];
        used[InputLayoutSpec.FlagsOffset] = InputLayoutSpec.ResetFlag | InputLayoutSpec.PowerFlag;
        void Claim(string what, int offset, int width, uint mask)
        {
            for (int i = 0; i < width; i++)
            {
                byte b = (byte)(mask >> (8 * i));
                if ((used[offset + i] & b) != 0) throw new ArgumentException($"Platform {id}: {what} uses bits of input byte {offset + i} that are taken (byte 11 bits 4-5 are the app's reset and power flags)");
                used[offset + i] |= b;
            }
        }
        var ports = new List<InputPort>();
        roles = new uint[spec.Ports.Count][];
        four = false;
        for (int k = 0; k < spec.Ports.Count; k++)
        {
            var p = spec.Ports[k];
            if (p == null || p.Buttons == null || p.Width is < 1 or > 4 || p.Offset < 0 || p.Offset + p.Width > InputFrame.PadBytes || p.Buttons.Count > 8 * p.Width || p.Buttons.Count == 0)
                throw new ArgumentException($"Platform {id}: port {k + 1} does not fit an input frame ({InputFrame.PadBytes} bytes; 1-4 bytes, a bit per button)");
            uint mask = p.Buttons.Count == 32 ? uint.MaxValue : (1u << p.Buttons.Count) - 1;
            Claim("port " + p.Name, p.Offset, p.Width, mask);
            roles[k] = new uint[12];
            for (int b = 0; b < p.Buttons.Count; b++)
            {
                var role = p.Buttons[b].Role;
                if (role == StandardButton.None) continue;
                if (role is StandardButton.X or StandardButton.Y) four = true;
                roles[k][(int)role - 1] |= 1u << b;
            }
            ports.Add(new InputPort(p.Name, p.Buttons.Select(b => b.Name).ToArray(), p.Offset, p.Width));
        }
        var controls = new List<InputControl>();
        foreach (var c in spec.Controls ?? [])
        {
            var kind = c.Kind switch { ControlKind.Axis => InputControlKind.Axis, ControlKind.Valid => InputControlKind.Valid, _ => InputControlKind.Button };
            var ic = new InputControl(c.Device, c.Name, kind, c.Offset, c.Mask, c.Width, c.Signed, c.Min, c.Max);
            if (c.Offset < 0 || c.Offset + (kind == InputControlKind.Axis ? c.Width : 1) > InputFrame.PadBytes)
                throw new ArgumentException($"Platform {id}: control {c.Device} {c.Name} does not fit an input frame");
            Claim($"control {c.Device} {c.Name}", c.Offset, kind == InputControlKind.Axis ? c.Width : 1, kind == InputControlKind.Axis ? (c.Width == 2 ? 0xFFFFu : 0xFFu) : c.Mask);
            controls.Add(ic);
        }
        // SDK 1.1: devices and plugs, in the platform's frame of up to InputLayoutSpec.MaxFrameSize bytes
        int bytes = spec.Bytes;
        if (bytes is < InputLayoutSpec.FrameSize or > InputLayoutSpec.MaxFrameSize)
            throw new ArgumentException($"Platform {id}: the input frame's size {bytes} is not {InputLayoutSpec.FrameSize} to {InputLayoutSpec.MaxFrameSize} bytes");
        Array.Resize(ref used, bytes);
        var plugs = new List<InputPlug>();
        foreach (var g in spec.Plugs ?? [])
        {
            if (g == null || g.Choices == null || g.Choices.Count is < 1 or > 16 || g.Offset < 0 || g.Offset >= bytes || g.Shift is not (0 or 4))
                throw new ArgumentException($"Platform {id}: a plug does not fit the input frame (1-16 choices in a nibble of bytes 0-{bytes - 1})");
            Claim("plug " + g.Port, g.Offset, 1, 0xFu << g.Shift);
            plugs.Add(new InputPlug(g.Port, g.Choices, g.Offset, g.Shift));
        }
        var slots = new List<InputDeviceSlot>();
        foreach (var d in spec.Devices ?? [])
        {
            if (d == null || !Enum.IsDefined(d.Kind) || d.Offset < 0 || d.Offset + d.Bytes > bytes || d.Player is < 0 or > 7 || d.Plug >= plugs.Count || (d.Plug >= 0 && d.Choices == 0))
                throw new ArgumentException($"Platform {id}: device {d?.Device} does not fit the input frame");
            for (int i = 0; i < d.Bytes; i++) Claim("device " + d.Device, d.Offset + i, 1, 0xFF);
            slots.Add(new InputDeviceSlot(d.Device, (InputDeviceKind)(int)d.Kind, d.Player, d.Offset, d.Plug, d.Choices));
        }
        try { return new InputLayout(ports, InputLayoutSpec.FlagsOffset, InputLayoutSpec.ResetFlag, InputLayoutSpec.PowerFlag, controls, null, slots, plugs); }
        catch (ArgumentException e) { throw new ArgumentException($"Platform {id}: {e.Message}", e); }
    }

    /// <summary>The app's BIOS settings, added in front of a platform's own when it declares a BIOS.</summary>
    static SettingsSchema WithBiosSettings(SettingsSchema own, PlatformInfo info)
    {
        if (info.Bios == null || info.Bios.Count == 0) return own;
        var b = info.Bios[0];
        var items = new List<SettingDef>
        {
            SettingDef.Choice(PluginSettings.BiosMode, "BIOS", b.HasBuiltIn ? "auto" : "original",
                b.HasBuiltIn ? [new("auto", "Auto (yours when found, else the library's, else the built-in one)"), new("builtin", "Built-in"), new("original", "Original only"), new("library", "From library")]
                             : [new("original", "Original (" + b.FileName + ")"), new("library", "From library")]) with
            { Group = "BIOS", Help = $"{b.Description}: the file {b.FileName}, chosen below, next to the game or in the BIOS folder." },
            SettingDef.File(PluginSettings.BiosFile, b.Description + " file", "BIOS files|*.bin;*.rom;" + "*" + Path.GetExtension(b.FileName) + "|All files|*.*") with { Group = "BIOS" },
        };
        items.AddRange(own.Items ?? []);
        return new SettingsSchema(items);
    }

    static void CheckSettings(string id, SettingsSchema s)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var d in s.Items ?? [])
        {
            if (d == null || string.IsNullOrWhiteSpace(d.Key) || d.Key.Length > 64 || !keys.Add(d.Key))
                throw new ArgumentException($"Platform {id}: setting keys must be unique and 1-64 characters ({d?.Key})");
            if (d.Kind == SettingKind.Choice && (d.Choices == null || d.Choices.Count == 0)) throw new ArgumentException($"Platform {id}: setting {d.Key} has no choices");
            if (d.Kind == SettingKind.Int && d.Max < d.Min) throw new ArgumentException($"Platform {id}: setting {d.Key} has Max below Min");
        }
    }

    /// <summary>The input display's shape for a plugin's drawing.</summary>
    static InputDisplayShape Shape(string name, ControllerDrawing d) =>
        InputDisplayShape.Custom(name, d.Width, d.Height,
            [.. (d.Parts ?? []).Select(p => new PadPart((PadPartKind)(byte)p.Kind, p.X, p.Y, p.W, p.H, p.R))],
            [.. (d.Buttons ?? []).Select(b => new PadSlot(b.Button, (PadSlotKind)(byte)b.Shape, b.X, b.Y, b.W, b.H, b.Label, b.Color))],
            d.LabelX, d.LabelY);

    // ------------------------------------------------------------------ plugins compiled into an app

    /// <summary>The <see cref="AssemblyMetadataAttribute"/> key under which an app names the plugin assemblies built into it
    /// (the Android app's plugins folder, docs/PLUGINS.md).</summary>
    public const string BuiltInPluginKey = "BeamRacerPlugin";

    /// <summary>
    /// Creates and registers the plugins an app was built with: each <c>[assembly: AssemblyMetadata("BeamRacerPlugin", name)]</c>
    /// of <paramref name="app"/> names a plugin assembly (rooted whole by the trimmer), whose <see cref="BeamRacerPluginAttribute"/>
    /// gives the entry type. Returns one line per plugin for the log ("loaded" or why not); a failing plugin is skipped.
    /// </summary>
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "plugin assemblies are TrimmerRootAssembly items (NesAndroid.csproj)")]
    public static List<string> RegisterBuiltInPlugins(Assembly app, Func<PluginInfo, IPluginHost> hostFor)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(hostFor);
        var log = new List<string>();
        foreach (var m in app.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (m.Key != BuiltInPluginKey || string.IsNullOrEmpty(m.Value)) continue;
            try
            {
                var asm = Assembly.Load(new AssemblyName(m.Value));
                var plugin = CreatePlugin(asm);
                var platforms = plugin.Initialize(hostFor(plugin.Info));
                foreach (var pl in platforms) Register(pl, plugin.Info, null);
                log.Add($"{m.Value}: {plugin.Info.Name} {plugin.Info.Version} ({platforms.Count} platform(s))");
            }
            catch (Exception e) when (e is not OutOfMemoryException) { log.Add($"{m.Value}: not loaded: {e.Message}"); }
        }
        return log;
    }

    /// <summary>Creates a plugin assembly's <see cref="IPlugin"/> (its <see cref="BeamRacerPluginAttribute"/> type). Throws
    /// <see cref="InvalidOperationException"/> with the reason.</summary>
    public static IPlugin CreatePlugin(Assembly asm)
    {
        ArgumentNullException.ThrowIfNull(asm);
        var attr = asm.GetCustomAttribute<BeamRacerPluginAttribute>()
            ?? throw new InvalidOperationException("the assembly has no [assembly: BeamRacerPlugin(typeof(...))] attribute");
        if (!typeof(IPlugin).IsAssignableFrom(attr.PluginType)) throw new InvalidOperationException($"{attr.PluginType.FullName} does not implement IPlugin");
        return (IPlugin)(Activator.CreateInstance(attr.PluginType)
            ?? throw new InvalidOperationException($"{attr.PluginType.FullName} could not be created"));
    }

    /// <summary>A one-line description of every registered plugin platform (logs, Help &gt; Plugins).</summary>
    public static string Describe()
    {
        var sb = new StringBuilder();
        foreach (var e in _plugins) sb.Append(e.Name).Append(" (").Append(e.Id).Append(", ").Append(e.Plugin?.Name).Append(' ').Append(e.Plugin?.Version).Append(")\n");
        return sb.ToString();
    }
}
