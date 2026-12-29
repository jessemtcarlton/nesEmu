namespace AtariCore;

// A copy of ANTIC's state for the debug viewers (AnticMachine.Inspect.cs): the viewer runs the copy through a frame's display list
// to see the playfield, so the real chip's counters are never touched.
public sealed partial class Antic
{
    /// <summary>Takes every register and counter of <paramref name="a"/> (this copy's own memory reader stays).</summary>
    internal void CopyFrom(Antic a)
    {
        Dmactl = a.Dmactl; Chactl = a.Chactl; Hscrol = a.Hscrol; Vscrol = a.Vscrol; Pmbase = a.Pmbase; Chbase = a.Chbase;
        Nmien = a.Nmien; Nmist = a.Nmist; Dlist = a.Dlist; MemScan = a.MemScan; Ir = a.Ir; Row = a.Row; LastRow = a.LastRow;
        InModeLine = a.InModeLine; PrevVscroll = a.PrevVscroll; WaitVbl = a.WaitVbl; FirstRow = a.FirstRow; DliThisLine = a.DliThisLine;
        a.LineBuffer.CopyTo(LineBuffer, 0);
        Hires = a.Hires; PlayerDma = a.PlayerDma; MissileDma = a.MissileDma;
    }
}
