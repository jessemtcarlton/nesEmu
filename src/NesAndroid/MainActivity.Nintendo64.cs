using N64Core;

namespace NesAndroid;

/// <summary>Settings > Nintendo 64: the save type, the Expansion Pak, the controllers plugged in and the pak in each (a change
/// restarts a running Nintendo 64 game: the game finds them at power on).</summary>
public partial class MainActivity
{
    const string PrefN64Save = "n64_save_type", PrefN64Expansion = "n64_expansion", PrefN64Controllers = "n64_controllers", PrefN64Pak = "n64_pak";

    static readonly N64SaveType[] N64SaveChoices = [N64SaveType.Auto, N64SaveType.Eeprom4K, N64SaveType.Eeprom16K, N64SaveType.Sram, N64SaveType.FlashRam];
    static readonly N64Pak[] N64PakChoices = [N64Pak.ControllerPak, N64Pak.RumblePak, N64Pak.None];

    void LoadN64Prefs()
    {
        _host.N64SaveTypeSetting = N64SaveChoices[Math.Clamp(Store.GetInt(PrefN64Save, 0), 0, N64SaveChoices.Length - 1)];
        _host.N64ExpansionPakSetting = Store.GetBoolean(PrefN64Expansion, true);
        _host.N64ControllersSetting = Math.Clamp(Store.GetInt(PrefN64Controllers, 4), 1, 4);
        for (int p = 0; p < 4; p++) _host.N64PaksSetting[p] = N64PakChoices[Math.Clamp(Store.GetInt(PrefN64Pak + (p + 1), p == 0 ? 0 : 2), 0, 2)];
    }

    void BindN64Rows()
    {
        Bind("n64-save", () => Choice(RL, ["Automatic (the game list)", "EEPROM 4 Kbit", "EEPROM 16 Kbit", "SRAM (32 KB)", "FlashRAM (128 KB)"],
            () => Array.IndexOf(N64SaveChoices, _host.N64SaveTypeSetting), i => { Store.Edit()!.PutInt(PrefN64Save, i)!.Apply(); N64Changed(); },
            help: "The game list knows most games' chip; pick one for a game it does not know."), [PrefN64Save]);
        Bind("n64-expansion", () => Toggle(RL, () => _host.N64ExpansionPakSetting, v => { Store.Edit()!.PutBoolean(PrefN64Expansion, v)!.Apply(); N64Changed(); },
            help: "4 MB more memory. Some games need it; turn it off for the few that misbehave with it."), [PrefN64Expansion]);
        Bind("n64-controllers", () => Choice(RL, ["1", "2", "3", "4"], () => _host.N64ControllersSetting - 1,
            i => { Store.Edit()!.PutInt(PrefN64Controllers, i + 1)!.Apply(); N64Changed(); }), [PrefN64Controllers]);
        // one Bind each, by its literal key (settingspages finds every row's binding by its text)
        Bind("n64-pak1", () => N64PakChoice(0), [PrefN64Pak + 1]);
        Bind("n64-pak2", () => N64PakChoice(1), [PrefN64Pak + 2]);
        Bind("n64-pak3", () => N64PakChoice(2), [PrefN64Pak + 3]);
        Bind("n64-pak4", () => N64PakChoice(3), [PrefN64Pak + 4]);
    }

    /// <summary>The pak choice of one controller port.</summary>
    void N64PakChoice(int port)
    {
        string pref = PrefN64Pak + (port + 1);
        Choice(RL, ["Controller Pak", "Rumble Pak", "None"], () => Array.IndexOf(N64PakChoices, _host.N64PaksSetting[port]),
            i => { Store.Edit()!.PutInt(pref, i)!.Apply(); N64Changed(); },
            help: port == 0 ? "A Controller Pak keeps game saves (in the game's save file); a Rumble Pak runs the phone's vibrator." : null);
    }

    void N64Changed()
    {
        LoadN64Prefs();
        if (_host.IsLoaded && _host.RunningSystem == NesCore.Systems.ConsoleSystem.Nintendo64) RestartConsole();
    }
}
