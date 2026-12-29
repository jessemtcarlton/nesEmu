using Mos6502Core;
using NesCore;
using NesCore.Inspect.Cpu;

namespace CommodoreCore;

// The debugger's view of the Commodore machines (NesCore.Inspect.Cpu): the main CPU (the C64's 6510, the VIC-20's 6502) through
// the machine's side-effect-free peek, and the true 1541's own 6502 when the C64 runs one; the video chip's line for the raster
// steps. No code/data logger: the programs run from RAM. Reading these changes nothing.
public abstract partial class CbmMachine : ICpuDebugger, IDebugRaster
{
    [NonState] DebugCpu[]? _debugCpus;
    [NonState] Drive1541? _debugDrive;

    /// <summary>The drive whose CPU the debugger lists (the C64's true 1541), or null.</summary>
    protected virtual Drive1541? DebugDrive => null;

    /// <summary>The main CPU's name in the debugger.</summary>
    protected abstract string DebugCpuName { get; }

    /// <summary>The line the video chip is on.</summary>
    protected abstract int DebugLine { get; }

    /// <summary>The main CPU, and the true drive's when there is one (made again when that changes).</summary>
    public IReadOnlyList<DebugCpu> DebugCpus
    {
        get
        {
            var drive = DebugDrive;
            if (_debugCpus != null && ReferenceEquals(_debugDrive, drive)) return _debugCpus;
            _debugDrive = drive;
            var list = new List<DebugCpu> { DebugCpus6502.Of(DebugCpuName, Cpu, a => Peek((ushort)a)) };
            if (drive != null) list.Add(DebugCpus6502.Of("1541 drive", drive.Cpu, a => drive.Peek((ushort)a)));
            return _debugCpus = [.. list];
        }
    }

    /// <summary>The frame count, for the debugger's Frame step.</summary>
    public long DebugFrame => Frames;
    /// <summary>The raster line, for the debugger's Scanline step.</summary>
    public int DebugScanline => DebugLine;
}
