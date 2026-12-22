namespace PceCore;

// The CD-ROM² unit is not emulated yet: this is the interface the console calls (always null for HuCard games).
#pragma warning disable IDE0060 // the stub's parameters

/// <summary>
/// The CD-ROM² unit attached to the console's expansion bus: its 64 KB of RAM (pages 80h-87h), the Super System Card's 192 KB
/// (68h-7Fh), the CD interface and ADPCM registers at 1800h-1BFFh, the backup RAM lock, CD-DA and ADPCM sound and IRQ2.
/// </summary>
public sealed partial class PceCd
{
    readonly Pce _owner;

    internal PceCd(Pce owner) { _owner = owner; }

    /// <summary>The unit asks for IRQ2.</summary>
    public bool Irq => false;

    internal byte ReadPage(int page, int off) => 0xFF;
    internal void WritePage(int page, int off, byte v) { }
    internal byte PeekPage(int page, int off) => 0xFF;
    internal byte ReadRegister(int off) => 0xFF;
    internal void WriteRegister(int off, byte v) { }
    internal void Advance(int masterClocks) { }
    internal void MixSample(ref float left, ref float right) { }
    internal Pce Owner => _owner;

    /// <summary>The unit's 64 KB of RAM.</summary>
    public byte[] Ram { get; } = new byte[0x10000];
    /// <summary>The Super System Card's 192 KB (empty with an older card).</summary>
    public byte[] SuperRam { get; } = [];
    /// <summary>The System Card the game runs on (0 = BeamRacer's own).</summary>
    public uint BiosId => 0;
    internal bool CanUseBios(uint id) => id == 0;
    internal void UseBios(uint id) { }
    internal void AfterStateLoad() { }
    internal bool IsConsistent() => true;
    internal void Hash(Action<byte[]> bytes, Action<long> word) => bytes(Ram);
}
