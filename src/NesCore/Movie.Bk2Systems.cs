using System.IO.Compression;
using System.Text;
using NesCore.Systems;

namespace NesCore;

// BizHawk .bk2 movies of the systems other than the NES (Bk2Platform has their header and LogKey names). The frames are the
// core's own InputFrame bytes (PortInput carries all 32), so import needs the core's layout: a movie is read for the game that
// is loaded. The importer goes by the LogKey (BizHawk writes it first in every log; column order and extra columns are
// followed), the exporter writes the LogKey of the controllers the movie uses. SyncSettings.json is not written for these
// systems (BizHawk's settings classes are not documented); whether BizHawk replays such a file is unverified.
public sealed partial class Movie
{
    /// <summary>The system's BizHawk platform for export, or a message saying there is none.</summary>
    public static string? Bk2Unavailable(ConsoleSystem system) =>
        system == ConsoleSystem.Nes || Bk2Platform.For(system) != null ? null
            : "BizHawk .bk2 is not available for the " + Platforms.NameOf(system) + " (its input names are not known here)";

    static Movie FromBk2Other(string platform, Dictionary<string, string> fields, string input, string? comments,
        List<string>? warnings, IConsoleCore? core)
    {
        var spec = Bk2Platform.FromHeader(platform, fields)
            ?? throw new InvalidDataException("BizHawk movies for \"" + platform + "\" cannot be read here");
        if (core == null || !core.IsLoaded) throw new InvalidDataException("Load the game first: a BizHawk movie of the " + spec.Platform + " is read for the loaded game");
        string coreId = Platforms.IdOf(core.System);
        bool gameBoys = spec.SystemId is "gb" or "gbc" && coreId is "gb" or "gbc"; // the same core runs both; the header says CGB mode
        if (spec.SystemId != coreId && !gameBoys)
            throw new InvalidDataException("This BizHawk movie is for the " + Platforms.NameOf(Platforms.Find(spec.SystemId)?.System ?? core.System) + ", not the " + core.SystemName());
        if (fields.TryGetValue("startsfromsavestate", out var ss) && (ss == "1" || ss.Equals("true", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("BizHawk movies that start from a save state cannot be imported (the state format is BizHawk's)");
        var m = new Movie { System = core.System, Bios = (core as IBiosCore)?.BiosId };
        if (fields.TryGetValue("rerecordcount", out var rr) && uint.TryParse(rr, out var r)) m.Rerecords = r;
        if (fields.TryGetValue("author", out var au)) m.Author = au;
        if (!string.IsNullOrWhiteSpace(comments)) m.Description = comments.Trim();
        var ignored = new SortedSet<string>(StringComparer.Ordinal);
        if (fields.TryGetValue("startsfromsaveram", out var sr) && (sr == "1" || sr.Equals("true", StringComparison.OrdinalIgnoreCase)))
            ignored.Add("starting SaveRAM (movie starts from a clean power on)");
        var layout = core.Input;
        List<List<Bk2Key>>? groups = null;
        bool any = false;
        foreach (var raw in input.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("LogKey:", StringComparison.Ordinal)) { groups = spec.ParseLogKey(line); continue; }
            if (line.Length == 0 || line[0] != '|') continue;
            groups ??= spec.Groups(spec.MaxPorts);
            Bk2Platform.TryParseRow(layout, line, groups, out var f, ignored);
            m.Frames.Add(PortInput.FromFrame(f));
            any = true;
        }
        if (!any) throw new InvalidDataException("No input frames found in the BizHawk movie");
        if (warnings != null) foreach (var w in ignored) warnings.Add("Ignored: " + w);
        return m;
    }

    /// <summary>The controllers a movie's frames use on <paramref name="layout"/> (1 at least).</summary>
    int PortsUsed(InputLayout layout)
    {
        int used = 1;
        foreach (var p in Frames)
        {
            var f = p.ToFrame();
            for (int i = layout.Ports.Count - 1; i >= used; i--)
                if (layout.GetButtons(f, i) != 0) { used = i + 1; break; }
        }
        return used;
    }

    /// <summary>The Input Log groups an export of this movie writes on <paramref name="layout"/>.</summary>
    public List<List<Bk2Key>> Bk2Groups(InputLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        var spec = Bk2Platform.For(System) ?? throw new InvalidOperationException(Bk2Unavailable(System));
        return spec.Groups(Math.Max(PortsUsed(layout), Math.Min(spec.MaxPorts, spec.SystemId is "pce" or "sgx" or "pcecd" ? 1 : 2)));
    }

    /// <summary>
    /// Exports a .bk2 for BizHawk of a movie of any system with a <see cref="Bk2Platform"/> (the NES: <see cref="ToBk2(string, string?)"/>).
    /// <paramref name="layout"/>: the core's input layout; <paramref name="pal"/> writes "PAL 1". Frames' inputs BizHawk has no column
    /// for (the PC Engine's turbo switches, a light gun, a keyboard) are left out and named in <paramref name="warnings"/>.
    /// Throws <see cref="InvalidOperationException"/> for a system without one.
    /// </summary>
    public byte[] ToBk2(InputLayout layout, string gameName = "", string? sha1 = null, bool pal = false, List<string>? warnings = null)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (System == ConsoleSystem.Nes) return ToBk2(gameName, sha1);
        var spec = Bk2Platform.For(System) ?? throw new InvalidOperationException(Bk2Unavailable(System));
        var groups = Bk2Groups(layout);
        if (warnings != null) Bk2Losses(layout, groups, warnings);
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            void Put(string name, string text)
            {
                using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
                w.Write(text);
            }
            var h = new StringBuilder();
            h.Append("MovieVersion BizHawk v2.0.0\n");
            h.Append("Author ").Append(Author.Replace('\n', ' ')).Append('\n');
            h.Append("emuVersion Version 2.9.1\nOriginalEmuVersion Version 2.9.1\n");
            h.Append("Platform ").Append(spec.Platform).Append('\n');
            h.Append("GameName ").Append(gameName.Replace('\n', ' ')).Append('\n');
            if (!string.IsNullOrEmpty(sha1)) h.Append("SHA1 ").Append(sha1.ToUpperInvariant()).Append('\n');
            h.Append("Core ").Append(spec.Core).Append('\n');
            foreach (var mark in spec.Marks) h.Append(mark).Append('\n');
            if (pal) h.Append("PAL 1\n");
            h.Append("rerecordCount ").Append(Rerecords).Append('\n');
            Put("Header.txt", h.ToString());
            Put("Comments.txt", Description);
            Put("Subtitles.txt", "");
            var sb = new StringBuilder(Frames.Count * 32 + 256);
            sb.Append("[Input]\n").Append(Bk2Platform.LogKey(groups)).Append('\n');
            foreach (var f in Frames) sb.Append(Bk2Platform.Row(layout, f.ToFrame(), groups)).Append('\n');
            sb.Append("[/Input]\n");
            Put("Input Log.txt", sb.ToString());
        }
        return ms.ToArray();
    }

