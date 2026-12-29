using M68kCore;
using Mos6502Core;
using NesCore;
using NesCore.Scripting;

namespace AtariCore;

// Lua on the Atari systems (NesCore.Scripting.IScriptCore): each machine's processor with its registers and bus hooks: the
// 400/800/XL/XE computers' and the 5200's 6502 ("atari8", "a5200"), the 2600's 6507 ("a2600"), the 7800's 6502 ("a7800"), the
// Lynx's 65C02 ("lynx") and the Jaguar's 68000 ("jaguar"; its GPU and DSP are not offered). The 2600's cartridge ROM; the frame
// count.

public sealed partial class Atari8 : IScriptCore
{
    [NonState] ScriptCpu[]? _scriptCpus;
    public IReadOnlyList<ScriptCpu> ScriptCpus => _scriptCpus ??= [ScriptCpus6502.Of("6502", "atari8", Cpu, a => PeekBus((int)a))];
    public ReadOnlyMemory<byte> ScriptRom => ReadOnlyMemory<byte>.Empty;
    public IEnumerable<(string Name, long Value)> ScriptVideoState() => [("frameCount", Frames)];
}

public sealed partial class Atari5200 : IScriptCore
{
    [NonState] ScriptCpu[]? _scriptCpus;
    public IReadOnlyList<ScriptCpu> ScriptCpus => _scriptCpus ??= [ScriptCpus6502.Of("6502", "a5200", Cpu, a => PeekBus((int)a))];
    public ReadOnlyMemory<byte> ScriptRom => ReadOnlyMemory<byte>.Empty;
    public IEnumerable<(string Name, long Value)> ScriptVideoState() => [("frameCount", FrameCount)];
}

public sealed partial class Atari2600 : IScriptCore
{
    [NonState] ScriptCpu[]? _scriptCpus;
    public IReadOnlyList<ScriptCpu> ScriptCpus => _scriptCpus ??= [ScriptCpus6502.Of("6507", "a2600", Cpu, a => Peek((int)a))];
    public ReadOnlyMemory<byte> ScriptRom => Cart.Rom;
    public IEnumerable<(string Name, long Value)> ScriptVideoState() => [("frameCount", FrameCount)];
}

public sealed partial class Atari7800 : IScriptCore
{
    [NonState] ScriptCpu[]? _scriptCpus;
    public IReadOnlyList<ScriptCpu> ScriptCpus => _scriptCpus ??= [ScriptCpus6502.Of("6502", "a7800", Cpu, a => Peek((int)a))];
    public ReadOnlyMemory<byte> ScriptRom => ReadOnlyMemory<byte>.Empty;
    public IEnumerable<(string Name, long Value)> ScriptVideoState() => [("frameCount", FrameCount)];
}

public sealed partial class Lynx : IScriptCore
{
    [NonState] ScriptCpu[]? _scriptCpus;
    public IReadOnlyList<ScriptCpu> ScriptCpus => _scriptCpus ??= [ScriptCpus6502.Of("65C02", "lynx", Cpu, a => Peek((int)a))];
    public ReadOnlyMemory<byte> ScriptRom => ReadOnlyMemory<byte>.Empty;
    public IEnumerable<(string Name, long Value)> ScriptVideoState() => [("frameCount", FrameCount)];
}

public sealed partial class Jaguar : IScriptCore
{
    [NonState] ScriptCpu[]? _scriptCpus;
    public IReadOnlyList<ScriptCpu> ScriptCpus => _scriptCpus ??= [ScriptCpu.Of(DebugCpus68k.Of("68000", Cpu, a => 0), "jaguar", h => Cpu.Script = h)];
    public ReadOnlyMemory<byte> ScriptRom => _cart;
    public IEnumerable<(string Name, long Value)> ScriptVideoState() => [];
}
