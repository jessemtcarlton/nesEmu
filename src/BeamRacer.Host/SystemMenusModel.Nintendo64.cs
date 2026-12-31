using N64Core;
using NesCore.Systems;

namespace NesEmu;

public sealed partial class SystemMenusModel
{
    public const string Nintendo64Text = "Nintendo &64";

    /// <summary>The save types of Settings &gt; Nintendo 64 (setting value, label).</summary>
    public static readonly (string Value, N64SaveType Type, string Label)[] N64SaveTypes =
    [
        ("auto", N64SaveType.Auto, "&Automatic (the game list)"), ("eeprom4k", N64SaveType.Eeprom4K, "EEPROM &4 Kbit"),
        ("eeprom16k", N64SaveType.Eeprom16K, "EEPROM &16 Kbit"), ("sram", N64SaveType.Sram, "&SRAM (32 KB)"), ("flash", N64SaveType.FlashRam, "&FlashRAM (128 KB)"),
    ];

    /// <summary>The paks of Settings &gt; Nintendo 64 (setting value, label).</summary>
    public static readonly (string Value, N64Pak Pak, string Label)[] N64PakChoices =
        [("controller", N64Pak.ControllerPak, "&Controller Pak"), ("rumble", N64Pak.RumblePak, "&Rumble Pak"), ("none", N64Pak.None, "&None")];

    /// <summary>The Nintendo 64 settings on the host (used at the next start of a game).</summary>
    static void ApplyN64(Settings s, EmulatorHost h)
    {
        h.N64SaveTypeSetting = N64SaveTypeOf(s.N64SaveType);
        h.N64ExpansionPakSetting = s.N64ExpansionPak;
        h.N64ControllersSetting = Math.Clamp(s.N64Controllers, 1, 4);
        for (int p = 0; p < 4; p++) h.N64PaksSetting[p] = N64PakOf(s.N64Paks is { } k && p < k.Length ? k[p] : p == 0 ? "controller" : "none");
    }

    /// <summary>A save type setting's value (unknown: automatic).</summary>
    public static N64SaveType N64SaveTypeOf(string? value)
    {
        foreach (var t in N64SaveTypes) if (t.Value == value) return t.Type;
        return N64SaveType.Auto;
    }

    /// <summary>A pak setting's value (unknown: none).</summary>
    public static N64Pak N64PakOf(string? value)
    {
        foreach (var t in N64PakChoices) if (t.Value == value) return t.Pak;
        return N64Pak.None;
    }

    /// <summary>Settings &gt; Nintendo 64: the save type, the Expansion Pak, the controllers and the pak in each. A change restarts
    /// a running Nintendo 64 game (the game finds them at power on); its saves are kept.</summary>
    public SettingsMenuItem Nintendo64()
    {
        bool running = _host.RunningSystem == ConsoleSystem.Nintendo64;
        void ChangedN64()
        {
            ApplyN64(_settings, _host);
            Changed(running);
        }
        var saves = new List<SettingsMenuItem>();
        foreach (var t in N64SaveTypes)
        {
            var v = t.Value;
            saves.Add(new SettingsMenuItem(t.Label, (_settings.N64SaveType ?? "auto") == v, true, () => { _settings.N64SaveType = v; ChangedN64(); }, Row: "n64-save"));
        }
        var count = new List<SettingsMenuItem>();
        for (int k = 1; k <= 4; k++)
        {
            int n = k;
            count.Add(new SettingsMenuItem($"&{n}", Math.Clamp(_settings.N64Controllers, 1, 4) == n, true, () => { _settings.N64Controllers = n; ChangedN64(); }, Row: "n64-controllers"));
        }
        var items = new List<SettingsMenuItem>
        {
            Menu("&Save type", saves, "The game list knows most games' chip; pick one for a game it does not know."),
            new SettingsMenuItem("&Expansion Pak (8 MB)", _settings.N64ExpansionPak, true, () => { _settings.N64ExpansionPak = !_settings.N64ExpansionPak; ChangedN64(); },
                Tip: "4 MB more memory. Some games need it; turn it off for the few that misbehave with it.", Row: "n64-expansion"),
            Menu("C&ontrollers plugged in", count, "How many controllers the games find."),
        };
        for (int p = 0; p < 4; p++)
        {
            int port = p;
            var paks = new List<SettingsMenuItem>();
            string now = _settings.N64Paks is { } k && port < k.Length ? k[port] : port == 0 ? "controller" : "none";
            foreach (var c in N64PakChoices)
            {
                var v = c.Value;
                paks.Add(new SettingsMenuItem(c.Label, now == v, true, () =>
                {
                    var arr = new string[4];
                    for (int i = 0; i < 4; i++) arr[i] = _settings.N64Paks is { } a && i < a.Length ? a[i] : i == 0 ? "controller" : "none";
                    arr[port] = v;
                    _settings.N64Paks = arr;
                    ChangedN64();
                }, Row: $"n64-pak{port + 1}"));
            }
            items.Add(Menu($"Pak in controller &{port + 1}", paks, "A Controller Pak keeps game saves (in the game's save file); a Rumble Pak shakes your controller."));
        }
        return Menu(Nintendo64Text, items);
    }
}
