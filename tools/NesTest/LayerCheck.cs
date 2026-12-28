using System.Globalization;
using System.Text.Json.Nodes;
using NesCore.Systems;

/// <summary>
/// The sweeps' hidden-layer check: turns a core's layer report (<see cref="ILayerStats"/>) on for every <see cref="Every"/>th
/// frame, adds the frames up and names what looks wrong:
/// <list type="bullet">
/// <item><c>hidden-layer</c>: a sprite layer (not a part the hardware puts behind) with substantial opaque content (at least <see cref="SubstantialShare"/> of the picture)
/// that the picture hides almost entirely (under <see cref="HiddenShown"/> of its pixels shown) in most of the frames where it
/// draws that much, and draws that much in a fair part of the run.</item>
/// <item><c>cutout</c>: sprites the hardware puts in front whose pixels show a layer from behind (sprite-shaped holes) for at
/// least half of their pixels, in most of the frames that have such sprites.</item>
/// <item><c>layer-missing</c>: a background layer switched on in nearly every sampled frame that never draws a pixel while the other
/// layers draw a picture and a tenth of the screen or more shows the backdrop.</item>
/// </list>
/// It also keeps, per rarely used mode the core names (<see cref="LayerStats.Mode(string)"/>), the sampled frames it was in
/// effect, the first one, and the layers' shown share and the holes while it was. Thresholds are tuned on the No-Intro sets so
/// false positives are rare; the ones left are listed in docs/site/layercheck.md. A flag looked at by eye and shown to be the
/// game's own picture is listed in <see cref="Explained"/>: a sweep that names its game (<see cref="Title"/>) no longer reports it.
/// </summary>
sealed class LayerCheck
{
    /// <summary>Sampled frames: one in this many, the 4th, 8th, ... of the run, so the baselines' frames 600, 1800 and 3000 are
    /// among them and their pictures are the ones the report was on for.</summary>
    public const int Every = 4;
    /// <summary>A layer's frame counts as substantial at this share of the picture's pixels.</summary>
    const double SubstantialShare = 0.01;
    /// <summary>A substantial frame counts as hidden when less than this share of the layer's pixels reached the screen.</summary>
    const double HiddenShown = 0.10;
    /// <summary>hidden-layer: hidden in at least this share of the layer's substantial frames ...</summary>
    const double HiddenFrames = 0.75;
    /// <summary>... which are at least this share of the sampled frames.</summary>
    const double SubstantialFrames = 0.25;
    /// <summary>cutout: a frame with at least this many front sprite pixels counts ...</summary>
    const int FrontMin = 64;
    /// <summary>... and is holed when at least this share of them show a layer from behind ...</summary>
    const double HoleShare = 0.5;
    /// <summary>... in at least this share of those frames (and at least <see cref="MinFrames"/> of them).</summary>
    const double HoledFrames = 0.5;
    const int MinFrames = 10;
    /// <summary>layer-missing needs this share of the picture or more left to the backdrop in half the sampled frames: an empty
    /// layer under full-screen layers (a text layer kept on, a mask) changes nothing on screen.</summary>
    const double BareShare = 0.10;

    /// <summary>The core, held weakly: a sweep keeps every game's check to the end for its report, and a strong reference kept
    /// every game's console alive with it (the Super NES sweep of the whole set ran out of memory and stalled after about 300
    /// games). The caller holds the core while it runs.</summary>
    readonly WeakReference<ILayerStats> _core;
    readonly LayerStats _s;
    int _frame, _sampled, _pictured, _bare;
    readonly int[] _on, _substantial, _hidden;
    readonly long[] _drawn, _shown;
    int _frontFrames, _holedFrames;
    long _front, _holes;
    readonly Dictionary<string, ModeUse> _modes = new(StringComparer.Ordinal);

    /// <summary>One mode's use in a run.</summary>
    internal sealed class ModeUse
    {
        public int Frames, First = -1;
        public long[] Drawn = [], Shown = [];
        public long Front, Holes;
    }

    LayerCheck(ILayerStats core)
    {
        _core = new WeakReference<ILayerStats>(core);
        _s = new LayerStats(core.LayerNames);
        int n = core.LayerNames.Count;
        _on = new int[n]; _substantial = new int[n]; _hidden = new int[n];
        _drawn = new long[n]; _shown = new long[n];
    }

