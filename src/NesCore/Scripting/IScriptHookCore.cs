namespace NesCore.Scripting;

/// <summary>
/// A console other than the NES that offers Lua bus hooks (memory.registerwrite / registerread / registerexec, event.onmemory*):
/// the core calls <see cref="IBusHooks.OnAccess"/> for its CPU's reads and writes while <see cref="IBusHooks.WantsAccess"/> is
/// true, and <see cref="IBusHooks.OnExec"/> before an instruction at an address set in <see cref="IBusHooks.ExecMask"/>.
/// Addresses are the CPU's 16-bit addresses. The core reads <see cref="ScriptHooks"/> once per access only when it is set, so a
/// core without a script pays one null check. Implemented in a partial file of the core (for example GameBoy.Scripting.cs).
/// </summary>
public interface IScriptHookCore
{
    /// <summary>The script's hooks, or null. Set and cleared by the Lua host on the emulation thread.</summary>
    IBusHooks? ScriptHooks { get; set; }
    /// <summary>The hooks' wishes changed (an access hook or an exec address added or removed): cache them again.</summary>
    void ScriptHooksChanged();
}
