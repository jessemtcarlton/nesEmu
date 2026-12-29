using NesCore.Systems;

namespace NesEmu;

// Enhancements of the other consoles (NesCore.Systems.Enhancements): their items at the end of each system's Emulation menu are
// the shared SystemMenusModel's (EnhancementItems); View > Layers' sprite limit sets them here. Kept per family in
// Settings.Enhancements; the host hands the running core its family's set before each pass of frames (EnhancementGate).
public sealed partial class MainForm
{
    void SetEnhancements(EnhancementFamily family, Enhancements value)
    {
        Host.EnhancementSettings = Host.EnhancementSettings.With(family, value);
        string text = value.ToText();
        if (text.Length == 0) _settings.Enhancements.Remove(EnhancementSet.Key(family));
        else _settings.Enhancements[EnhancementSet.Key(family)] = text;
        _settings.Save();
    }
}
