namespace NesCore.Systems;

/// <summary>
/// A core whose picture can be shown with layers hidden, one layer forced in front, or the priority rules changed, as the old
/// emulators' layer switches did (View > Layers in the apps, <c>layers.*</c> in Lua). The change is made where the video chip
/// mixes its layers and touches only the picture: everything the game can read (sprite 0 hit, collision and overflow flags,
/// timing) and everything saved stays as the hardware has it. <see cref="LayerView"/> is a host setting, not console state: it is
/// not in save states, and the hosts set it before every pass of frames (<see cref="LayerSettings"/>), the default while netplay,
/// a movie or RetroAchievements hardcore mode runs. With the default view the renderers take their normal path (one test a line,
/// or a pixel where the chip draws pixel by pixel). Same threading as <see cref="IConsoleCore"/>.
/// </summary>
public interface ILayerControl
{
    /// <summary>The layers that can be hidden (bit i of <see cref="LayerView.Hidden"/>), in the console's own names, front to
    /// back where its order is fixed. Sprites come as one layer, or by priority group where the hardware has groups. Effects
    /// that are not a layer of their own (colour math, windows, blending) may be listed too: hiding one turns the effect off.
    /// The list may change when another game is loaded (a SuperGrafx game has a second chip, an MSX2 another VDP).</summary>
    IReadOnlyList<string> LayerSwitches { get; }

    /// <summary>The layers of <see cref="LayerSwitches"/> that can be forced in front of the others (<see cref="LayerView.OnTop"/>):
    /// bit i for layer i.</summary>
    uint OnTopLayers { get; }

    /// <summary>The priority options (bit i of <see cref="LayerView.Options"/>): ignoring the per-tile or per-sprite priority
    /// bits, reversing a fixed order and the like, in the console's own terms. May be empty.</summary>
    IReadOnlyList<string> PriorityOptions { get; }

    /// <summary>The view the core draws with; <see cref="LayerView.Default"/> is the real console. A view naming more layers or
    /// options than the core has is cut to what it has.</summary>
    LayerView LayerView { get; set; }
}
