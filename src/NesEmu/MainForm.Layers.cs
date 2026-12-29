using NesCore.Systems;

namespace NesEmu;

// View > Layers: the running system's layer switches (NesCore.Systems.ILayerControl, the user's choice in Host.Layers): a check
// box per layer, the layer drawn in front, the priority options, "Reset all", and the sprite limit of the running system (the
// NES's own setting, or its family's enhancement). The layer hotkeys (Hotkey.ToggleLayer1-8, ResetLayers) are MainForm.Input.cs's. Built each time the menu opens, from the running core's lists. Off in netplay,
// movies, the TAS editor and hardcore mode, where the picture must be the console's.
public sealed partial class MainForm
{
    ToolStripMenuItem BuildLayersMenu()
    {
        var menu = new ToolStripMenuItem("&Layers")
        {
            ToolTipText = "Hide backgrounds or sprites, or change their order. Only the picture changes.",
        };
        menu.DropDownItems.Add(new ToolStripMenuItem("(no game)") { Enabled = false }); // a drop-down needs an item to open
        menu.DropDownOpening += (_, _) => FillLayersMenu(menu);
        // stays open on a switch: the ticks follow the running core's view, copied onto the open lists (MenuStaysOpen.cs)
        return MenuStaysOpen.Apply(menu, () =>
        {
            using var fresh = new ToolStripMenuItem();
            FillLayersMenu(fresh);
            if (!MenuStaysOpen.CopyState(menu.DropDownItems, fresh.DropDownItems)) FillLayersMenu(menu);
        });
    }

    void FillLayersMenu(ToolStripMenuItem menu)
    {
        menu.DropDownItems.Clear();
        LayerView view;
        ILayerControl? lc;
        IReadOnlyList<string> layers, options;
        uint topMask;
        string? locked;
        lock (Host.EmuLock)
        {
            lc = Host.IsLoaded ? LayerSettings.Of(Host.Core) : null;
            view = lc?.LayerView ?? default;
            layers = lc?.LayerSwitches ?? [];
            options = lc?.PriorityOptions ?? [];
            topMask = lc?.OnTopLayers ?? 0;
            locked = Host.LayersLocked;
        }
        string suffix = locked == null ? "" : " - " + locked;
        if (lc == null)
        {
            menu.DropDownItems.Add(new ToolStripMenuItem(Host.IsLoaded ? "No layer switches for this system" : "(no game)") { Enabled = false });
        }
        else
        {
            for (int i = 0; i < layers.Count; i++)
            {
                int layer = i;
                var it = new ToolStripMenuItem(layers[i] + suffix, null, (_, _) => ChangeLayers(v => v.WithLayer(layer, v.Hides(layer))))
                {
                    Checked = !view.Hides(i),
                    Enabled = locked == null,
                    ToolTipText = "Shows or hides this layer in the picture.",
                    ShortcutKeyDisplayString = i < 8 ? _inputMap.HotkeyText(Hotkey.ToggleLayer1 + i) : null, // unbound: ""
                };
                menu.DropDownItems.Add(it);
            }
            if (topMask != 0)
            {
                var front = new ToolStripMenuItem("&In front" + suffix) { Enabled = locked == null, ToolTipText = "Draws one layer in front of all others, whatever the game's priorities." };
                front.DropDownItems.Add(new ToolStripMenuItem("The console's order", null, (_, _) => ChangeLayers(v => v with { OnTop = -1 })) { Checked = view.OnTop < 0 });
                for (int i = 0; i < layers.Count; i++)
                {
                    if ((topMask >> i & 1) == 0) continue;
                    int layer = i;
                    front.DropDownItems.Add(new ToolStripMenuItem(layers[i], null, (_, _) => ChangeLayers(v => v with { OnTop = layer })) { Checked = view.OnTop == i });
                }
                menu.DropDownItems.Add(new ToolStripSeparator());
                menu.DropDownItems.Add(front);
            }
            if (options.Count > 0) menu.DropDownItems.Add(new ToolStripSeparator());
            for (int i = 0; i < options.Count; i++)
            {
                int option = i;
                menu.DropDownItems.Add(new ToolStripMenuItem(options[i] + suffix, null, (_, _) => ChangeLayers(v => v.WithOption(option, !v.Has(option))))
                {
                    Checked = view.Has(i),
                    Enabled = locked == null,
                    ToolTipText = "A priority rule of the console changed for the picture only.",
                });
            }
            menu.DropDownItems.Add(new ToolStripSeparator());
            menu.DropDownItems.Add(new ToolStripMenuItem("&Reset all", null, (_, _) => ChangeLayers(_ => LayerView.Default))
            {
                Enabled = locked == null && !view.IsDefault,
                ToolTipText = "Shows every layer in the console's own order.",
                ShortcutKeyDisplayString = _inputMap.HotkeyText(Hotkey.ResetLayers),
            });
        }
        if (SpriteLimitItem() is { } sprites)
        {
            menu.DropDownItems.Add(new ToolStripSeparator());
            menu.DropDownItems.Add(sprites);
        }
    }

    /// <summary>Applies <paramref name="change"/> to the running core's view (under the emulation lock); a refusal goes to the status line.</summary>
    void ChangeLayers(Func<LayerView, LayerView> change)
    {
        string? why;
        lock (Host.EmuLock) why = Host.Layers.Set(Host.Core, change(Host.Layers.For(Host.Core)));
        if (why != null) _statusLabel.Text = "Layers: " + why;
    }

    /// <summary>The running system's sprite limit: the NES's own setting, or its family's enhancement; null where there is none.</summary>
    ToolStripMenuItem? SpriteLimitItem()
    {
        const string text = "Remove sprite &limit (less flicker)";
        const string tip = "Draws every sprite past the console's limit: less flicker. Only the picture changes.";
        if (!Host.IsLoaded || Host.NesActive)
        {
            // the NES's own setting changes the picture only (the overflow flag still counts 8), so netplay and movies keep it
            return new ToolStripMenuItem(text, null, (_, _) => Host.RemoveSpriteLimit = _settings.RemoveSpriteLimit = !_settings.RemoveSpriteLimit)
            {
                Checked = _settings.RemoveSpriteLimit, ToolTipText = tip,
            };
        }
        // the other systems' enhancement is greyed out in netplay and movies, as in their Emulation menus
        bool blocked = Host.NetplayActive || Host.Movies.Active;
        string label = text + (blocked ? " - off in netplay and movies" : "");
        var family = EnhancementSet.FamilyOf(Host.Core.System);
        if (family == EnhancementFamily.None || (EnhancementSet.OfferedBy(family) & EnhancementKinds.NoSpriteLimit) == 0) return null;
        var now = Host.EnhancementSettings[family];
        return new ToolStripMenuItem(label, null, (_, _) => SetEnhancements(family, Host.EnhancementSettings[family] with { NoSpriteLimit = !Host.EnhancementSettings[family].NoSpriteLimit }))
        {
            Checked = now.NoSpriteLimit, Enabled = !blocked, ToolTipText = tip,
        };
    }
}