    /// <summary>Flags looked at by eye and shown to be the game's own picture, by No-Intro title (the file name without its
    /// extension): the flags and why (the evidence is in docs/site/layercheck.md, "Triage"). Only the exact title and the exact
    /// flags are passed over, so another dump, another game or another flag of the same game is still reported.</summary>
    internal static readonly Dictionary<string, (string[] Flags, string Why)> Explained = new(StringComparer.Ordinal)
    {
        ["Daikaijuu Monogatari (Japan) (Rev 1)"] = (["layer-missing: BG3"], "BG3 is the text layer, a blank tile in every map entry until the first text box (after 30 s with the sweep's buttons; it draws in a 150 s run)"),
        ["Elfaria II - The Quest of the Meld (Japan)"] = (["layer-missing: BG3"], "BG3 is the text layer; no text box opens in the first 30 s"),
        ["Genghis Khan II - Clan of the Gray Wolf (USA)"] = (["layer-missing: BG3"], "BG3's map and tiles are empty on the logos and title; it draws the game's text in a 150 s run"),
        ["Mario Paint (Japan, USA) (En)"] = (["layer-missing: BG1", "layer-missing: BG2"], "the title's letters are sprites on the backdrop; the game waits for the mouse, and BG1 and BG2 are on and empty"),
        ["Paladin's Quest (USA)"] = (["layer-missing: BG1", "layer-missing: BG2"], "the title, menu and intro text are BG3 only; BG1 and BG2 have no map entries and no tile data until the game starts, then draw the world"),
        ["Shiroi Ring e - Twinkle Little Star (Japan)"] = (["layer-missing: BG1", "layer-missing: BG3"], "BG1 (sub screen) has no tile data; BG3 is a text canvas of blank tiles until the menu at frame 1830, just after the 30 s"),
        ["Spanky's Quest (USA)"] = (["layer-missing: BG3"], "BG3's map is blank on the title; it draws in the game (150 s run)"),
        ["Super Back to the Future Part II (Japan)"] = (["layer-missing: BG2"], "the game switches every layer on (also the empty OBJ priorities 1 and 2); logos and title are complete"),
        ["Tintin - Prisoners of the Sun (Europe) (En,Fr,De,Es)"] = (["layer-missing: BG1"], "the language menu (flags) is BG2; BG1's map is blank until a language is chosen, then it draws"),
        ["Wizardry V - Heart of the Maelstrom (USA)"] = (["hidden-layer: OBJ (priority 3)"], "the castle picture is sprites; the game covers it with an opaque full-screen BG3 window of priority tiles in mode 1 with BG3 on top ($2105 bit 3), which the hardware puts in front of every sprite"),
        ["Yadamon - Wonderland Dreams (Japan)"] = (["layer-missing: BG3"], "the title waits for the hand pointer to be moved and pressed; BG3 is a text canvas of blank tiles until the file screen, which it draws"),
        ["Mikeneko Holmes no Kishidou (Japan)"] = (["layer-missing: BG"], "the game draws its scenes and text in the window; the BG shows only colour 0"),
        ["Bakukyuu Renpatsu!! Super B-Daman - Gekitan! Rising Valkyrie!! (Japan) (SGB Enhanced) (GB Compatible)"] = (["layer-missing: BG"], "the portrait and name entry are in the window and sprites; the BG shows only colour 0 in the first 30 s"),
        ["Back to Stone (USA) (En,Fr)"] = (["layer-missing: BG1", "layer-missing: BG3"], "BG1's map names only blank tiles; BG3's tiles start below the 160 lines shown (row 20 on), so neither draws in the first 30 s"),
        ["Classic NES Series - Bomberman (USA, Europe)"] = (["layer-missing: BG0", "layer-missing: BG2"], "BG2's tiles start below the 160 lines shown (row 20 on); the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Classic NES Series - Castlevania (USA)"] = (["layer-missing: BG0"], "the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Classic NES Series - Donkey Kong (USA, Europe)"] = (["layer-missing: BG0"], "the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Classic NES Series - Dr. Mario (USA, Europe)"] = (["layer-missing: BG0"], "the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Classic NES Series - Excitebike (USA, Europe)"] = (["layer-missing: BG0"], "the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Classic NES Series - Ice Climber (USA, Europe)"] = (["layer-missing: BG0"], "the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Classic NES Series - Metroid (USA, Europe)"] = (["layer-missing: BG0"], "the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Classic NES Series - Pac-Man (USA, Europe)"] = (["layer-missing: BG0"], "the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Classic NES Series - Super Mario Bros. (USA, Europe)"] = (["layer-missing: BG0"], "the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Classic NES Series - The Legend of Zelda (USA, Europe)"] = (["layer-missing: BG0"], "the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Classic NES Series - Xevious (USA, Europe)"] = (["layer-missing: BG0"], "the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Classic NES Series - Zelda II - The Adventure of Link (USA, Europe)"] = (["layer-missing: BG0"], "the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Famicom Mini 08 - Mappy (Japan) (En)"] = (["layer-missing: BG0"], "the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Famicom Mini 11 - Mario Bros. (Japan)"] = (["layer-missing: BG0"], "the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Famicom Mini 12 - Clu Clu Land (Japan)"] = (["layer-missing: BG0"], "the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Famicom Mini 13 - Balloon Fight (Japan)"] = (["layer-missing: BG0"], "the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Famicom Mini 14 - Wrecking Crew (Japan)"] = (["layer-missing: BG0"], "the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Famicom Mini 16 - Dig Dug (Japan)"] = (["layer-missing: BG0"], "the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Famicom Mini 17 - Takahashi Meijin no Bouken-jima (Japan)"] = (["layer-missing: BG0"], "the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Famicom Mini 18 - Makaimura (Japan)"] = (["layer-missing: BG0"], "the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Famicom Mini 21 - Super Mario Bros. 2 (Japan)"] = (["layer-missing: BG0"], "the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Famicom Mini 22 - Nazo no Murasame Jou (Japan)"] = (["layer-missing: BG0"], "the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Famicom Mini 24 - Hikari Shinwa - Palthena no Kagami (Japan)"] = (["layer-missing: BG0"], "the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Famicom Mini 27 - Famicom Tantei Club - Kieta Koukeisha - Zen, Kouhen (Japan)"] = (["layer-missing: BG0"], "the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Famicom Mini 28 - Famicom Tantei Club Part II - Ushiro ni Tatsu Shoujo - Zen, Kouhen (Japan)"] = (["layer-missing: BG0"], "the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Famicom Mini 30 - SD Gundam World - Gachapon Senshi Scramble Wars (Japan)"] = (["layer-missing: BG0"], "the NES picture is BG3 (256 colours); BG0 holds the game's tiles in a 256x512 map scrolled onto its blank part (Bomberman and Metroid looked at: BG0 at VOFS 192 over blank rows), so it draws nothing"),
        ["Mario Tennis - Power Tour (USA, Australia) (En,Fr,De,Es,It)"] = (["layer-missing: BG0", "layer-missing: BG2"], "the logos and title in the first 30 s are sprites; BG0 and BG2 name only one blank tile"),
        ["Megaman - Battle Network 4 - Blue Moon (USA)"] = (["layer-missing: BG0"], "BG0 is the text layer: one blank tile in all 1024 map entries until the first text box, at about 45 s with the sweep's buttons (30 s with the default script)"),
        ["Megaman - Battle Network 4 - Red Sun (USA)"] = (["layer-missing: BG0"], "BG0 is the text layer: one blank tile in all 1024 map entries until the first text box, at about 45 s with the sweep's buttons (30 s with the default script)"),
        ["Samurai Evolution - Oukoku Geist (Japan)"] = (["layer-missing: BG1"], "BG1 names one blank tile in all 1024 map entries for the first 30 s"),
        ["Touhai Densetsu Akagi - Yami ni Mai Orita Tensai (Japan)"] = (["layer-missing: BG0"], "BG0 names one blank tile in all 1024 map entries for the first 30 s"),
        ["Wizardry Summoner (Japan) (Rev 1)"] = (["layer-missing: BG2", "layer-missing: BG3"], "BG2 and BG3 name one blank tile in all 1024 map entries for the first 30 s"),
    };

