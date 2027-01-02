using NesCore.MemoryCards;
using NesCore.Systems;

namespace NesEmu;

/// <summary>The desktop apps' side of the memory card manager (NesCore.MemoryCards.MemoryCardManager): the saves folder, the
/// running game and its battery save, and the PlayStation card choices kept in the settings.</summary>
public sealed class MemoryCardHost(EmulatorHost host, Settings settings) : ICardManagerHost
{
    public string SaveDir => Settings.SaveDir;
    public ConsoleSystem? RunningSystem => host.IsLoaded ? host.RunningSystem : null;
    public string? RunningGame => host.IsLoaded ? host.RomName : null;
    public string? RunningSaveFile => host.IsLoaded && host.HasBattery ? host.BatteryFile : null;
    public byte[]? RunningSave() => host.IsLoaded ? host.GetBatteryBytes() : null;

    public bool Ps1SharedDefault
    {
        get => settings.Ps1SharedCards;
        set
        {
            settings.Ps1SharedCards = value;
            host.Ps1SharedCardsSetting = value;
            settings.Save();
        }
    }

    public string Ps1Choice(string game) => settings.Ps1CardChoices.TryGetValue(game, out var c) ? c : Ps1CardChoice.Default;

    public void SetPs1Choice(string game, string choice)
    {
        if (choice.Length == 0) settings.Ps1CardChoices.Remove(game); else settings.Ps1CardChoices[game] = choice;
        host.Ps1CardChoiceOf ??= g => settings.Ps1CardChoices.TryGetValue(g, out var c) ? c : "";
        settings.Save();
    }

    /// <summary>The Saturn core is in the apps: the manager offers its backup memory.</summary>
    public bool SaturnInApps => true;
}
