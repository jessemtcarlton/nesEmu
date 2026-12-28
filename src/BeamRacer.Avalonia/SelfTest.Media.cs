using NesCore.Systems;

namespace BeamRacer.CrossPlatform;

// The Media menu (MediaMenuModel, shared with the Windows app's Media and Disk menus), on a two-disc Sega CD game made of
// BeamRacer's own test disc (SegaCdTestDisc, as BeamRacer.exe's selftest; the built-in BIOS): the menu shows with the game, the
// drive lists both discs with the first ticked, choosing the second puts it in the drive (as input, a frame later), and the
// menu is hidden again for a cartridge game.
static partial class SelfTest
{
    static void MediaChecks(AppSession session, AppCommands commands, List<MenuNode> menus, string rom, string outDir)
    {
        var h = session.Host;
        string dir = Path.Combine(Path.GetFullPath(outDir), "avalonia-segacd");
        Directory.CreateDirectory(dir);
        SegaCdTestDisc.WriteDisc(dir);
        string cue = File.ReadAllText(Path.Combine(dir, "BRTEST.cue"));
        File.WriteAllText(Path.Combine(dir, "BRTEST (Disc 1).cue"), cue);
        File.WriteAllText(Path.Combine(dir, "BRTEST (Disc 2).cue"), cue);
        var mode = MdCore.McdBiosFile.Mode;
        MdCore.McdBiosFile.Mode = MdCore.McdBiosMode.BuiltIn;
        try
        {
            if (!commands.OpenGame(Path.Combine(dir, "BRTEST (Disc 1).cue"))) { Check(false, "Media: the two-disc test game opens"); return; }
            var media = menus.First(m => m.Text == "_Media");
            int slot = MdCore.MegaCd.DriveSlot;
            Check(h.RunningSystem == ConsoleSystem.SegaCd && media.Visible?.Invoke() == true && h.MediaBay is { } bay && bay.Set.Count == 2 && bay.Mounted(slot) == 0,
                $"Media: the menu shows for a two-disc Sega CD game ({h.RunningSystem}, {h.MediaBay?.Set.Count} discs)");
            var drive = media.Dynamic!().FirstOrDefault(n => n.Items.Count > 0);
            var discs = drive?.Items.TakeWhile(n => !n.IsSeparator).ToList() ?? [];
            Check(discs.Count == 2 && discs[0].Checked?.Invoke() == true && discs[1].Checked == null && drive!.Items.Any(n => n.Text == "_Next disk"),
                $"Media: the drive ({drive?.Text}) lists both discs with the first ticked, and Next disk");
            discs.ElementAtOrDefault(1)?.Click?.Invoke();
            long end = Interlocked.Read(ref h.FramesRun) + 3;
            h.Paused = false;
            PumpUntil(() => Interlocked.Read(ref h.FramesRun) >= end, 8000);
            Check(h.MediaBay?.Mounted(slot) == 1, $"Media: choosing the second disc puts it in the drive (disc {h.MediaBay?.Mounted(slot)})");
            var again = media.Dynamic!().FirstOrDefault(n => n.Items.Count > 0);
            Check(again?.Text.EndsWith("Disc 2", StringComparison.Ordinal) == true, $"Media: the drive's item names the disc in it ({again?.Text})");
        }
        finally { MdCore.McdBiosFile.Mode = mode; }
        commands.OpenGame(rom);
        Check(menus.First(m => m.Text == "_Media").Visible?.Invoke() == false, "Media: the menu is hidden for a cartridge game");
    }
}
