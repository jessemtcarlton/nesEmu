using System.Buffers.Binary;
using System.Diagnostics;
using NesCore.Display;
using NesCore.Media;
using NesCore.Systems;
using SaturnCore;

/// <summary>
/// saturntest's boot part: the user's BIOS alone (its own screens: with the clock unset the language and clock settings, with
/// it set the CD player showing "Drive empty") and the user's discs on it, headless and bounded. A disc is booted on the BIOS
/// of its area (the IP's area symbols: J on a Japanese BIOS with area code 1, U on an American one with 4, E on a European
/// one with 0Ch) with the clock set to a fixed time, and records how far it got: the BIOS's disc check passed (it read the
/// first file with the CD block's read file command), the game's code ran (the master SH-2 inside the first file, at the
/// IP's first read address), pictures drawn, and how many different pictures the last 10 seconds show. Nothing of the BIOS
/// or the disc is printed or kept but the pictures asked for (--png).
///   NesTest saturntest --part boot --bios file|folder [--disc path]... [--discs folder] [--frames N] [--png dir] [--json file]
///       [--press N]
/// SATURN_NOTES names a file of "title&lt;TAB&gt;what the pictures show" lines, added to each title's compatibility entry.
/// </summary>
static partial class SaturnTest
{
    /// <summary>The fixed time the tests' clock starts at (so the BIOS skips its clock screen, and runs are repeatable).</summary>
    static readonly DateTime TestClock = new(1996, 11, 22, 12, 0, 0, DateTimeKind.Unspecified);

    static readonly string[] DiscExts = [".zip", ".cue", ".chd", ".iso", ".ccd"];

