using NesCore;
using NesCore.Mappers;

/// <summary>
/// datachtest &lt;NES set folder&gt;: the Datach games take a barcode swipe (DatachBarcode). Each game is driven to its card
/// prompt with the pad, a barcode number is swiped, and its picture some seconds later must differ from the same run without
/// the swipe (the card's character, team or schedule appears). This is the evidence for the reader's polarity and speed
/// (docs/site/errata.md, "Datach barcode reader"): change DatachBarcode.Level or CyclesPerModule and the games stop answering.
/// Battle Rush reads the reader on its title screen but no number tried there changes it, so it is not in the list.
/// </summary>
static class DatachTest
{
    // file name, the pad presses to the card prompt (frame: buttons, held 12 frames), the frame the prompt is up, a number it takes
    static readonly (string File, (int Frame, byte Buttons)[] Presses, int Prompt, string Code)[] Games =
    [
        ("Dragon Ball Z - Gekitou Tenkaichi Budoukai (Japan) (Datach).zip", [(300, 8), (700, 8), (1100, 8), (1500, 1)], 1800, "4901234567894"),
        ("SD Gundam - Gundam Wars (Japan) (Datach).zip", [(300, 8), (700, 8), (1100, 8), (1500, 1), (1900, 1), (2300, 1)], 2400, "4994580730210"),
        ("J.League Super Top Players (Japan) (Datach).zip", [(300, 8), (700, 8), (1100, 8), (1500, 1), (1900, 1), (2300, 1)], 2400, "4950612310072"),
        ("Ultraman Club - Supokon Fight! (Japan) (Datach).zip", [(300, 8), (700, 8), (1100, 8), (1500, 1), (1900, 1), (2300, 1)], 2400, "4901234567894"),
        ("Yu Yu Hakusho - Bakutou Ankoku Bujutsukai (Japan) (Datach).zip", Steps(), 1900, "4994580730210"),
    ];

    static (int, byte)[] Steps()
    {
        var l = new List<(int, byte)>();
        for (int f = 400; f <= 1700; f += 150) { l.Add((f, 8)); l.Add((f + 75, 1)); }
        return [.. l];
    }

    public static int Run(string[] a)
    {
        if (a.Length < 2 || !Directory.Exists(a[1])) { Console.WriteLine("usage: datachtest <folder of the NES set>"); return 2; }
        int fail = 0, ran = 0;
        foreach (var (file, presses, prompt, code) in Games)
        {
            string rom = Path.Combine(a[1], file);
            if (!File.Exists(rom)) { Console.WriteLine("SKIP  " + file + ": not in the folder"); continue; }
            ran++;
            uint without = Picture(rom, presses, prompt, null, out _), with;
            bool played;
            try { with = Picture(rom, presses, prompt, code, out played); }
            catch (FormatException e) { fail++; Console.WriteLine($"FAIL  {Path.GetFileNameWithoutExtension(file)}: {e.Message}"); continue; }
            bool ok = played && with != without;
            if (!ok) fail++;
            Console.WriteLine((ok ? "ok    " : "FAIL  ") + $"{Path.GetFileNameWithoutExtension(file)}: {code} {(with != without ? "changes the picture" : "changes nothing")}");
        }
        Console.WriteLine($"datachtest: {ran - fail} of {ran} games take a swipe");
        return fail == 0 ? 0 : 1;
    }

    /// <summary>The picture's hash 380 frames after the prompt, with or without a swipe 20 frames in; whether the swipe was
    /// played out.</summary>
    static uint Picture(string rom, (int Frame, byte Buttons)[] presses, int prompt, string? code, out bool played)
    {
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, rom));
        var reader = ((Mapper016)nes.Cart!.Mapper).Barcode!;
        played = false;
        for (int f = 0; f < prompt + 380; f++)
        {
            byte b = 0;
            foreach (var (pf, pb) in presses) if (f >= pf && f < pf + 12) b = pb;
            if (code != null && f == prompt + 20) reader.Swipe(code);
            nes.ApplyInput(new PortInput { Pad1 = b });
            nes.RunFrame();
            if (code != null && f > prompt + 20 && !reader.Busy && !played) played = true; // the swipe was played out while the game ran
        }
        uint h = 2166136261;
        foreach (var px in nes.Ppu.FrameBuffer) h = (h ^ px) * 16777619;
        return h;
    }
}