    /// <summary>The game's No-Intro title, set by a sweep: flags of <see cref="Explained"/> for it are passed over. Null (the
    /// baselines, the tests) reports every flag.</summary>
    public string? Title { get; set; }

    /// <summary>Set by `compat --no-layers`: <see cref="For"/> gives null, so a run is as fast as one without the check.</summary>
    public static bool Disabled;

    /// <summary>The check for a core that reports its layers, else null.</summary>
    public static LayerCheck? For(object? core) => Disabled ? null : Source(core) is { } l ? new LayerCheck(l) : null;

    /// <summary>The layer report of a core, or of the platform core inside a registry platform's wrapper; null when it has none.</summary>
    public static ILayerStats? Source(object? core) => core switch
    {
        ILayerStats l => l,
        PluginConsoleCore p => p.Inner as ILayerStats,
        _ => null,
    };

    /// <summary>The layer names.</summary>
    public IReadOnlyList<string> Names => _s.Layers;
    /// <summary>Sampled frames so far.</summary>
    public int Sampled => _sampled;
    /// <summary>Modes seen, by name.</summary>
    internal IReadOnlyDictionary<string, ModeUse> Modes => _modes;

    /// <summary>Before a frame: the report on for sampled frames, off otherwise.</summary>
    public void Before()
    {
        if (_core.TryGetTarget(out var core)) core.Layers = IsSampled(_frame) ? _s : null;
    }

