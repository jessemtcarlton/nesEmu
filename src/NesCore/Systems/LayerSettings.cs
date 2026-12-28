namespace NesCore.Systems;

/// <summary>
/// The layer switches the user chose (View > Layers, the Android menu's Layers section, Lua's <c>layers.*</c>), one
/// <see cref="LayerView"/> per layer list so that each system keeps its own for the session. Not saved: a hidden layer left on by
/// mistake would look like a broken game the next day. The host calls <see cref="BeforeFrames"/> before every pass of frames:
/// the running core gets the chosen view, or the real console's while netplay, a movie (recording or playing) or
/// RetroAchievements hardcore mode runs (<see cref="Locked"/> says which); the choice comes back when that ends. Safe from any
/// thread (a lock of its own); the methods that take a core call it, so they run where the core may be touched (the emulation
/// thread, or under the host's emulation lock).
/// </summary>
public sealed class LayerSettings
{
    readonly Dictionary<string, LayerView> _views = new(StringComparer.Ordinal);
    readonly Lock _lk = new();
    volatile string? _locked;

    /// <summary>Why the switches are off now, or null when they may be used. Set by <see cref="BeforeFrames"/>.</summary>
    public string? Locked => _locked;

    /// <summary>The layer control of <paramref name="core"/> (a plugin platform's inner core too), or null when it has none.</summary>
    public static ILayerControl? Of(IConsoleCore? core) => core switch
    {
        ILayerControl l => l,
        PluginConsoleCore p => p.Inner as ILayerControl,
        _ => null,
    };

    /// <summary>The reason the switches are off for the given session state, or null: netplay, a movie or the TAS editor,
    /// hardcore mode (in that order).</summary>
    public static string? LockReason(bool netplay, bool movie, bool hardcore) =>
        netplay ? "off in netplay" : movie ? "off while a movie records or plays" : hardcore ? "off in hardcore mode" : null;

    // the last key made, by the lists' identity (the cores hand out the same arrays): BeforeFrames runs every frame
    IReadOnlyList<string>? _keyLayers, _keyOptions;
    string _key = "";

    string Key(ILayerControl c)
    {
        var layers = c.LayerSwitches;
        var options = c.PriorityOptions;
        lock (_lk)
        {
            if (!ReferenceEquals(layers, _keyLayers) || !ReferenceEquals(options, _keyOptions))
            {
                _key = string.Join('\n', layers) + "\n\n" + string.Join('\n', options);
                _keyLayers = layers;
                _keyOptions = options;
            }
            return _key;
        }
    }

    /// <summary>The view chosen for <paramref name="core"/>'s layers (the default when none was chosen or the core has none).</summary>
    public LayerView For(IConsoleCore? core)
    {
        if (Of(core) is not { } c) return LayerView.Default;
        string key = Key(c);
        lock (_lk) return _views.TryGetValue(key, out var v) ? v : LayerView.Default;
    }

    /// <summary>Before a pass of frames: <paramref name="core"/> gets the chosen view, or the default while
    /// <paramref name="lockReason"/> is not null. Cheap when nothing changes.</summary>
    public void BeforeFrames(IConsoleCore? core, string? lockReason)
    {
        _locked = lockReason;
        if (Of(core) is not { } c) return;
        var v = lockReason != null || !(core?.IsLoaded ?? false) ? LayerView.Default : For(core);
        if (c.LayerView != v) c.LayerView = v;
    }

    /// <summary>Sets the view for <paramref name="core"/>'s layers and gives it to the core now. Returns the reason when it is
    /// refused (the switches are <see cref="Locked"/>, or the core has no layers).</summary>
    public string? Set(IConsoleCore? core, LayerView view)
    {
        if (Locked != null) return Locked;
        if (Of(core) is not { } c) return "this system has no layer switches";
        view = view.Within(c.LayerSwitches.Count, c.PriorityOptions.Count, c.OnTopLayers);
        string key = Key(c);
        lock (_lk)
        {
            if (view.IsDefault) _views.Remove(key);
            else _views[key] = view;
        }
        c.LayerView = view;
        return null;
    }

    /// <summary>Shows or hides the layer named <paramref name="name"/> (case ignored). Returns the reason when refused.</summary>
    public string? SetLayer(IConsoleCore? core, string name, bool shown)
    {
        if (Of(core) is not { } c) return "this system has no layer switches";
        int i = IndexOf(c.LayerSwitches, name);
        return i < 0 ? "no layer named \"" + name + "\" (layers.list() names them)" : Set(core, For(core).WithLayer(i, shown));
    }

    /// <summary>Turns the priority option named <paramref name="name"/> (case ignored) on or off. Returns the reason when refused.</summary>
    public string? SetOption(IConsoleCore? core, string name, bool on)
    {
        if (Of(core) is not { } c) return "this system has no layer switches";
        int i = IndexOf(c.PriorityOptions, name);
        return i < 0 ? "no priority option named \"" + name + "\" (layers.options() names them)" : Set(core, For(core).WithOption(i, on));
    }

    /// <summary>Forces the layer named <paramref name="name"/> (case ignored) in front of the others, or none when null. Returns
    /// the reason when refused.</summary>
    public string? SetOnTop(IConsoleCore? core, string? name)
    {
        if (Of(core) is not { } c) return "this system has no layer switches";
        if (name == null) return Set(core, For(core) with { OnTop = -1 });
        int i = IndexOf(c.LayerSwitches, name);
        if (i < 0) return "no layer named \"" + name + "\" (layers.list() names them)";
        if ((c.OnTopLayers >> i & 1) == 0) return "\"" + c.LayerSwitches[i] + "\" cannot be put in front";
        return Set(core, For(core) with { OnTop = i });
    }

    /// <summary>Every layer shown and every option off for <paramref name="core"/>'s layers ("Reset all").</summary>
    public string? Reset(IConsoleCore? core) => Set(core, LayerView.Default);

    /// <summary>The layer hotkeys: shows layer <paramref name="layer"/> (0-based, in View > Layers' order) if it is hidden, else
    /// hides it. Returns the text for the status line: what changed, or why nothing did.</summary>
    public string Toggle(IConsoleCore? core, int layer)
    {
        if (Of(core) is not { } c) return "Layers: this system has no layer switches";
        var names = c.LayerSwitches;
        if ((uint)layer >= (uint)names.Count) return $"Layers: no layer {layer + 1} on this system (it has {names.Count})";
        bool show = For(core).Hides(layer);
        return "Layers: " + (Set(core, For(core).WithLayer(layer, show)) ?? names[layer] + (show ? " shown" : " hidden"));
    }

    /// <summary>The "Reset all" hotkey: <see cref="Reset"/>, with the text for the status line.</summary>
    public string ResetAll(IConsoleCore? core) =>
        "Layers: " + (Of(core) == null ? "this system has no layer switches" : Reset(core) ?? "every layer shown, in the console's order");

    /// <summary>The index of <paramref name="name"/> in <paramref name="names"/>, case ignored, or -1.</summary>
    public static int IndexOf(IReadOnlyList<string> names, string name)
    {
        ArgumentNullException.ThrowIfNull(names);
        for (int i = 0; i < names.Count; i++) if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }
}
