using NesCore;
using NesCore.Scripting;

namespace GbCore;

/// <summary>Lua on the Game Boy (NesCore.Scripting.IScriptCore): the SM83 (cpuType "gameboy") with its registers and bus hooks
/// (memory.registerwrite / registerread / registerexec): the CPU's reads, writes and opcode fetches are reported while a script
/// asks for them; with no script each access costs one null test. The ROM, and the PPU's state for emu.getState.</summary>
public sealed partial class GameBoy : IScriptCore
{
    [NonState] ScriptCpuHook? _script;
    [NonState] ScriptCpu[]? _scriptCpus;

    /// <inheritdoc/>
    public IReadOnlyList<ScriptCpu> ScriptCpus => _scriptCpus ??= [ScriptCpu.Of(DebugCpus[0], "gameboy", h => _script = h)];

    /// <inheritdoc/>
    public ReadOnlyMemory<byte> ScriptRom => Cart?.Rom ?? [];

    /// <inheritdoc/>
    public IEnumerable<(string Name, long Value)> ScriptVideoState() =>
    [
        ("frameCount", FrameCount), ("scanline", Ppu.Ly), ("cycle", Ppu.Dot), ("mode", Ppu.Mode), ("lcdc", Ppu.Lcdc), ("scx", Ppu.Scx),
        ("scy", Ppu.Scy), ("wx", Ppu.Wx), ("wy", Ppu.Wy), ("lyc", Ppu.Lyc), ("bgp", Ppu.Bgp), ("obp0", Ppu.Obp0), ("obp1", Ppu.Obp1),
    ];

    /// <summary>The script's hook on the CPU (null: none).</summary>
    internal ScriptCpuHook? ScriptHook => _script;

    byte HookRead(ushort addr, byte value) => (byte)_script!.Read(addr, value);

    void HookWrite(ushort addr, byte value) => _script!.Write(addr, value);
}
