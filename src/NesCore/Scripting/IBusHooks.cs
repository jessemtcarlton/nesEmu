namespace NesCore;

/// <summary>Lightweight CPU-bus / instruction hooks used by the scripting layer. Installed through <see cref="Nes.Hooks"/>.</summary>
public interface IBusHooks
{
    /// <summary>True when <see cref="OnAccess"/> must be called for CPU reads/writes (the bus is only slowed down then).</summary>
    bool WantsAccess { get; }
    /// <summary>64K flags: true where <see cref="OnExec"/> must run before the instruction at that address; null = no exec hooks (full speed loop).</summary>
    bool[]? ExecMask { get; }
    /// <summary>A CPU read or write completed (not called for debugger Peek/Poke). Returns the value the CPU receives for a read
    /// (normally <paramref name="value"/>; Mesen read callbacks may replace it); ignored for writes.</summary>
    byte OnAccess(ushort addr, byte value, bool write);
    /// <summary>About to execute the instruction at <paramref name="pc"/>.</summary>
    void OnExec(ushort pc);
}
