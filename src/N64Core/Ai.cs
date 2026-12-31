using System.Buffers.Binary;

namespace N64Core;

/// <summary>
/// The Audio Interface: a two-entry DMA queue of stereo 16-bit samples in RDRAM played to the DAC at VI clock / (AI_DACRATE + 1)
/// samples a second. Writing AI_LEN queues a buffer; when one starts playing the AI interrupt is raised (the queue has room
/// again). AI_LEN reads the bytes left of the buffer playing. The samples are taken from RDRAM when their buffer starts and
/// resampled to 48 kHz for the host.
/// <para>Sources: n64brew "Audio Interface". docs/cleanroom/N64.md.</para>
/// </summary>
public sealed class Ai
{
    public uint DramAddr, Control, DacRate, BitRate;
    /// <summary>The queue: the buffer playing (0) and the one waiting (1), by address and length; how many are queued.</summary>
    public readonly uint[] QueueAddr = new uint[2], QueueLen = new uint[2];
    public int Queued;
    /// <summary>When the buffer playing started and how many CPU cycles it lasts.</summary>
    public long PlayStart, PlayCycles;

    /// <summary>The output rate of <see cref="Drain"/>.</summary>
    public const int OutRate = 48000;
    const int OutMax = 1 << 15;
    [NonState] readonly short[] _out = new short[OutMax * 2];
    [NonState] int _outCount;
    /// <summary>Keep the samples (off while run-ahead runs hidden frames).</summary>
    [NonState] public bool KeepOutput = true;
    // the resampler's phase (in units of 1 / rate) and the last sample, carried between buffers
    [NonState] long _phase;
    [NonState] short _lastL, _lastR;

    [NonState] readonly N64 _m;

    internal Ai(N64 m) => _m = m;

    public void Reset()
    {
        DramAddr = Control = DacRate = BitRate = 0;
        Array.Clear(QueueAddr);
        Array.Clear(QueueLen);
        Queued = 0;
        PlayStart = PlayCycles = 0;
        _outCount = 0;
    }

    /// <summary>The DAC's sample rate.</summary>
    public int SampleRate => _m.Vi.Clock / (int)((DacRate & 0x3FFF) + 1);

    public uint Read(uint p)
    {
        switch ((p >> 2) & 7)
        {
            case 1:
                {
                    if (Queued == 0 || PlayCycles <= 0) return 0;
                    long done = _m.Cycles - PlayStart;
                    long left = QueueLen[0] - QueueLen[0] * Math.Clamp(done, 0, PlayCycles) / PlayCycles;
                    return (uint)left & 0x3FFF8;
                }
            case 3:
                {
                    uint s = 0;
                    if (Queued >= 2) s |= 0x80000001;
                    if (Queued >= 1) s |= 0x40000000;
                    if ((Control & 1) != 0) s |= 0x02000000;
                    return s | 0x00100000;
                }
            default: return 0;
        }
    }

    public void Write(uint p, uint v)
    {
        switch ((p >> 2) & 7)
        {
            case 0: DramAddr = v & 0xFFFFF8; break;
            case 1:
                {
                    uint len = v & 0x3FFF8;
                    if (len == 0 || Queued >= 2) break;
                    QueueAddr[Queued] = DramAddr;
                    QueueLen[Queued] = len;
                    Queued++;
                    if (Queued == 1) StartBuffer(_m.Cycles);
                    break;
                }
            case 2: Control = v & 1; break;
            case 3: _m.ClearIrq(N64.IntrAi); break;
            case 4: DacRate = v & 0x3FFF; break;
            case 5: BitRate = v & 0xF; break;
        }
    }

    /// <summary>Buffer 0 starts playing at <paramref name="at"/>: its samples go out and its end is scheduled.</summary>
    void StartBuffer(long at)
    {
        int rate = Math.Max(1000, SampleRate);
        uint samples = QueueLen[0] / 4;
        PlayStart = at;
        PlayCycles = Math.Max(1, (long)samples * N64.CpuClock / rate);
        _m.Schedule(N64.EvAi, at + PlayCycles);
        _m.Irq(N64.IntrAi);
        if (KeepOutput) Emit(QueueAddr[0], samples, rate);
    }

    /// <summary>The buffer playing ended: the next one starts.</summary>
    internal void Event()
    {
        if (Queued == 0) return;
        QueueAddr[0] = QueueAddr[1];
        QueueLen[0] = QueueLen[1];
        Queued--;
        if (Queued > 0) StartBuffer(_m.EventTime);
    }

    void Emit(uint addr, uint samples, int rate)
    {
        var ram = _m.Rdram;
        _m.Fence.BeforeRange(addr & (N64.RdramMax - 1), samples * 4L, write: false);
        for (uint i = 0; i < samples; i++)
        {
            uint a = (addr + i * 4) & (N64.RdramMax - 4);
            short l = (short)BinaryPrimitives.ReadUInt16BigEndian(ram.AsSpan((int)a));
            short r = (short)BinaryPrimitives.ReadUInt16BigEndian(ram.AsSpan((int)a + 2));
            _phase += OutRate;
            while (_phase >= rate)
            {
                _phase -= rate;
                if (_outCount < OutMax)
                {
                    int f = (int)(_phase * 256 / rate); // how far past the previous sample the output falls
                    _out[_outCount * 2] = (short)(l + ((_lastL - l) * f >> 8));
                    _out[_outCount * 2 + 1] = (short)(r + ((_lastR - r) * f >> 8));
                    _outCount++;
                }
            }
            _lastL = l;
            _lastR = r;
        }
    }

    /// <summary>Moves the samples made so far (stereo pairs at <see cref="OutRate"/>) into <paramref name="dest"/>; returns the
    /// number of shorts.</summary>
    public int Drain(short[] dest)
    {
        ArgumentNullException.ThrowIfNull(dest);
        int n = Math.Min(_outCount * 2, dest.Length & ~1);
        Array.Copy(_out, dest, n);
        int left = _outCount * 2 - n;
        if (left > 0) Array.Copy(_out, n, _out, 0, left);
        _outCount = left / 2;
        return n;
    }

    /// <summary>Drops the queued output.</summary>
    public void ClearOutput() => _outCount = 0;
}
