using NesCore;

namespace NesEmu;

public sealed partial class EmulatorHost
{
    /// <summary>9-bit color indices of the last completed frame (valid when <see cref="FrontIdxValid"/>); copy under FrontLock.</summary>
    public readonly ushort[] FrontIdx = new ushort[Ppu.Width * Ppu.Height];
    /// <summary>NTSC carrier phase (see Ppu.ColorPhase) that goes with <see cref="FrontIdx"/>.</summary>
    public int FrontPhase;
    public bool FrontIdxValid;
    /// <summary>The frame number of the picture in Front (<see cref="FramesRun"/> when it was copied; under FrontLock): the
    /// signal stage's carrier phase and RF noise follow it.</summary>
    public long FrontFrameNumber;
    /// <summary>The running console's video timing for the signal stage's RGB encoder.</summary>
    public NesCore.Display.SignalTiming SignalTiming => NesCore.Display.SignalTiming.For(_core.System, _core.FrameRate);

    /// <summary>Called under FrontLock right after Front is filled.</summary>
    void CopyFrontExtras()
    {
        FrontFrameNumber = Interlocked.Read(ref FramesRun);
        var ppu = Nes.Ppu;
        if (ppu.CaptureIndices)
        {
            Buffer.BlockCopy(ppu.IndexBuffer, 0, FrontIdx, 0, FrontIdx.Length * 2);
            FrontPhase = ppu.ColorPhase;
            FrontIdxValid = true;
        }
        else FrontIdxValid = false;
    }
}
