using NesCore.Display;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// View > HD pack (HdPackModel, shared with the Windows app): a small pack written here (scale 2, one image, one tile) chosen
// for the running NES game through Load HD pack… attaches and draws 512x480 frames, the menu's line names it, Use HD pack off
// detaches it, and Forget drops the choice; Record HD pack is offered. The settings are put back afterwards.
static partial class SelfTest
{
    static void HdPackChecks(AppSession session, AppCommands commands, TestUi ui, List<MenuNode> menus, string rom, string outDir)
    {
        var h = session.Host;
        var s = session.Settings;
        bool use = s.UseHdPacks;
        string dir = Path.Combine(Path.GetFullPath(outDir), "avalonia-hdpack");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "hires.txt"), "<ver>106\n<scale>2\n<img>tiles.png\n<tile>0,0,0F001030,0,0,1,N\n");
        PngWriter.Save(Path.Combine(dir, "tiles.png"), new uint[16 * 16], 16, 16);
        if (!commands.OpenGame(rom)) { Check(false, "HD pack: the NES test game opens"); return; }
        var hd = menus.First(m => m.Text == "_View").Items.First(n => n.Text == "_HD pack");
        Check(hd.Visible?.Invoke() != false && hd.Items.Count == 9, $"HD pack: View > HD pack shows for an NES game ({hd.Items.Count} items)");
        var record = hd.Items.FirstOrDefault(n => n.Text == HdPackModel.RecordText.Replace('&', '_'));
        Check(record != null && record.Enabled?.Invoke() != false, "HD pack: Record HD pack is there and enabled for an NES game");
        ui.Files.Enqueue(Path.Combine(dir, "hires.txt"));
        hd.Items.First(n => n.Text.StartsWith("_Load HD pack", StringComparison.Ordinal)).Click!();
        PumpUntil(() => h.HdPack != null, 4000);
        long end = Interlocked.Read(ref h.FramesRun) + 10;
        h.Paused = false;
        PumpUntil(() => Interlocked.Read(ref h.FramesRun) >= end, 8000);
        bool valid; int w, ht;
        lock (h.FrontLock) { valid = h.HdValid; w = h.HdW; ht = h.HdH; }
        Check(h.HdPack != null && valid && w == 512 && ht == 480 && s.HdPackPaths.ContainsKey(h.RomName),
            $"HD pack: Load HD pack… attaches the chosen pack and draws {w}x{ht} frames ({ui.Last})");
        string info = hd.Items.First(n => n.LiveText != null).LiveText!();
        Check(info.StartsWith("Active: avalonia-hdpack (2x", StringComparison.Ordinal), $"HD pack: the menu's line names the active pack ({info})");
        var useItem = hd.Items.First(n => n.Text == "_Use HD pack");
        useItem.Click!();
        PumpUntil(() => { lock (h.FrontLock) return !h.HdValid; }, 3000);
        lock (h.FrontLock) valid = h.HdValid;
        Check(!s.UseHdPacks && h.HdPack == null && !valid, "HD pack: Use HD pack off detaches it (the normal picture)");
        hd.Items.First(n => n.Text.StartsWith("_Forget", StringComparison.Ordinal)).Click!();
        Check(!s.HdPackPaths.ContainsKey(h.RomName), "HD pack: Forget drops the game's chosen pack");
        if (s.UseHdPacks != use) HdPackModel.SetUse(h, s, use);
    }
}
