using System.Globalization;
using BeamRacer.Sdk;

namespace NesCore.Systems;

/// <summary>
/// The stored values of plugin platforms' settings (<see cref="SettingsSchema"/>), shared by both apps' settings files: per
/// platform id, per key, the value as a string; and per game (a platform id and the game's save name) the values the user set for
/// that game only. Values are checked against the schema when read: one that no longer fits (a choice the plugin dropped, a
/// number out of range) reads as the default.
/// </summary>
public sealed class PluginSettings
{
    /// <summary>The app's BIOS settings of a platform with a BIOS (Platforms adds them to its schema).</summary>
    public const string BiosMode = "bios.mode", BiosFile = "bios.file";

    /// <summary>Platform id → key → value.</summary>
    public Dictionary<string, Dictionary<string, string>> Values { get; set; } = new(StringComparer.Ordinal);

    /// <summary>"platform id|game" → key → value: the game's own values, which win over <see cref="Values"/>.</summary>
    public Dictionary<string, Dictionary<string, string>> PerGame { get; set; } = new(StringComparer.Ordinal);

    static string GameKey(PlatformEntry p, string game) => p.Id + "|" + game;

    static SettingDef? Def(PlatformEntry p, string key)
    {
        foreach (var d in p.Settings.Items) if (d.Key == key) return d;
        return null;
    }

    /// <summary>The value of a setting for a game (null: the platform-wide value): the game's own when it has one and the setting
    /// allows it, else the platform's, else the default.</summary>
    public string Get(PlatformEntry platform, string key, string? game = null)
    {
        ArgumentNullException.ThrowIfNull(platform);
        if (Def(platform, key) is not { } d) return "";
        if (game != null && d.PerGame && PerGame.TryGetValue(GameKey(platform, game), out var g) && g.TryGetValue(key, out var gv)) return Normalize(d, gv);
        return Values.TryGetValue(platform.Id, out var m) && m.TryGetValue(key, out var v) ? Normalize(d, v) : Normalize(d, null);
    }

    /// <summary>The game has its own value for the setting.</summary>
    public bool HasGameValue(PlatformEntry platform, string key, string game)
    {
        ArgumentNullException.ThrowIfNull(platform);
        return PerGame.TryGetValue(GameKey(platform, game), out var g) && g.ContainsKey(key);
    }

    /// <summary>Stores a value (normalised; <paramref name="game"/> non-null: for that game only, and a null value removes the
    /// game's own value). Returns the value stored.</summary>
    public string Set(PlatformEntry platform, string key, string? value, string? game = null)
    {
        ArgumentNullException.ThrowIfNull(platform);
        var d = Def(platform, key) ?? throw new ArgumentException($"Unknown setting {key}");
        if (game != null)
        {
            if (!d.PerGame) throw new ArgumentException($"Setting {key} cannot be set per game");
            string gk = GameKey(platform, game);
            if (value == null)
            {
                if (PerGame.TryGetValue(gk, out var old) && old.Remove(key) && old.Count == 0) PerGame.Remove(gk);
                return Get(platform, key);
            }
            if (!PerGame.TryGetValue(gk, out var g)) PerGame[gk] = g = new(StringComparer.Ordinal);
            return g[key] = Normalize(d, value);
        }
        if (!Values.TryGetValue(platform.Id, out var m)) Values[platform.Id] = m = new(StringComparer.Ordinal);
        return m[key] = Normalize(d, value);
    }

    /// <summary>The values a core gets (<see cref="LoadRequest.Settings"/>) for a game (null: platform-wide).</summary>
    public ISettingsView View(PlatformEntry platform, string? game = null)
    {
        ArgumentNullException.ThrowIfNull(platform);
        var snapshot = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var d in platform.Settings.Items) snapshot[d.Key] = Get(platform, d.Key, game);
        return new SnapshotView(snapshot);
    }

    /// <summary>A view of fixed values (tests, a netplay joiner's defaults).</summary>
    public static ISettingsView Defaults(PlatformEntry platform)
    {
        ArgumentNullException.ThrowIfNull(platform);
        return new SnapshotView(platform.Settings.Items.ToDictionary(d => d.Key, d => Normalize(d, null), StringComparer.Ordinal));
    }

    /// <summary>A value as the setting accepts it, or its default when it does not fit.</summary>
    public static string Normalize(SettingDef d, string? value)
    {
        ArgumentNullException.ThrowIfNull(d);
        if (value != null)
            switch (d.Kind)
            {
                case SettingKind.Bool:
                    if (value is "true" or "false") return value;
                    break;
                case SettingKind.Choice:
                    foreach (var c in d.Choices) if (c.Value == value) return value;
                    break;
                case SettingKind.Int:
                    if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i))
                        return Math.Clamp(i, d.Min, d.Max).ToString(CultureInfo.InvariantCulture);
                    break;
                case SettingKind.Colour:
                    if (value.Length == 7 && value[0] == '#' && uint.TryParse(value.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
                        return value.ToUpperInvariant();
                    break;
                default:
                    if (value.Length <= 1024 && value.IndexOfAny(['\0', '\n', '\r']) < 0) return value;
                    break;
            }
        return d.Kind switch
        {
            SettingKind.Bool => d.Default == "true" ? "true" : "false",
            SettingKind.Choice => d.Choices.Any(c => c.Value == d.Default) ? d.Default : d.Choices.Count > 0 ? d.Choices[0].Value : "",
            SettingKind.Int => Math.Clamp(int.TryParse(d.Default, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i) ? i : d.Min, d.Min, Math.Max(d.Min, d.Max)).ToString(CultureInfo.InvariantCulture),
            SettingKind.Colour => d.Default.Length == 7 && d.Default[0] == '#' ? d.Default.ToUpperInvariant() : "#000000",
            _ => d.Default ?? "",
        };
    }

    /// <summary>Fixed values for a core.</summary>
    sealed class SnapshotView(Dictionary<string, string> values) : ISettingsView
    {
        public string Get(string key) => values.TryGetValue(key, out var v) ? v : "";
        public bool GetBool(string key) => Get(key) == "true";
        public int GetInt(string key) => int.TryParse(Get(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int i) ? i : 0;
        public uint GetColour(string key)
        {
            var v = Get(key);
            return v.Length == 7 && uint.TryParse(v.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint c) ? 0xFF000000u | c : 0xFF000000u;
        }
    }
}
