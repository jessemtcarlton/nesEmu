using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NesCore.Help;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// F1 context help in the cross-platform app: which page of the help each window opens (the targets are
/// NesCore.Help.HelpTopics, shared with the other apps and checked by helptest). The main window takes F1 itself, after its
/// hotkeys (a hotkey bound to F1 wins, as in the Windows app); the other windows get it from <see cref="Attach"/>.
/// </summary>
static class ContextHelp
{
    /// <summary>The page and heading a window opens with F1.</summary>
    public static string TopicFor(Window w) => w switch
    {
        LibraryWindow => HelpTopics.CrossPlatform,
        MemoryCardsWindow => HelpTopics.MemoryCards,
        SettingsWindow { Page: { } page } => HelpTopics.SettingsPage(page.Title), // each page its own heading
        SettingsWindow => HelpTopics.SettingsWindow,
        _ => HelpTopics.Contents,
    };

    /// <summary>Every window type the map names, with its target (selftest: each opens at its heading), the Settings window's
    /// pages too.</summary>
    public static IReadOnlyList<string> Targets { get; } =
        [HelpTopics.Contents, HelpTopics.CrossPlatform, HelpTopics.MemoryCards, HelpTopics.SettingsWindow, .. NesEmu.SettingsModel.Pages.Select(p => HelpTopics.SettingsPage(p.Title))];

    /// <summary>Gives a window F1: <paramref name="open"/> is called with its topic.</summary>
    public static void Attach(Window w, Action<string> open)
    {
        w.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.F1 || e.KeyModifiers != KeyModifiers.None) return;
            e.Handled = true;
            open(TopicFor(w));
        }, RoutingStrategies.Tunnel);
    }
}