    static IEnumerable<string> DiscsIn(string dir) =>
        Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir).Where(f => DiscExts.Contains(Path.GetExtension(f).ToLowerInvariant())).Order(StringComparer.OrdinalIgnoreCase)
            : [];

    sealed record BootResult(string Title, string Check, string Reason);

    static void BootAll(string biosPath, List<string> discs, int frames, string? png, string? json, int press)
    {
        var files = Directory.Exists(biosPath)
            ? Directory.EnumerateFiles(biosPath).Where(f => new FileInfo(f).Length == SaturnBios.Size).Order(StringComparer.OrdinalIgnoreCase).ToList()
            : [biosPath];
        var bioses = new List<(string Path, SaturnBios Bios)>();
        foreach (var f in files)
        {
            try { bioses.Add((f, SaturnBios.FromFile(f))); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { Check(false, $"Saturn BIOS {Path.GetFileName(f)} cannot be read: {e.Message}"); }
        }
        foreach (var (path, bios) in bioses)
        {
            Console.WriteLine($"INFO  BIOS {Path.GetFileName(path)}: CRC {bios.Crc:X8}, {bios.Model ?? "not a known image"}");
            BiosAlone(path, bios, false, png);
            BiosAlone(path, bios, true, png);
        }
        string? notesPath = Environment.GetEnvironmentVariable("SATURN_NOTES");
        var notes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (notesPath != null && File.Exists(notesPath))
            foreach (var line in File.ReadLines(notesPath))
                if (line.Split('\t') is [var t, var seen]) notes[t.Trim()] = seen.Trim();
        var results = new List<BootResult>();
        foreach (var d in discs)
        {
            if (d.EndsWith(".!qB", StringComparison.OrdinalIgnoreCase)) continue;
            var r = BootDisc(d, bioses, frames, png, press);
            if (notes.TryGetValue(r.Title, out var seen)) r = r with { Reason = r.Reason + "; seen in the pictures: " + seen };
            results.Add(r);
        }
        if (json != null && results.Count > 0)
        {
            CompatJson.Write(json, "saturn", "Saturn",
                $"NesTest saturntest --part boot, {frames} frames per disc on the BIOS of the disc's area (Saturn 1.01 (J) for Japanese discs, 1.01a (U, Europe) for the others, when present), the clock set{(press > 0 ? $", Start pressed for 8 frames every 2 s from frame {press}" : "")}",
                "NesTest saturntest --part boot --json", null, results.Select(r => new CompatJson.Entry(r.Title, r.Check, r.Reason)));
        }
    }

    /// <summary>The BIOS with no disc: its screen must come up (the display on and something other than one colour drawn).</summary>
    static void BiosAlone(string path, SaturnBios bios, bool clock, string? png)
    {
        var core = new Saturn { BiosProvider = () => bios, AreaCode = AreaOf(bios), ClockAtPowerOn = clock ? TestClock : null };
        core.LoadBiosOnly();
        const int Frames = 900;
        for (int f = 0; f < Frames; f++) core.RunFrame();
        bool on = (core.Machine.Vdp2.Regs[0] & 0x8000) != 0;
        int colours = Colours(core.FrameBuffer, core.FrameWidth * core.FrameHeight);
        if (png != null) SavePng(Path.Combine(png, "bios", $"{Sanitize(Path.GetFileNameWithoutExtension(path))}{(clock ? "-clock" : "")}.png"), core);
        Check(on && colours > 8, $"Saturn BIOS {Path.GetFileName(path)} with {(clock ? "the clock set" : "the clock unset")}: its screen is up after {Frames} frames (display {(on ? "on" : "off")}, {colours} colours)");
    }

    /// <summary>The area code a BIOS is run with: its region's (the known images' table), else North America.</summary>
    static byte AreaOf(SaturnBios b) => b.Region switch { 'J' => 1, 'E' => 0x0C, _ => 4 };

    static BootResult BootDisc(string path, List<(string Path, SaturnBios Bios)> bioses, int frames, string? png, int press)
    {
        string title = Path.GetFileNameWithoutExtension(path);
        CdImage disc;
        try { disc = CdImage.Open(path); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Console.WriteLine($"BOOT  {title}: cannot open ({e.Message})");
            return new BootResult(title, "fail", "the image does not open: " + e.Message);
        }
        var ip = new byte[2048];
        if (disc.FirstDataTrack is not { } data || !disc.ReadUser(data.Start, ip) || !Saturn.IsSaturnDisc(disc))
        {
            disc.Dispose();
            Console.WriteLine($"BOOT  {title}: not a Saturn disc");
            return new BootResult(title, "fail", "not a Saturn disc (no SEGA SEGASATURN header)");
        }
        string areas = System.Text.Encoding.ASCII.GetString(ip, 0x40, 10);
        char want = areas.Contains('U', StringComparison.Ordinal) ? 'U' : areas.Contains('J', StringComparison.Ordinal) ? 'J' : areas.Contains('E', StringComparison.Ordinal) ? 'E' : 'U';
        // the last Saturn BIOS of the area (1.01a for U and E, 1.01 for J), else any of the area
        string preferred = want == 'J' ? "Saturn 1.01 (J)" : "Saturn 1.01a (U, Europe)";
        var pick = bioses.FirstOrDefault(b => b.Bios.Model == preferred);
        if (pick.Bios == null) pick = bioses.FirstOrDefault(b => b.Bios.Region == want);
        if (pick.Bios == null) pick = bioses[0];
        uint firstRead = BinaryPrimitives.ReadUInt32BigEndian(ip.AsSpan(0xF0));
        var (firstLba, firstSize) = FirstFile(disc, data.Start);
        var firstSector = new byte[2048];
        if (firstSize <= 0 || !disc.ReadUser(firstLba, firstSector)) firstSize = 0;
        var core = new Saturn { BiosProvider = () => pick.Bios, AreaCode = want == 'J' ? (byte)1 : want == 'E' ? (byte)0x0C : (byte)4, ClockAtPowerOn = TestClock };
        try { core.LoadDiscs([disc], [(title, Path.GetFileName(path))], 0); }
        catch (InvalidDataException e)
        {
            disc.Dispose();
            Console.WriteLine($"BOOT  {title}: {e.Message}");
            return new BootResult(title, "fail", e.Message);
        }
        var m = core.Machine;
        int fileRead = -1;
        m.Cd.CommandDone = (cr, rr) => { if (fileRead < 0 && cr[0] >> 8 == 0x74 && rr[0] >> 8 != 0xFF) fileRead = (int)core.Frames; };
        string? shots = png == null ? null : Path.Combine(png, Sanitize(title));
        int firstGame = -1, gameFrames = 0, drawn = 0;
        bool loaded = false;
        var late = new HashSet<uint>();
        var sw = Stopwatch.StartNew();
        for (int f = 1; f <= frames; f++)
        {
            var input = new InputFrame();
            if (press > 0 && f >= press && (f - press) % 120 < 8) input[1] = 0x10; // Start (Saturn.PadButtons bit 12)
            core.ApplyInput(input);
            core.RunFrame();
            uint pc = m.Master.PC & 0x07FFFFFF, at = firstRead & 0x07FFFFFF;
            // the game's code: the master inside the first file once the file has been in memory (the BIOS runs its own code
            // at the same addresses before it loads the game; the game may change its first sector soon after it starts)
            if (!loaded && fileRead >= 0 && firstSize > 0) loaded = Loaded(m, at, firstSector);
            bool inGame = loaded && pc >= at && pc < at + firstSize;
            if (inGame) { gameFrames++; if (firstGame < 0) firstGame = f; }
            else if (firstGame >= 0 && (pc >= 0x06000000 || pc is >= 0x00200000 and < 0x00300000)) gameFrames++; // the game's code past its first file (loaded later)
            int n = core.FrameWidth * core.FrameHeight;
            if ((m.Vdp2.Regs[0] & 0x8000) != 0 && Colours(core.FrameBuffer, n) > 1) drawn++;
            if (f > frames - 600 && f % 60 == 0) late.Add(PictureHash(core.FrameBuffer, n));
            if (shots != null && f % 300 == 0) SavePng(Path.Combine(shots, $"f{f:D5}.png"), core);
        }
        double fps = frames / Math.Max(sw.Elapsed.TotalSeconds, 1e-9);
        core.CloseDiscs();
        string stage = firstGame >= 0 && late.Count > 2 ? "boots" : firstGame >= 0 ? "partial" : "fail";
        string where = fileRead < 0 ? "the BIOS's disc check did not pass (it never read the first file)"
            : firstGame < 0 ? $"the BIOS read the first file at frame {fileRead} but the game's code never ran"
            : $"the BIOS read the first file at frame {fileRead}, the game's code ran from frame {firstGame}";
        string detail = $"{frames} frames on {pick.Bios.Model ?? Path.GetFileName(pick.Path)}: {where}; pictures drawn in {drawn}, {late.Count} different pictures in the last 10 s; {fps:F0} fps headless";
        Console.WriteLine($"BOOT  {title}: {stage}: {detail} (PC {m.Master.PC:X8})");
        return new BootResult(title, stage, detail);
    }

    /// <summary>The place and size of the data track's first file (file 2 of the root, the one the BIOS loads), from the ISO
    /// 9660 directory; size 0 when there is none.</summary>
    static (int Lba, long Size) FirstFile(CdImage disc, int start)
    {
        var s = new byte[2048];
        if (!disc.ReadUser(start + 16, s) || s[0] != 1) return (0, 0);
        int root = BinaryPrimitives.ReadInt32LittleEndian(s.AsSpan(156 + 2));
        if (!disc.ReadUser(root, s)) return (0, 0);
        int pos = 0;
        for (int rec = 0; rec < 3 && pos < 2048 - 34; rec++)
        {
            int len = s[pos];
            if (len < 34) return (0, 0);
            if (rec == 2) return (BinaryPrimitives.ReadInt32LittleEndian(s.AsSpan(pos + 2)), BinaryPrimitives.ReadUInt32LittleEndian(s.AsSpan(pos + 10)));
            pos += len;
        }
        return (0, 0);
    }

    /// <summary>The first file's first sector is in memory at <paramref name="at"/> (in the high work RAM, else the low).</summary>
    static bool Loaded(SaturnBus m, uint at, byte[] sector)
    {
        var ram = at >= 0x06000000 ? m.HighWram : m.LowWram;
        int o = (int)(at & (SaturnBus.WramSize - 1));
        return o + sector.Length <= ram.Length && ram.AsSpan(o, sector.Length).SequenceEqual(sector);
    }

    static int Colours(uint[] px, int n)
    {
        var seen = new HashSet<uint>();
        for (int i = 0; i < n && seen.Count <= 64; i += 7) seen.Add(px[i] & 0xFFFFFF);
        return seen.Count;
    }

    static uint PictureHash(uint[] px, int n)
    {
        uint h = 2166136261;
        for (int i = 0; i < n; i++) h = (h ^ px[i]) * 16777619;
        return h;
    }

    static void SavePng(string file, Saturn core)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var fs = File.Create(file);
        PngWriter.Write(fs, core.FrameBuffer, core.FrameWidth, core.FrameHeight);
    }

    static string Sanitize(string s)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s;
    }
}