    /// <summary>Whether the frame with this 0-based index is sampled: the (index + 1)th frame is a multiple of <see cref="Every"/>.</summary>
    static bool IsSampled(int index) => (index + 1) % Every == 0;

    /// <summary>After the frame: adds a sampled frame's counts.</summary>
    public void After()
    {
        bool sampled = IsSampled(_frame);
        _frame++;
        if (!sampled) return;
        if (_core.TryGetTarget(out var core)) core.Layers = null;
        var s = _s;
        if (s.Lines == 0) { s.Clear(); return; } // nothing drawn this frame (display off, a lag frame without a picture)
        _sampled++;
        int n = _on.Length;
        double big = Math.Max(64, s.Pixels * SubstantialShare);
        bool pictured = false;
        for (int i = 0; i < n; i++)
        {
            if (s.EnabledLines[i] > 0) _on[i]++;
            _drawn[i] += s.Drawn[i]; _shown[i] += s.Shown[i];
            if (s.Drawn[i] >= big)
            {
                pictured = true;
                _substantial[i]++;
                if (s.Shown[i] < s.Drawn[i] * HiddenShown) _hidden[i]++;
            }
        }
        if (pictured) _pictured++;
        long shownAll = 0;
        for (int i = 0; i < n; i++) shownAll += s.Shown[i];
        if (s.Pixels - shownAll >= s.Pixels * BareShare) _bare++; // a tenth of the picture or more is backdrop: a missing layer would show
        _front += s.Front; _holes += s.Holes;
        if (s.Front >= FrontMin)
        {
            _frontFrames++;
            if (s.Holes >= s.Front * HoleShare) _holedFrames++;
        }
        for (int m = 0; m < s.ModeCount; m++)
        {
            if (s.ModeLines(m) == 0) continue;
            string name = s.ModeName(m);
            if (!_modes.TryGetValue(name, out var u)) _modes[name] = u = new ModeUse { First = _frame - 1, Drawn = new long[n], Shown = new long[n] };
            u.Frames++;
            for (int i = 0; i < n; i++) { u.Drawn[i] += s.Drawn[i]; u.Shown[i] += s.Shown[i]; }
            u.Front += s.Front; u.Holes += s.Holes;
        }
        s.Clear();
    }

    /// <summary>The flags of the run so far ("hidden-layer: VDC1 sprites", "cutout", "layer-missing: BG3"), worst first, without
    /// the ones <see cref="Explained"/> lists for <see cref="Title"/>.</summary>
    public List<string> Flags() => Title != null && Explained.TryGetValue(Title, out var e) ? [.. AllFlags().Where(f => !e.Flags.Contains(f))] : AllFlags();

    /// <summary>The flags <see cref="Explained"/> passed over in this run (empty when none).</summary>
    public List<string> ExplainedFlags() => Title != null && Explained.TryGetValue(Title, out var e) ? [.. AllFlags().Where(e.Flags.Contains)] : [];

    /// <summary>Every flag of the run so far, worst first.</summary>
    List<string> AllFlags()
    {
        var f = new List<string>();
        if (_frontFrames >= MinFrames && _holedFrames >= _frontFrames * HoledFrames) f.Add("cutout");
        // only sprite layers: a background under another opaque background is how the hardware works (games leave pictures in a
        // covered plane), and a part the hardware puts behind on purpose ("sprites (behind BG)") is hidden by its job
        for (int i = 0; i < _on.Length; i++)
            if (Sprites(_s.Layers[i]) && !Behind(_s.Layers[i]) && _substantial[i] >= Math.Max(MinFrames, _sampled * SubstantialFrames) && _hidden[i] >= _substantial[i] * HiddenFrames)
                f.Add("hidden-layer: " + _s.Layers[i]);
        // a layer and its parts ("sprites", "sprites (behind BG)") share one switch: the group is missing when none of them draws.
        // Only backgrounds: games switch sprites on with nothing in them (title screens, adventure games), so an empty sprite layer
        // says nothing
        if (_sampled >= 2 * MinFrames && _pictured >= _sampled / 2 && _bare >= _sampled / 2)
            foreach (var g in Enumerable.Range(0, _on.Length).GroupBy(i => Group(_s.Layers[i])))
                if (!Sprites(g.Key) && g.Max(i => _on[i]) >= _sampled * 0.9 && g.Sum(i => _drawn[i]) == 0) f.Add("layer-missing: " + g.Key);
        return f;
    }

