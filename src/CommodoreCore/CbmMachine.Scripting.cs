using Mos6502Core;
using NesCore;
using NesCore.Scripting;
using NesCore.Systems;

namespace CommodoreCore;

// Lua on the Commodore 64 and VIC-20 (NesCore.Scripting.IScriptCore): the computer's 6510 / 6502 (cpuType "c64" / "vic20") and,
// while the true 1541 drive is on, the drive's 6502 ("c64Drive"), each with its registers and bus hooks. No ROM image (the
// program comes from a disk, a tape or a cartridge).
public abstract partial class CbmMachine : IScriptCore
{
    [NonState] ScriptCpu[]? _scriptCpus;
    [NonState] object? _scriptCpusFor;

    /// <summary>The true 1541 drive while it runs, or null (C64 / VIC-20).</summary>
    protected virtual Drive1541? ScriptDrive => null;

    /// <inheritdoc/>
    public IReadOnlyList<ScriptCpu> ScriptCpus
    {
        get
        {
            object key = (object?)ScriptDrive ?? this;
            if (_scriptCpus != null && ReferenceEquals(_scriptCpusFor, key)) return _scriptCpus;
            var list = new List<ScriptCpu>
            {
                ScriptCpus6502.Of(System == ConsoleSystem.Vic20 ? "6502" : "6510", System == ConsoleSystem.Vic20 ? "vic20" : "c64", Cpu, a => Peek((ushort)a)),
            };
            if (ScriptDrive is { } d) list.Add(ScriptCpus6502.Of("1541 drive 6502", "c64Drive", d.Cpu));
            _scriptCpusFor = key;
            return _scriptCpus = [.. list];
        }
    }

    /// <inheritdoc/>
    public ReadOnlyMemory<byte> ScriptRom => ReadOnlyMemory<byte>.Empty;

    /// <inheritdoc/>
    public IEnumerable<(string Name, long Value)> ScriptVideoState() => [("frameCount", Frames)];
}
