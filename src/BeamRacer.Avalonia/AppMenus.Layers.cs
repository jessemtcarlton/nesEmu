using NesCore.Systems;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// View > Layers, as the Windows app's MainForm.Layers.cs: the running core's layer switches (one slot per layer, filled when the
// menu opens), the layer in front, the priority options, "Reset all", and the running system's sprite limit. The layer hotkeys
// (Hotkey.ToggleLayer1-8, ResetLayers) are AppCommands.RunHotkey's.
static partial class AppMenus
{
    /// <summary>Slots for the layers and the options: more than any core has (the Super NES and the GBA have 11 layers).</summary>
    const int LayerSlots = 16, OptionSlots = 8;

    static MenuNode LayersMenu(AppCommands c)
    {
        var host = c.Session.Host;
        ILayerControl? Lc() => host.IsLoaded ? LayerSettings.Of(host.Core) : null;
        LayerView View() => Lc()?.LayerView ?? default;
        string? Key(Hotkey h) { string t = c.Session.Map.HotkeyText(h); return t.Length > 0 ? t : null; }
        string Suffix() => host.LayersLocked is { } why ? " - " + why : "";
        bool Free() => host.LayersLocked == null;
        int Layers() => Lc()?.LayerSwitches.Count ?? 0;
        int Options() => Lc()?.PriorityOptions.Count ?? 0;
        string LayerName(int i) => Lc() is { } l && i < l.LayerSwitches.Count ? l.LayerSwitches[i] : "";
        void Change(Func<LayerView, LayerView> f)
        {
            string? why;
            lock (host.EmuLock) why = host.Layers.Set(host.Core, f(host.Layers.For(host.Core)));
            if (why != null) c.Ui.Status("Layers: " + why);
        }

        var menu = new MenuNode { Text = "_Layers", StaysOpen = true }; // switch layers one after another, watching the game
        menu.Items.Add(new MenuNode { Label = () => host.IsLoaded ? "No layer switches for this system" : "(no game)", Visible = () => Lc() == null, Enabled = () => false });
        for (int i = 0; i < LayerSlots; i++)
        {
            int layer = i;
            menu.Items.Add(new MenuNode { Label = () => LayerName(layer) + Suffix(), Visible = () => layer < Layers(), Enabled = Free,
                Checked = () => !View().Hides(layer), Click = () => Change(v => v.WithLayer(layer, v.Hides(layer))),
                Shortcut = layer < 8 ? () => Key(Hotkey.ToggleLayer1 + layer) : null });
        }
        var front = new MenuNode { Label = () => "_In front" + Suffix(), Visible = () => (Lc()?.OnTopLayers ?? 0) != 0, Enabled = Free };
        front.Items.Add(new MenuNode { Text = "The console's order", Checked = () => View().OnTop < 0, Click = () => Change(v => v with { OnTop = -1 }) });
        for (int i = 0; i < LayerSlots; i++)
        {
            int layer = i;
            front.Items.Add(new MenuNode { Label = () => LayerName(layer), Visible = () => ((Lc()?.OnTopLayers ?? 0) >> layer & 1) != 0,
                Checked = () => View().OnTop == layer, Click = () => Change(v => v with { OnTop = layer }) });
        }
        menu.Items.Add(front);
        for (int i = 0; i < OptionSlots; i++)
        {
            int option = i;
            menu.Items.Add(new MenuNode { Label = () => (Lc() is { } l && option < l.PriorityOptions.Count ? l.PriorityOptions[option] : "") + Suffix(),
                Visible = () => option < Options(), Enabled = Free, Checked = () => View().Has(option), Click = () => Change(v => v.WithOption(option, !v.Has(option))) });
        }
        menu.Items.Add(new MenuNode { Text = "_Reset all", Visible = () => Lc() != null, Enabled = () => Free() && !View().IsDefault, Click = () => Change(_ => LayerView.Default),
            Shortcut = () => Key(Hotkey.ResetLayers) });
        menu.Items.Add(MenuNode.Separator());
        // the running system's sprite limit: the NES's own setting, or its family's enhancement
        EnhancementFamily Family() => host.IsLoaded && !host.NesActive ? EnhancementSet.FamilyOf(host.Core.System) : EnhancementFamily.None;
        bool Offered() => !host.IsLoaded || host.NesActive
            || (Family() != EnhancementFamily.None && (EnhancementSet.OfferedBy(Family()) & EnhancementKinds.NoSpriteLimit) != 0);
        // the NES's changes the picture only (its overflow flag still counts 8); the other systems' enhancement is greyed out in
        // netplay and movies, as in their own menus
        bool SpritesFree() => Family() == EnhancementFamily.None || (!host.NetplayActive && !host.Movies.Active);
        menu.Items.Add(new MenuNode
        {
            Label = () => "Remove sprite _limit (less flicker)" + (SpritesFree() ? "" : " - off in netplay and movies"),
            Visible = Offered,
            Enabled = SpritesFree,
            Checked = () => Family() is var f && f != EnhancementFamily.None ? host.EnhancementSettings[f].NoSpriteLimit : c.Session.Settings.RemoveSpriteLimit,
            Click = () =>
            {
                var f = Family();
                if (f == EnhancementFamily.None) c.Set(x => x.RemoveSpriteLimit = !x.RemoveSpriteLimit, (h, x) => h.RemoveSpriteLimit = x.RemoveSpriteLimit);
                else SetEnhancements(c, f, host.EnhancementSettings[f] with { NoSpriteLimit = !host.EnhancementSettings[f].NoSpriteLimit });
            },
        });
        return menu;
    }
}