    /// <summary>A sprite layer: sprites, OBJ, players or objects, with or without a chip prefix or a part.</summary>
    static bool Sprites(string name)
    {
        string g = Group(name);
        return g.EndsWith("sprites", StringComparison.Ordinal) || g == "OBJ" || g == "players" || g == "objects";
    }

    /// <summary>A part the hardware draws behind another layer by choice: named "... (behind ...)", or the Super NES's sprite
    /// priorities 0-2 ("OBJ (priority 0)"), which backgrounds may cover by design.</summary>
    static bool Behind(string name) => name.Contains("(behind", StringComparison.Ordinal)
        || (name.Contains("(priority ", StringComparison.Ordinal) && !name.Contains("(priority 3)", StringComparison.Ordinal));

    /// <summary>The layer a part belongs to: the name before " (" ("sprites (behind BG)" is part of "sprites").</summary>
    static string Group(string name) => name.IndexOf(" (", StringComparison.Ordinal) is var k and > 0 ? name[..k] : name;

    /// <summary>The flags as one line for a baseline entry ("" for none).</summary>
    public string FlagText() => string.Join("; ", Flags());

    /// <summary>The kind of the worst flag ("cutout", "hidden-layer", "layer-missing"), or null.</summary>
    public static string? Kind(List<string> flags) => flags.Count == 0 ? null : flags[0].Split(':')[0];

    static double Pct(long part, long whole) => whole == 0 ? 0 : Math.Round(100.0 * part / whole, 1);

    /// <summary>The stats for the compatibility data: per layer that was ever on, the share of sampled frames it was on, its
    /// share of its pixels shown, and the frames it was substantial / hidden; the front sprite pixels and the holes.</summary>
    public JsonObject ToJson()
    {
        var layers = new JsonObject();
        for (int i = 0; i < _on.Length; i++)
        {
            if (_on[i] == 0 && _drawn[i] == 0) continue;
            layers[_s.Layers[i]] = new JsonObject
            {
                ["on"] = Pct(_on[i], _sampled),
                ["shown"] = Pct(_shown[i], _drawn[i]),
                ["drawn"] = _drawn[i],
                ["big"] = _substantial[i],
                ["hidden"] = _hidden[i],
            };
        }
        var o = new JsonObject { ["sampled"] = _sampled, ["layers"] = layers };
        o["pictured"] = _pictured;
        o["bare"] = _bare;
        if (_frontFrames > 0) { o["frontFrames"] = _frontFrames; o["holedFrames"] = _holedFrames; }
        if (_front > 0) o["holes"] = Pct(_holes, _front);
        var flags = Flags();
        if (flags.Count > 0) o["flags"] = new JsonArray(flags.Select(x => (JsonNode)x).ToArray());
        if (ExplainedFlags() is { Count: > 0 } known) o["explained"] = new JsonArray(known.Select(x => (JsonNode)x).ToArray());
        if (_modes.Count > 0) o["modes"] = new JsonArray(_modes.Keys.OrderBy(k => k, StringComparer.Ordinal).Select(k => (JsonNode)k).ToArray());
        return o;
    }

    /// <summary>One line for the console: the flags and the modes.</summary>
    public string Summary()
    {
        var flags = Flags();
        string s = flags.Count > 0 ? string.Join("; ", flags) : "";
        if (_modes.Count > 0) s = (s + " modes: " + string.Join(", ", _modes.Keys.OrderBy(k => k, StringComparer.Ordinal))).Trim();
        return s;
    }

    /// <summary>Per layer: name, share shown, frames substantial / hidden (for layertest and triage).</summary>
    public string Table()
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"sampled {_sampled}, front sprite pixels {_front}, holes {Pct(_holes, _front)}% ({_holedFrames}/{_frontFrames} frames)\n");
        for (int i = 0; i < _on.Length; i++)
            sb.Append(CultureInfo.InvariantCulture, $"  {_s.Layers[i],-26} on {_on[i],5}  drawn {_drawn[i],10}  shown {Pct(_shown[i], _drawn[i]),5}%  big {_substantial[i],5}  hidden {_hidden[i],5}\n");
        foreach (var (k, u) in _modes.OrderBy(p => p.Key, StringComparer.Ordinal))
            sb.Append(CultureInfo.InvariantCulture, $"  mode {k}: {u.Frames} frames from {u.First}, holes {Pct(u.Holes, u.Front)}%\n");
        return sb.ToString();
    }
}
