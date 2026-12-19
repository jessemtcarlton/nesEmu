namespace NesCore.Systems;

/// <summary>Helpers over <see cref="IConsoleCore"/> that every core gets for free.</summary>
public static class ConsoleCoreExtensions
{
    /// <summary>The first memory space of a kind, or null when the core has none.</summary>
    public static MemorySpace? FindMemory(this IConsoleCore core, MemoryKind kind)
    {
        ArgumentNullException.ThrowIfNull(core);
        foreach (var m in core.Memory) if (m.Kind == kind) return m;
        return null;
    }

    /// <summary>The memory space with this name, or null.</summary>
    public static MemorySpace? FindMemory(this IConsoleCore core, string name)
    {
        ArgumentNullException.ThrowIfNull(core);
        foreach (var m in core.Memory) if (m.Name == name) return m;
        return null;
    }

    /// <summary>The name of the core's system as shown to users.</summary>
    public static string SystemName(this IConsoleCore core)
    {
        ArgumentNullException.ThrowIfNull(core);
        return ConsoleSystems.Name(core.System);
    }
}
