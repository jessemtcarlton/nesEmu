using NesCore.Systems;

namespace NesAndroid;

/// <summary>The menu's Layers section, as the desktop's View > Layers: a switch per layer of the running core
/// (NesCore.Systems.ILayerControl), the layer in front, the priority options, "Reset all" and the running system's sprite limit
/// (the NES's own setting or its family's enhancement). Only while a game whose core has layer switches runs; the switches are
/// off in netplay, movies and hardcore mode (the caption says which).</summary>
public partial class MainActivity
{
    void BuildLayerRows()
    {
        if (!_host.IsLoaded || LayerSettings.Of(_host.Core) is not { } lc) return;
        Section(MenuScope.Layers);
        var layers = lc.LayerSwitches;
        var options = lc.PriorityOptions;
        uint topMask = lc.OnTopLayers;
        LayerView Now() { lock (_host.EmuLock) return _host.Layers.For(_host.Core); }
        bool Free() => _host.LayersLocked == null;
        void Change(Func<LayerView, LayerView> f)
        {
            string? why;
            lock (_host.EmuLock) why = _host.Layers.Set(_host.Core, f(_host.Layers.For(_host.Core)));
            if (why != null) Toast.MakeText(this, "Layers: " + why, ToastLength.Short)!.Show();
        }
        for (int i = 0; i < layers.Count; i++)
        {
            int layer = i;
            Toggle(layers[i], () => !Now().Hides(layer), on => Change(v => v.WithLayer(layer, on)), Free, help: "Shows or hides this layer in the picture.");
        }
        if (topMask != 0)
        {
            var tops = new List<int> { -1 };
            for (int i = 0; i < layers.Count; i++) if ((topMask >> i & 1) != 0) tops.Add(i);
            var names = tops.Select(t => t < 0 ? "Console's order" : layers[t]).ToArray();
            Choice("In front", names, () => tops.IndexOf(Now().OnTop), i => Change(v => v with { OnTop = tops[Math.Clamp(i, 0, tops.Count - 1)] }), Free,
                perRow: 3, help: "Draws one layer in front of all others, whatever the game's priorities.");
        }
        for (int i = 0; i < options.Count; i++)
        {
            int option = i;
            Toggle(options[i], () => Now().Has(option), on => Change(v => v.WithOption(option, on)), Free, help: "A priority rule of the console changed for the picture only.");
        }
        Row(PanelButton("Reset all", () => { Change(_ => LayerView.Default); RefreshPanel(); }, () => Free() && !Now().IsDefault));
        Caption(() => _host.LayersLocked is { } why ? "Layer switches " + why + "." : "Only the picture changes; the game runs as on the console. Not saved.");
        // the running system's sprite limit: the NES's changes the picture only (its overflow flag still counts 8); the other
        // systems' enhancement is greyed out in netplay and movies, as in their own sections
        bool SpritesFree() => !_host.NetplayActive && !_host.Movies.Active;
        const string spriteHelp = "Draws every sprite past the console's limit: less flicker. Only the picture changes.";
        if (_host.NesActive)
            Toggle("Remove sprite limit (less flicker)", () => _host.RemoveSpriteLimit, SetRemoveSpriteLimit, help: spriteHelp);
        else if (EnhancementSet.FamilyOf(_host.Core.System) is var family && family != EnhancementFamily.None
            && (EnhancementSet.OfferedBy(family) & EnhancementKinds.NoSpriteLimit) != 0)
            Toggle("Remove sprite limit (less flicker)", () => _host.EnhancementSettings[family].NoSpriteLimit,
                v => SetEnhancements(family, _host.EnhancementSettings[family] with { NoSpriteLimit = v }), SpritesFree, help: spriteHelp);
    }
}
