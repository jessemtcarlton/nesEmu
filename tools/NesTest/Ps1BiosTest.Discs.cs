using System.Globalization;
using System.Text;
using NesCore.Media;
using NesCore.Systems;
using Ps1Core;

/// <summary>
/// ps1bios discs: how far each disc gets on the built-in BIOS and, with --bios, on the user's BIOS (run as a black box), for
/// the same number of frames with Start and Cross pressed in turn from --press on. Per disc and BIOS: the frame the boot
/// program started (its entry reached), the frames the game's own code ran in, the frames with a picture, the different
/// pictures in the last 10 s, and for the built-in BIOS the functions called that it does not have and any SystemError. With
/// --shots, the picture of the frame before the first press and of the last frame are saved there as PNG (outside the repository).
///   NesTest ps1bios discs [--bios file] [--frames N] [--press N] [--shots dir] path|dir...
/// </summary>
static partial class Ps1BiosTest
{
    static int Discs(string[] a)
    {
        string? userPath = null;
        string? shots = null;
        int frames = 3600, press = 2000;
        var paths = new List<string>();
        for (int i = 2; i < a.Length; i++)
        {
            if (a[i] == "--bios" && i + 1 < a.Length) userPath = a[++i];
            else if (a[i] == "--frames" && i + 1 < a.Length) frames = int.Parse(a[++i], CultureInfo.InvariantCulture);
            else if (a[i] == "--press" && i + 1 < a.Length) press = int.Parse(a[++i], CultureInfo.InvariantCulture);
            else if (a[i] == "--shots" && i + 1 < a.Length) shots = a[++i];
            else paths.Add(a[i]);
        }
        var discs = new List<string>();
        foreach (var p in paths)
        {
            if (File.Exists(p)) { discs.Add(p); continue; }
            if (!Directory.Exists(p)) { Console.WriteLine($"SKIP  {p}: not found"); continue; }
            discs.AddRange(Directory.EnumerateFiles(p, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true })
                .Where(f => Path.GetExtension(f).ToUpperInvariant() is ".CUE" or ".CCD" or ".ISO" or ".CHD").Order(StringComparer.OrdinalIgnoreCase));
        }
        var builtIn = Ps1BuiltInBios.For('U');
        var user = userPath != null ? Ps1Bios.FromFile(userPath) : null;
        if (shots != null) Directory.CreateDirectory(shots);
        Console.WriteLine($"ps1bios discs: {discs.Count} discs, {frames} frames each" + (press > 0 ? $", Start and Cross from frame {press}" : "") + (user != null ? $", also on {user.Model}" : ""));
        foreach (var path in discs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string title = Path.GetFileNameWithoutExtension(path);
            foreach (var bios in user != null ? new[] { builtIn, user } : [builtIn])
                Console.WriteLine($"DISC  {title} [{(bios.IsBuiltIn ? "built-in" : bios.Model)}]: {BootOne(path, bios, frames, press,
                    shots == null ? null : Path.Combine(shots, title + (bios.IsBuiltIn ? ".builtin" : ".user")))}");
        }
        return 0;
    }

    static string BootOne(string path, Ps1Bios bios, int frames, int press, string? shot)
    {
        CdImage disc;
        try { disc = CdImage.Open(path); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException) { return "does not open: " + e.Message; }
        var ps = new Playstation { BiosFor = r => bios.IsBuiltIn ? Ps1BuiltInBios.For(r == '?' ? 'U' : r) : bios };
        try { ps.LoadDiscs([disc], [(path, Path.GetFileName(path))], 0); }
        catch (InvalidDataException e) { disc.Dispose(); return e.Message; }
        var m = ps.Machine;
        var unknown = new SortedDictionary<string, int>(StringComparer.Ordinal);
        m.Kernel.Unknown = s => unknown[s] = unknown.GetValueOrDefault(s) + 1;
        string? boot = Ps1Disc.BootPath(disc);
        uint entry = 0;
        if (boot != null && Ps1Disc.Read(disc, boot, Psx.RamSize) is { Length: >= 0x800 } exe) entry = BitConverter.ToUInt32(exe, 0x10);
        int entryFrame = -1, gameFrames = 0, drawn = 0, f = 0;
        var late = new HashSet<uint>();
        m.Cpu.BeforeInstruction = pc => { if (pc == entry && entryFrame < 0) entryFrame = f; return true; };
        for (f = 1; f <= frames; f++)
        {
            var input = new InputFrame();
            if (press > 0 && f >= press && (f - press) % 90 < 6)
            {
                if ((f - press) / 90 % 2 == 0) input[1] = 1; // Start
                else input[0] = 1 << 4; // Cross
            }
            ps.ApplyInput(input);
            ps.RunFrame();
            uint pc = m.Cpu.Pc;
            if ((pc & 0x1FFFFFFF) is >= 0x10000 and < 0x200000 && pc < 0xA0000000) gameFrames++;
            if (!m.Gpu.DisplayOff && m.Gpu.PixelsDrawn > 0) drawn++;
            if (f > frames - 600 && f % 60 == 0)
            {
                uint h = 2166136261;
                var fb = m.Gpu.FrameBuffer;
                int n = Math.Min(fb.Length, m.Gpu.FrameWidth * m.Gpu.FrameHeight);
                for (int i = 0; i < n; i++) h = (h ^ fb[i]) * 16777619;
                late.Add(h);
            }
            if (shot != null && (f == frames || f == press - 1)) Shot(m.Gpu, $"{shot}.{f}.png");
        }
        m.Cpu.BeforeInstruction = null;
        ps.CloseDiscs();
        var sb = new StringBuilder();
        sb.Append(entryFrame >= 0 ? $"boot program at frame {entryFrame}" : "boot program not reached");
        sb.Append($"; game code in {gameFrames} frames, pictures in {drawn}, {late.Count} different in the last 10 s");
        if (m.Kernel.SystemError != (0, 0)) sb.Append($"; SystemError({m.Kernel.SystemError.Type:X}, {m.Kernel.SystemError.Code:X})");
        if (unknown.Count > 0) sb.Append("; functions it lacks: " + string.Join(", ", unknown.Select(kv => $"{kv.Key} x{kv.Value}")));
        return sb.ToString();
    }

    static void Shot(Gpu gpu, string file)
    {
        int w = gpu.FrameWidth, h = gpu.FrameHeight;
        PaletteTest.WritePng(gpu.FrameBuffer[..(w * h)], w, h, file);
    }
}