    /// <summary>Names the inputs of the movie that the BizHawk groups cannot carry (buttons without a column, reset or power where
    /// the system's log has none, bytes outside the ports: devices, keys, disc changes).</summary>
    void Bk2Losses(InputLayout layout, List<List<Bk2Key>> groups, List<string> warnings)
    {
        var carried = new InputFrame();
        foreach (var g in groups) foreach (var k in g) Bk2Platform.Set(layout, ref carried, k, true);
        var lost = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var p in Frames)
        {
            var f = p.ToFrame();
            for (int port = 0; port < layout.Ports.Count; port++)
            {
                uint extra = layout.GetButtons(f, port) & ~layout.GetButtons(carried, port);
                for (int b = 0; extra != 0 && b < layout.Ports[port].Buttons.Count; b++)
                    if ((extra >> b & 1) != 0) lost.Add(layout.Ports[port].Name + " " + layout.Ports[port].Buttons[b]);
            }
            byte flags = f[layout.FlagsOffset];
            if ((flags & layout.ResetFlag & ~carried[layout.FlagsOffset]) != 0) lost.Add("reset");
            if ((flags & layout.PowerFlag & ~carried[layout.FlagsOffset]) != 0) lost.Add("power");
            var rest = f;
            for (int port = 0; port < layout.Ports.Count; port++) layout.SetButtons(ref rest, port, 0);
            rest[layout.FlagsOffset] &= (byte)~(layout.ResetFlag | layout.PowerFlag);
            if (!rest.IsEmpty) lost.Add("devices, keys or disc changes");
        }
        foreach (var l in lost) warnings.Add("Not in the .bk2: " + l);
    }
}
