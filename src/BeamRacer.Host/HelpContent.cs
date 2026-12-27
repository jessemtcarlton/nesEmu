using NesCore.Help;

namespace NesEmu;

/// <summary>The help embedded in this assembly (src/Help.props), loaded on first use and kept: the Windows app, the
/// cross-platform app and NesTest's helptest read the same copy.</summary>
public static class HelpContent
{
    static HelpLibrary? _library;
    static readonly Lock _lock = new();

    /// <summary>The help's pages, contents and search.</summary>
    public static HelpLibrary Library
    {
        get
        {
            lock (_lock) return _library ??= HelpLibrary.FromAssembly(typeof(HelpContent).Assembly);
        }
    }
}
