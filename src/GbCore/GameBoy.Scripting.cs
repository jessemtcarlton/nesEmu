using NesCore;
using NesCore.Scripting;

namespace GbCore;

/// <summary>Lua bus hooks (memory.registerwrite / registerread / registerexec on the Game Boy): the CPU's reads, writes and
/// opcode fetches are reported while a script asks for them. With no script, each access costs one test of a cached flag.
/// Speculative frames (run-ahead, rollback) report nothing.</summary>
public sealed partial class GameBoy : IScriptHookCore
{
    [NonState] IBusHooks? _scriptHooks;
    [NonState] bool _hookAccess;
    [NonState] bool[]? _hookExec;

    /// <inheritdoc/>
    public IBusHooks? ScriptHooks { get => _scriptHooks; set { _scriptHooks = value; ScriptHooksChanged(); } }

    /// <inheritdoc/>
    public void ScriptHooksChanged()
    {
        _hookAccess = _scriptHooks is { WantsAccess: true };
        _hookExec = _scriptHooks?.ExecMask;
    }

    /// <summary>Exec hook mask for the CPU (null: none).</summary>
    internal bool[]? HookExec => _hookExec;

    byte HookRead(ushort addr, byte value) => _specDepth == 0 ? _scriptHooks!.OnAccess(addr, value, false) : value;

    void HookWrite(ushort addr, byte value) { if (_specDepth == 0) _scriptHooks!.OnAccess(addr, value, true); }

    internal void HookOpcode(ushort pc) { if (_specDepth == 0) _scriptHooks?.OnExec(pc); }
}
