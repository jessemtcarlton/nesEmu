namespace PceCore;

// The OKI MSM5205 ADPCM and its 64 KB of RAM. 1808h / 1809h latch an address; 180Dh's bits copy it into the write address (bit
// 1), the read address (bit 3) or the length (bit 4), bit 7 resets, bit 6 plays from the read address and bit 5 stops at the end
// of the length. 180Ah writes a byte at the write address and reads the byte at the read address one read late (the first read
// after setting the address gives the old buffer). 180Eh is the rate (32 kHz / (16 - n)), 180Ch the status (bit 0 the end was
// reached, bit 3 playing). Each byte plays its high nibble then its low one; a nibble moves the 12-bit output by the step size
// times its magnitude bits and moves the step through the MSM5205 data sheet's 49 sizes. The halfway and end flags (1803h bits
// 2 and 3) interrupt when enabled. Details the documents leave open are listed in docs/cleanroom/PCECD.md.
public sealed partial class PceCd
{
    ushort _adpcmLatch, _adpcmRead, _adpcmWrite, _adpcmPlay;
    int _adpcmLength;
    byte _adpcmControl, _adpcmRate, _dmaControl, _adpcmReadBuffer;
    bool _adpcmPlaying, _adpcmEnded, _adpcmLowNibble;
    int _adpcmSample, _adpcmStep;
    long _adpcmAcc;

    /// <summary>The MSM5205's step sizes (OKI data sheet).</summary>
    static readonly short[] StepSize =
    [
        16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143, 157, 173, 190, 209, 230, 253,
        279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552,
    ];
    static readonly sbyte[] StepMove = [-1, -1, -1, -1, 2, 4, 6, 8];

    /// <summary>The ADPCM is playing (tests).</summary>
    public bool AdpcmPlaying => _adpcmPlaying;
    /// <summary>The ADPCM's output now (12 bits, signed).</summary>
    public int AdpcmOutput => _adpcmSample;

    void ResetAdpcm()
    {
        _adpcmLatch = _adpcmRead = _adpcmWrite = _adpcmPlay = 0;
        _adpcmLength = 0;
        _adpcmControl = 0; _adpcmRate = 0; _dmaControl = 0; _adpcmReadBuffer = 0;
        _adpcmPlaying = false; _adpcmEnded = false; _adpcmLowNibble = false;
        _adpcmSample = 0; _adpcmStep = 0; _adpcmAcc = 0;
    }

    byte AdpcmStatus() => (byte)((_adpcmEnded ? 0x01 : 0) | (_adpcmPlaying ? 0x08 : 0));

    byte AdpcmReadData()
    {
        byte v = _adpcmReadBuffer;
        _adpcmReadBuffer = AdpcmRam[_adpcmRead++];
        return v;
    }

    void AdpcmWriteData(byte v) => AdpcmRam[_adpcmWrite++] = v;

    void AdpcmControl(byte v)
    {
        byte rising = (byte)(v & ~_adpcmControl);
        if ((v & 0x80) != 0)
        {
            _adpcmRead = _adpcmWrite = _adpcmPlay = 0;
            _adpcmLength = 0;
            _adpcmPlaying = false; _adpcmEnded = false;
            _adpcmSample = 0; _adpcmStep = 0;
            SetFlag(IrqAdpcmHalf | IrqAdpcmEnd, false);
        }
        if ((rising & 0x02) != 0) _adpcmWrite = _adpcmLatch;
        if ((rising & 0x08) != 0) _adpcmRead = _adpcmLatch;
        if ((rising & 0x10) != 0) { _adpcmLength = _adpcmLatch; SetFlag(IrqAdpcmHalf, false); }
        if ((rising & 0x40) != 0 && (v & 0x80) == 0)
        {
            _adpcmPlay = _adpcmRead;
            _adpcmPlaying = true; _adpcmEnded = false; _adpcmLowNibble = false;
            _adpcmSample = 0; _adpcmStep = 0; _adpcmAcc = 0;
            SetFlag(IrqAdpcmEnd, false);
        }
        else if ((v & 0x40) == 0 && _adpcmPlaying) _adpcmPlaying = false;
        _adpcmControl = v;
    }

    void AdvanceAdpcm(int masterClocks)
    {
        int rate = 32000 / (16 - _adpcmRate);
        _adpcmAcc += (long)masterClocks * rate;
        while (_adpcmAcc >= MasterHz && _adpcmPlaying)
        {
            _adpcmAcc -= MasterHz;
            byte b = AdpcmRam[_adpcmPlay];
            int nibble = _adpcmLowNibble ? b & 0xF : b >> 4;
            Decode(nibble);
            if (_adpcmLowNibble)
            {
                _adpcmPlay++;
                if (_adpcmLength > 0)
                {
                    _adpcmLength--;
                    if (_adpcmLength == 0x8000) SetFlag(IrqAdpcmHalf, true);
                    if (_adpcmLength == 0)
                    {
                        _adpcmEnded = true;
                        SetFlag(IrqAdpcmHalf, false);
                        SetFlag(IrqAdpcmEnd, true);
                        if ((_adpcmControl & 0x20) != 0) { _adpcmPlaying = false; _adpcmSample = 0; }
                    }
                }
            }
            _adpcmLowNibble = !_adpcmLowNibble;
        }
    }

    void Decode(int nibble)
    {
        int step = StepSize[_adpcmStep];
        int diff = step >> 3;
        if ((nibble & 4) != 0) diff += step;
        if ((nibble & 2) != 0) diff += step >> 1;
        if ((nibble & 1) != 0) diff += step >> 2;
        _adpcmSample = Math.Clamp((nibble & 8) != 0 ? _adpcmSample - diff : _adpcmSample + diff, -2048, 2047);
        _adpcmStep = Math.Clamp(_adpcmStep + StepMove[nibble & 7], 0, 48);
    }
}
