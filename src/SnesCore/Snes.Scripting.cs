using NesCore;
using NesCore.Scripting;

namespace SnesCore;

// Lua on the Super NES (NesCore.Scripting.IScriptCore): the main 65816 (cpuType "snes"), the SPC700 ("spc"), the SA-1's 65816
// ("sa1") and the Super FX ("gsu") when the cartridge has them, each with its registers and bus hooks; the ROM; the PPU's state.
// The Super FX reports its opcodes (at PBR:R15) and its loads and stores in the cartridge RAM (70:0000-71:FFFF), not its
// PLOT pixel writes or its ROM buffer reads.
public sealed partial class Snes : IScriptCore
{
    [NonState] ScriptCpu[]? _scriptCpus;
    [NonState] object? _scriptCpusFor;

    /// <inheritdoc/>
    public IReadOnlyList<ScriptCpu> ScriptCpus
    {
        get
        {
            var debug = DebugCpus; // made again when the SA-1 changes
            object key = (object?)_superFx ?? debug;
            if (_scriptCpus != null && ReferenceEquals(_scriptCpusFor, key) && _scriptCpus.Length >= debug.Count) return _scriptCpus;
            var list = new List<ScriptCpu>
            {
                ScriptCpu.Of(debug[0], "snes", h => Cpu.Script = h),
                ScriptCpu.Of(debug[1], "spc", h => Apu.Smp.Script = h),
            };
            if (_sa1 is { } sa1 && debug.Count > 2) list.Add(ScriptCpu.Of(debug[2], "sa1", h => sa1.Cpu.Script = h));
            if (_superFx is { } fx)
            {
                var names = new string[17];
                for (int i = 0; i < 16; i++) names[i] = "R" + i;
                names[16] = "SFR";
                list.Add(new ScriptCpu("Super FX", "gsu", 24, names, i => i < 16 ? fx.GetRegister(i) : fx.Sfr,
                    () => (long)fx.ProgramBank << 16 | fx.GetRegister(15), h => fx.Script = h, peek: fx.PeekCode, cycles: () => fx.Clock));
            }
            _scriptCpusFor = key;
            return _scriptCpus = [.. list];
        }
    }

    /// <inheritdoc/>
    public ReadOnlyMemory<byte> ScriptRom => Cart?.Rom ?? [];

    /// <inheritdoc/>
    public IEnumerable<(string Name, long Value)> ScriptVideoState() =>
    [
        ("frameCount", FrameCount), ("scanline", VCounter), ("cycle", HCounter), ("forcedBlank", Ppu.ForcedBlank ? 1 : 0),
        ("brightness", Ppu.Inidisp & 15), ("bgMode", Ppu.Bgmode & 7), ("overscan", Ppu.Overscan ? 1 : 0),
        ("interlace", Ppu.Interlace ? 1 : 0), ("vramAddress", Ppu.VmAddr), ("oamAddress", Ppu.OamAddr), ("cgramAddress", Ppu.CgAddr),
    ];
}
