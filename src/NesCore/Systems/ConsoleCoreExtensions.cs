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

    /// <summary>Moves queued output samples into <paramref name="dest"/> as mono, for tools that want one channel (the hosts play
    /// stereo: <see cref="Audio.AudioFrames"/>): a stereo core's left/right pairs are averaged in place. Returns the number of mono samples.</summary>
    public static int ReadMonoSamples(this IConsoleCore core, float[] dest)
    {
        ArgumentNullException.ThrowIfNull(core);
        ArgumentNullException.ThrowIfNull(dest);
        int n = core.ReadSamples(dest);
        if (core.AudioChannels != 2) return n;
        n /= 2;
        for (int i = 0; i < n; i++) dest[i] = (dest[2 * i] + dest[2 * i + 1]) * 0.5f;
        return n;
    }
}
