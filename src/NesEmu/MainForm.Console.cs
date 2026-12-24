using NesCore;
using Region = NesCore.Region;

namespace NesEmu;

public sealed partial class MainForm
{
    /// <summary>A revision's description cut at a comma to fit a menu description (the full list is in the manual).</summary>
    static string FitTip(string text)
    {
        if (text.Length <= 90) return text;
        int cut = text.LastIndexOf(", ", 80, StringComparison.Ordinal);
        return (cut > 0 ? text[..cut] : text[..77]) + ", ...";
    }

    /// <summary>
    /// Emulation &gt; Console: CPU and PPU revision (radio lists with what each one changes as the tooltip), the region used with
    /// Auto revisions, and "use the game's suggested revisions". A change re-inserts the game (power cycle on the new console).
    /// </summary>
    ToolStripMenuItem BuildConsoleMenu()
    {
        Host.CpuRevisionSetting = ConsoleRevisions.ParseCpu(_settings.CpuRevision);
        Host.PpuRevisionSetting = ConsoleRevisions.ParsePpu(_settings.PpuRevision);
        Host.UseSuggestedRevisions = _settings.UseSuggestedRevisions;
        Host.RegionSetting = ConsoleRevisions.ParseRegion(_settings.ConsoleRegion);

        var menu = new ToolStripMenuItem("&Console revision")
        {
            ToolTipText = "Auto: the usual chips for the region. Changing it power-cycles the game.",
        };
        var info = new ToolStripMenuItem("") { Enabled = false };
        menu.DropDownItems.Add(info);
        menu.DropDownItems.Add(new ToolStripSeparator());

        void Changed()
        {
            _settings.Save();
            Host.ApplyConsoleSettings();
        }

        var cpu = new ToolStripMenuItem("&CPU");
        var cpuItems = new List<(CpuRevision, ToolStripMenuItem)>();
        foreach (var r in ConsoleRevisions.AllCpu)
        {
            var rev = r;
            var it = new ToolStripMenuItem(ConsoleRevisions.Name(rev), null, (_, _) =>
            {
                Host.CpuRevisionSetting = rev; _settings.CpuRevision = ConsoleRevisions.Key(rev); Changed();
            }) { ToolTipText = FitTip(ConsoleRevisions.Describe(rev)) };
            cpuItems.Add((rev, it));
            cpu.DropDownItems.Add(it);
            if (rev == CpuRevision.Auto || rev == CpuRevision.Rp2A03H) cpu.DropDownItems.Add(new ToolStripSeparator());
        }
        menu.DropDownItems.Add(cpu);

        var ppu = new ToolStripMenuItem("&PPU");
        var ppuItems = new List<(PpuRevision, ToolStripMenuItem)>();
        foreach (var r in ConsoleRevisions.AllPpu)
        {
            var rev = r;
            var it = new ToolStripMenuItem(ConsoleRevisions.Name(rev), null, (_, _) =>
            {
                Host.PpuRevisionSetting = rev; _settings.PpuRevision = ConsoleRevisions.Key(rev); Changed();
            }) { ToolTipText = FitTip(ConsoleRevisions.Describe(rev)) };
            ppuItems.Add((rev, it));
            ppu.DropDownItems.Add(it);
            if (rev is PpuRevision.Auto or PpuRevision.Rp2C02H or PpuRevision.Rc2C05_99) ppu.DropDownItems.Add(new ToolStripSeparator());
        }
        menu.DropDownItems.Add(ppu);

        var region = new ToolStripMenuItem("&Region (with Auto revisions)");
        var regionItems = new List<(Region?, ToolStripMenuItem)>();
        foreach (var (rg, name) in new (Region?, string)[] { (null, "Auto (header / database / file name)"), (NesCore.Region.Ntsc, "NTSC"), (NesCore.Region.Pal, "PAL"), (NesCore.Region.Dendy, "Dendy") })
        {
            var rr = rg;
            var it = new ToolStripMenuItem(name, null, (_, _) =>
            {
                Host.RegionSetting = rr; _settings.ConsoleRegion = ConsoleRevisions.RegionKey(rr); Changed();
            });
            regionItems.Add((rr, it));
            region.DropDownItems.Add(it);
        }
        menu.DropDownItems.Add(region);

        var suggested = new ToolStripMenuItem("Use the game's &suggested revisions")
        {
            CheckOnClick = true, Checked = _settings.UseSuggestedRevisions,
            ToolTipText = "With CPU and PPU on Auto: Vs. System and Dendy-only games get the chips they need.",
        };
        suggested.Click += (_, _) => { Host.UseSuggestedRevisions = _settings.UseSuggestedRevisions = suggested.Checked; Changed(); };
        menu.DropDownItems.Add(suggested);

        menu.DropDownOpening += (_, _) =>
        {
            info.Text = Host.ConsoleSummary();
            foreach (var (r, it) in cpuItems) it.Checked = r == Host.CpuRevisionSetting;
            foreach (var (r, it) in ppuItems) it.Checked = r == Host.PpuRevisionSetting;
            foreach (var (r, it) in regionItems) it.Checked = r == Host.RegionSetting;
            suggested.Checked = Host.UseSuggestedRevisions;
        };
        return menu;
    }
}
