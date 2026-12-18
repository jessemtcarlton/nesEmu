using System.Runtime.CompilerServices;

namespace NesCore;

/// <summary>
/// The 2A03 DMA unit: OAM DMA ($4014) and DMC sample fetches (NESdev wiki "DMA" and "APU DMC"; docs/cleanroom/SPEC.md
/// section 2).
///
/// Model. A request only sets a bit in <see cref="_dmaRequests"/>. The unit can stop the CPU only on a read cycle, so every
/// CPU read first calls <see cref="ProcessPendingDma"/>; if something is pending the unit takes over the bus right there and
/// runs cycle after cycle (each a full CPU cycle through StartCycle/EndCycle) until nothing is left, then the CPU performs
/// the read it was halted on. Inside that loop each cycle is, in priority order:
///  * the DMC fetch, if the DMC has had its halt and dummy cycles and the cycle is a get (odd CycleCount);
///  * an OAM DMA read (get cycle, nothing latched) or an OAM DMA write to $2004 (put cycle, a byte latched);
///  * otherwise an idle cycle (halt, DMC dummy, alignment, OAM waiting for the other parity) on which the halted CPU
///    repeats its read, side effects included.
/// The DMC needs two halted cycles (halt + dummy) after the cycle that requested it before its get; those may overlap OAM
/// DMA cycles, which is what makes the documented 1/2/3-cycle costs of a DMC fetch during an OAM DMA fall out.
/// </summary>
public sealed partial class Nes
{
    const byte OamRequest = 1, DmcRequest = 2;
    /// <summary>The DMC fetch of the current cycle has just raised the DMC IRQ: the flag lands after the CPU samples its IRQ
    /// input in that cycle, so the CPU first sees it at the end of the next cycle (see Cpu.PollInterrupts).</summary>
    [NonState] internal bool DmcIrqJustRaised;

    /// <summary>Pending DMA requests (bit 0 OAM, bit 1 DMC). Zero is the hot-path test in <see cref="ProcessPendingDma"/>.</summary>
    byte _dmaRequests;
    /// <summary>Source page of the requested OAM DMA (the last $4014 write before the CPU is halted wins).</summary>
    byte _oamDmaPage;
    /// <summary>Halted cycles the requested DMC fetch still has to wait (its halt and dummy cycle) before it may take a get cycle.</summary>
    int _dmcDmaWait;
    /// <summary>CycleCount of the cycle in which the DMC fetch was requested (that cycle does not count as one of its waits).</summary>
    long _dmcDmaRequestCycle = -1;

    /// <summary>CycleCount of the last cycle in which a DMA held the CPU halted; the halted read then runs as cycle
    /// DmaEndCycle + 1 (read by the CPU's SHA/SHX/SHY/SHS emulation). -1 = none yet.</summary>
    internal long DmaEndCycle = -1;

    /// <summary>Clears all DMA state (power on and reset button).</summary>
    void ResetDma()
    {
        _dmaRequests = 0;
        DmcIrqJustRaised = false;
        _oamDmaPage = 0;
        _dmcDmaWait = 0;
        _dmcDmaRequestCycle = -1;
    }

    /// <summary>$4014 write (called from the write cycle itself): schedules an OAM DMA from page <paramref name="page"/>.</summary>
    void StartOamDma(byte page)
    {
        _oamDmaPage = page;
        _dmaRequests |= OamRequest;
    }

    /// <summary>Called by the APU when the DMC needs a sample byte (buffer empty, bytes remaining).</summary>
    public void StartDmcDma()
    {
        if ((_dmaRequests & DmcRequest) != 0) return;
        _dmaRequests |= DmcRequest;
        _dmcDmaWait = 2; // halt + dummy
        _dmcDmaRequestCycle = CycleCount;
    }

    /// <summary>Called by the APU when a requested DMC fetch is cancelled ($4015 disable or implicit abort landing).</summary>
    /// <remarks>A stop before or during the halt cycle cancels the fetch (during it, that one cycle is still lost); once the
    /// halt cycle is over the DMA runs to its end (AccuracyCoin "Explicit DMA Abort" answer key: 3 and 4 cycles there).</remarks>
    public void StopDmcDma()
    {
        if (_dmcDmaWait >= 2) _dmaRequests &= unchecked((byte)~DmcRequest);
    }

    /// <summary>
    /// Called before every CPU read cycle (<paramref name="opcodeFetch"/>: the read is an opcode fetch, or the first read of an
    /// interrupt sequence on PAL). Runs any pending DMA, halting the CPU on this read, then returns; the caller then performs
    /// the read itself as a normal cycle. Must return immediately (cheaply) when no DMA is pending.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ProcessPendingDma(ushort readAddress, bool opcodeFetch)
    {
        if (_dmaRequests != 0) RunDma(readAddress, opcodeFetch);
    }

    /// <summary>True when the CPU address decodes to the 2A03's own register block ($4000-$401F).</summary>
    static bool InApuBlock(ushort addr) => (addr & 0xFFE0) == 0x4000;

