using BeamRacer.Libretro;
using BeamRacer.Libretro.Abi;
using NesCore.Systems;

/// <summary>
/// A BeamRacer core driven directly (no libretro layer) the way <see cref="RetroCore"/> drives it: RetroPad bitmasks through
/// <see cref="PadMap"/>, sound converted to the same 16-bit samples. lrtest checks the exported core against this bit for bit;
/// lrcompare uses it as "our" side.
/// </summary>
sealed class LrOurs
{
    public IConsoleCore Core { get; }
    readonly PadMap[] _pads;
    readonly float[] _buf = new float[16384];
    public readonly List<short> Audio = [];
    public readonly uint[] Pads = new uint[8];
    public readonly HashSet<int> Keys = [];

    LrOurs(IConsoleCore core)
    {
        Core = core;
        _pads = [.. Enumerable.Range(0, Math.Min(core.Input.Ports.Count, 8)).Select(p => PadMap.For(core, p))];
    }

    /// <summary>The port maps (descriptor names).</summary>
    public IReadOnlyList<PadMap> PadMaps => _pads;

    /// <summary>Loads a game with the options' defaults (or <paramref name="options"/>) and firmware from <paramref name="systemDir"/>.</summary>
    public static LrOurs? Load(byte[] data, string fileName, string? systemDir, IReadOnlyDictionary<string, string>? options = null, string? path = null)
    {
        if (CoreFactory.SystemOf(data, fileName) is not { } sys) return null;
        var fam = CoreFactory.FamilyOf(sys)!;
        string Opt(string k) => options != null && options.TryGetValue(k, out var v) ? v : fam.Options.FirstOrDefault(o => o.Key == k)?.Default ?? "";
        byte[]? Fw(string n) => systemDir != null && File.Exists(Path.Combine(systemDir, n)) ? File.ReadAllBytes(Path.Combine(systemDir, n)) : null;
        return new LrOurs(CoreFactory.Load(sys, data, fileName, Opt, Fw, path));
    }

    public void RunFrame()
    {
        var frame = new InputFrame();
        var layout = Core.Input;
        for (int p = 0; p < _pads.Length; p++) layout.SetButtons(ref frame, p, _pads[p].Translate(Pads[p]));
        if (layout.Keyboard is { } kb)
            foreach (var key in kb.Keys)
                if (key.DefaultHosts.Any(h => RetroKeys.ToRetro(h) is var rk && rk != 0 && Keys.Contains(rk))) kb.Set(ref frame, key.Bit, true);
        Core.ApplyInput(frame);
        Core.RunFrame();
        bool stereo = Core.AudioChannels == 2;
        int n;
        while ((n = Core.ReadSamples(_buf)) > 0)
        {
            if (stereo) for (int i = 0; i < n; i++) Audio.Add(RetroCore.Pcm(_buf[i]));
            else for (int i = 0; i < n; i++) { short s = RetroCore.Pcm(_buf[i]); Audio.Add(s); Audio.Add(s); }
        }
    }

    public int Width => Core.FrameWidth;
    public int Height => Core.FrameHeight;
    public uint[] Frame => Core.FrameBuffer;
}
