using NesCore.Systems;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// The selftest's View > Layers pass (with the NES game loaded, before the hardcore menu pass): the menu lists the NES's
    /// layers and the sprite limit; unticking "sprites" hides them in the running core and ticking it shows them again; "In
    /// front" puts a layer in front; with hardcore mode on every switch is greyed out with the reason, the core draws the
    /// console's picture, and the choice comes back after; "Reset all" gives the console's picture.
    /// </summary>
    static int LayersSelfTest(MainForm form, EmulatorHost host, string nesRom)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: layers: FAIL " + what); } }
        static string Plain(string? t) => (t ?? "").Replace("&", "", StringComparison.Ordinal);
        LayerView Now() { lock (host.EmuLock) return LayerSettings.Of(host.Core)?.LayerView ?? LayerView.Default; }

        if (!host.NesActive && !form.OpenRom(nesRom)) { Console.Error.WriteLine("selftest: layers: could not open " + nesRom); return 44; }
        Pump(150);
        var layers = FindMenuItem(form.MainMenuStrip!.Items, "Layers");
        Check(layers != null, "View > Layers is in the menu");
        if (layers == null) return 44;
        layers.ShowDropDown();
        Pump(50);
        var items = layers.DropDownItems.OfType<ToolStripMenuItem>().ToList();
        ToolStripMenuItem? Item(string text) => layers.DropDownItems.OfType<ToolStripMenuItem>().FirstOrDefault(i => Plain(i.Text).StartsWith(text, StringComparison.Ordinal));
        Check(Item("BG") is { Checked: true, Enabled: true } && Item("sprites") is { Checked: true, Enabled: true }, "the NES's BG and sprites are listed, ticked");
        Check(Item("Remove sprite limit") != null, "the sprite limit is in the Layers menu");
        Check(Item("Reset all") is { Enabled: false }, "Reset all is greyed out while every layer shows");

        Item("sprites")!.PerformClick();
        Pump(100);
        Check(Now().Hides(1) && !Now().Hides(0), "unticking sprites hides them in the running core");
        layers.HideDropDown();
        layers.ShowDropDown();
        Pump(50);
        Check(Item("sprites") is { Checked: false } && Item("Reset all") is { Enabled: true }, "the menu shows sprites unticked and Reset all enabled");
        var front = Item("In front");
        front?.ShowDropDown();
        Pump(50);
        var bgFront = front?.DropDownItems.OfType<ToolStripMenuItem>().FirstOrDefault(i => Plain(i.Text) == "BG");
        bgFront?.PerformClick();
        Pump(100);
        Check(Now().OnTop == 0, "In front > BG puts the background in front");

        host.HardcoreForTest = true;
        Pump(300);
        layers.HideDropDown();
        layers.ShowDropDown();
        Pump(50);
        Check(Now().IsDefault, "hardcore mode: the core draws the console's picture");
        Check(Item("sprites") is { Enabled: false } it && Plain(it.Text).Contains(" - off in hardcore mode", StringComparison.Ordinal),
            "hardcore mode: the switches are greyed out with the reason: \"" + Plain(Item("sprites")?.Text) + "\"");
        host.HardcoreForTest = null;
        Pump(300);
        Check(Now().Hides(1) && Now().OnTop == 0, "after hardcore mode the choice comes back");

        layers.HideDropDown();
        layers.ShowDropDown();
        Pump(50);
        Item("Reset all")?.PerformClick();
        Pump(100);
        Check(Now().IsDefault, "Reset all gives the console's picture");
        layers.HideDropDown();
        if (fail == 0) Console.WriteLine($"selftest: layers: View > Layers lists {items.Count} items, hides and puts in front in the running core, greys out in hardcore mode, resets, 0 failures");
        return fail > 0 ? 44 : 0;
    }
}