    [MethodImpl(MethodImplOptions.NoInlining)]
    void RunDma(ushort cpuAddr, bool opcodeFetch)
    {
        // 2A07: the DMA unit only takes the bus on the first cycle of an instruction (NESdev "APU DMC", 2A07 notes)
        if (!opcodeFetch && Region == Region.Pal) return;

        bool cpuOnApu = InApuBlock(cpuAddr) && Region != Region.Pal;
        int cpuJoy = cpuOnApu && (cpuAddr & 0x1E) == 0x16 ? cpuAddr & 0x1F : 0; // $4016/$4017 halted read
        int lastJoy = 0;        // joypad register whose /OE line was asserted on the previous DMA cycle (0 = none)
        bool oamLatched = false;
        byte oamData = 0;
        int oamIndex = 0;
        bool halt = true;

        while (_dmaRequests != 0)
        {
            bool dmcBefore = (_dmaRequests & DmcRequest) != 0;
            StartCycle(true);
            bool get = (CycleCount & 1) != 0;
            byte req = _dmaRequests;

            if ((req & DmcRequest) != 0 && _dmcDmaWait == 0 && get)
            {
                // the DMC fetch: drives the external data bus only (AccuracyCoin "Internal Data Bus")
                ushort a = Apu.DmcReadAddress;
                byte internalBus = _internalBus;
                byte v = DmaRead(a, cpuOnApu, ref lastJoy, isDmc: true);
                _internalBus = internalBus;
                _dmaRequests &= unchecked((byte)~DmcRequest);
                bool dmcIrqBefore = Apu.DmcIrqFlag;
                Apu.SetDmcReadBuffer(v);
                DmcIrqJustRaised = !dmcIrqBefore && Apu.DmcIrqFlag;
            }
            else if (!halt && (req & OamRequest) != 0 && get && !oamLatched)
            {
                oamData = DmaRead((ushort)(_oamDmaPage << 8 | oamIndex), cpuOnApu, ref lastJoy, isDmc: false);
                oamLatched = true;
            }
            else if (!halt && (req & OamRequest) != 0 && !get && oamLatched)
            {
                WriteBus(0x2004, oamData);
                lastJoy = 0;
                oamLatched = false;
                if (++oamIndex == 256) { _dmaRequests &= unchecked((byte)~OamRequest); oamIndex = 0; }
            }
            else
            {
                // idle cycle: the halted CPU repeats its read
                bool skip = false;
                if (cpuJoy != 0)
                {
                    // a run of reads of the same joypad register clocks it once (NES-001 /OE lines); on the halt cycle the read
                    // is left to the CPU when the DMC fetch will select the same register or was cancelled in this very cycle
                    if (lastJoy == cpuJoy) skip = true;
                    else if (halt && dmcBefore && (req & DmcRequest) == 0) skip = true;
                    else if (halt && (req & DmcRequest) != 0 && (Apu.DmcReadAddress & 0x1F) == cpuJoy) skip = true;
                    lastJoy = cpuJoy;
                }
                else lastJoy = 0;
                if (!skip) ReadBus(cpuAddr);
            }

            EndCycle(true);
            DmcIrqJustRaised = false;
            halt = false;
            if (_dmcDmaWait > 0 && _dmcDmaRequestCycle != CycleCount && (_dmaRequests & DmcRequest) != 0) _dmcDmaWait--;
        }
        DmaEndCycle = CycleCount;
    }

    /// <summary>
    /// One DMA read. While the CPU is halted on a read of $4000-$401F, the 2A03 decodes its registers from the DMA address's
    /// low five bits, so a DMA read can hit $4015-$4017 from anywhere; otherwise a DMA address inside $4000-$401F reaches no
    /// register (NESdev "DMA", register conflicts). Returns the byte the DMA receives and leaves it on the external bus.
    /// </summary>
    byte DmaRead(ushort addr, bool cpuOnApu, ref int lastJoy, bool isDmc)
    {
        bool own = InApuBlock(addr);
        if (!cpuOnApu)
        {
            lastJoy = 0;
            if (!own) return ReadBus(addr);
            return OpenBus; // no register answers, nothing drives the bus
        }

        int reg = addr & 0x1F;
        byte ext = own ? OpenBus : ReadBus(addr); // what the addressed memory puts on the external bus
        byte v;
        switch (reg)
        {
            case 0x15:
            {
                byte st = Apu.ReadStatus(); // the read happens: it acknowledges the frame IRQ
                v = isDmc ? ext : (byte)((st & 0xDF) | (ext & 0x20));
                lastJoy = 0;
                break;
            }
            case 0x16:
            case 0x17:
            {
                int line = reg - 0x16;
                byte pad = ReadPort(line, lastJoy == reg);
                v = (byte)((ext & 0xE0) | pad);
                if (Vs != null) v = line == 0 ? Vs.Read4016(v) : Vs.Read4017(v);
                lastJoy = reg;
                break;
            }
            default:
                v = ext;
                lastJoy = 0;
                break;
        }
        OpenBus = _internalBus = v;
        return v;
    }
}
