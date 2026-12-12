namespace NesCore;

/// <summary>
/// 2A03 APU. STUB — to be implemented by the APU agent.
/// CONTRACT:
///  * Step() is called once per CPU cycle (at cycle start).
///  * DMC sample fetch: call _nes.StartDmcDma() when a byte is needed; the bus later calls SetDmcReadBuffer()
///    after reading DmcReadAddress. Call _nes.StopDmcDma() when DMC is disabled via $4015.
///  * Audio output: mono float samples at SampleRate into an internal ring buffer; the frontend drains it via ReadSamples.
/// </summary>
public sealed class Apu
{
    readonly Nes _nes;
    public int SampleRate = 44100;

    public Apu(Nes nes) { _nes = nes; }

    public void Reset(bool hard) { }
    public void Step() { }

    /// <summary>$4000-$4013, $4015, $4017. Ignore other addresses.</summary>
    public void WriteRegister(ushort addr, byte value) { }
    /// <summary>$4015 read (clears frame IRQ flag).</summary>
    public byte ReadStatus() => 0;
    public byte PeekStatus() => 0;

    /// <summary>Frame counter IRQ | DMC IRQ.</summary>
    public bool Irq => false;

    public ushort DmcReadAddress => 0xC000;
    public void SetDmcReadBuffer(byte value) { }

    /// <summary>Copies up to dest.Length pending samples into dest; returns count copied.</summary>
    public int ReadSamples(float[] dest) => 0;
    public int SamplesAvailable => 0;
}
