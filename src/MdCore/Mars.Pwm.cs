using NesCore;

namespace MdCore;

// The 32X's PWM sound: a timer of (cycle - 1) SH-2 clocks (cycle 0 = 4095) takes one pulse width from each channel's
// three-deep FIFO per tick; the output is the width against the cycle. Every TM ticks (0 = 16) it raises the PWM interrupt
// and, with RTP, requests DMA channel 1 (DREQ1) to refill the FIFOs. The control register routes the left output from the
// left or the right channel (LMD) and the right one likewise (RMD); a mode of 0 silences that side. The levels are handed to
// the Mega Drive's mixer, which adds them to the FM and PSG sum. Sources: the 32X Hardware Manual, PWM chapter
// (docs/cleanroom/32X.md).
public sealed partial class Mars
{
    int _pwmCtl, _pwmCycle;
    readonly ushort[] _pwmFifoL = new ushort[3], _pwmFifoR = new ushort[3];
    int _pwmCountL, _pwmCountR;
    int _pwmLeft, _pwmRight;
    long _pwmNext;
    int _pwmTicks;

    /// <summary>Levels produced since the mixer last asked: SH-2 clock, left, right (not state: the mixer's queue).</summary>
    [NonState] readonly long[] _pwmEvTime = new long[1024];
    [NonState] readonly float[] _pwmEvL = new float[1024], _pwmEvR = new float[1024];
    [NonState] int _pwmEvHead, _pwmEvCount;
    [NonState] float _pwmOutL, _pwmOutR;

    void ResetPwm()
    {
        _pwmCtl = 0; _pwmCycle = 0;
        Array.Clear(_pwmFifoL); Array.Clear(_pwmFifoR);
        _pwmCountL = _pwmCountR = 0;
        _pwmLeft = _pwmRight = 0;
        _pwmNext = 0;
        _pwmTicks = 0;
        _pwmEvHead = _pwmEvCount = 0;
        _pwmOutL = _pwmOutR = 0;
    }

    bool PwmConsistent() => _pwmFifoL.Length == 3 && _pwmFifoR.Length == 3 && _pwmCountL is >= 0 and <= 3 && _pwmCountR is >= 0 and <= 3;

    int PwmPeriod => Math.Max(1, (_pwmCycle == 0 ? 4095 : _pwmCycle) - 1);

    bool PwmOn => (_pwmCtl & 0xF) != 0;

    /// <summary>Runs the PWM timer up to SH-2 clock <paramref name="t"/>.</summary>
    void RunPwm(long t)
    {
        if (!PwmOn) { _pwmNext = t; return; }
        int period = PwmPeriod;
        if (_pwmNext < t - period * 64L) _pwmNext = t - period; // far behind (just switched on): start now
        while (_pwmNext <= t)
        {
            long at = _pwmNext;
            _pwmNext += period;
            if (_pwmCountL > 0) { _pwmLeft = _pwmFifoL[0]; _pwmFifoL[0] = _pwmFifoL[1]; _pwmFifoL[1] = _pwmFifoL[2]; _pwmCountL--; }
            if (_pwmCountR > 0) { _pwmRight = _pwmFifoR[0]; _pwmFifoR[0] = _pwmFifoR[1]; _pwmFifoR[1] = _pwmFifoR[2]; _pwmCountR--; }
            EmitPwm(at);
            int tm = (_pwmCtl >> 8) & 15;
            if (++_pwmTicks >= (tm == 0 ? 16 : tm))
            {
                _pwmTicks = 0;
                Raise(1);
                if ((_pwmCtl & 0x80) != 0) FeedPwmDreq();
            }
        }
    }

    /// <summary>DREQ1: whichever SH-2 waits on DMA channel 1 refills the FIFOs.</summary>
    void FeedPwmDreq()
    {
        for (int c = 0; c < 2; c++)
        {
            var cpu = c == 0 ? Master : Slave;
            if (!cpu.DreqArmed(1)) continue;
            int free = 3 - Math.Max(_pwmCountL, _pwmCountR);
            if (free > 0) cpu.Dreq(1, free);
            return;
        }
    }

    void EmitPwm(long at)
    {
        int cycle = _pwmCycle == 0 ? 4095 : _pwmCycle;
        float half = cycle * 0.5f, scale = 1f / cycle;
        float l = _pwmLeft == 0 ? 0 : (_pwmLeft - half) * scale, r = _pwmRight == 0 ? 0 : (_pwmRight - half) * scale;
        int lmd = _pwmCtl & 3, rmd = (_pwmCtl >> 2) & 3;
        float outL = lmd == 1 ? l : lmd == 2 ? r : 0;
        float outR = rmd == 1 ? r : rmd == 2 ? l : 0;
        if (_pwmEvCount == _pwmEvTime.Length) { _pwmEvHead = (_pwmEvHead + 1) & 1023; _pwmEvCount--; }
        int i = (_pwmEvHead + _pwmEvCount) & 1023;
        _pwmEvTime[i] = MasterTime(at);
        _pwmEvL[i] = outL;
        _pwmEvR[i] = outR;
        _pwmEvCount++;
    }

    /// <summary>The PWM output at master clock <paramref name="now"/> (the mixer asks once per sample).</summary>
    internal void PwmOut(long now, out float left, out float right)
    {
        while (_pwmEvCount > 0 && _pwmEvTime[_pwmEvHead] <= now)
        {
            _pwmOutL = _pwmEvL[_pwmEvHead];
            _pwmOutR = _pwmEvR[_pwmEvHead];
            _pwmEvHead = (_pwmEvHead + 1) & 1023;
            _pwmEvCount--;
        }
        left = _pwmOutL;
        right = _pwmOutR;
    }

    ushort ReadPwm(int r, bool from68k)
    {
        switch (r)
        {
            case 0x00: return (ushort)(from68k ? _pwmCtl & 0x0F8F : _pwmCtl);
            case 0x02: return (ushort)_pwmCycle;
            case 0x04: return FifoStatus(_pwmCountL);
            case 0x06: return FifoStatus(_pwmCountR);
            case 0x08: return FifoStatus(Math.Max(_pwmCountL, _pwmCountR));
            default: return 0;
        }
    }

    static ushort FifoStatus(int count) => (ushort)((count == 3 ? 0x8000 : 0) | (count == 0 ? 0x4000 : 0));

    void WritePwm(int r, ushort v, int byteMask)
    {
        switch (r)
        {
            case 0x00: _pwmCtl = Merge((ushort)_pwmCtl, v, byteMask) & 0x0F8F; return;
            case 0x02: _pwmCycle = Merge((ushort)_pwmCycle, v, byteMask) & 0xFFF; return;
            case 0x04: PushPwm(_pwmFifoL, ref _pwmCountL, v); return;
            case 0x06: PushPwm(_pwmFifoR, ref _pwmCountR, v); return;
            case 0x08: PushPwm(_pwmFifoL, ref _pwmCountL, v); PushPwm(_pwmFifoR, ref _pwmCountR, v); return;
        }
    }

    static void PushPwm(ushort[] fifo, ref int count, ushort v)
    {
        // a full FIFO keeps its newest entry replaced (the oldest are played first)
        if (count == 3) fifo[2] = (ushort)(v & 0xFFF);
        else fifo[count++] = (ushort)(v & 0xFFF);
    }

    void ClearPwmEvents()
    {
        _pwmEvHead = _pwmEvCount = 0;
    }
}
