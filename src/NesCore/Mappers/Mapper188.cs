namespace NesCore.Mappers;

/// <summary>
/// Bandai Karaoke Studio (iNES mapper 188, NESdev wiki "INES Mapper 188"). One register at $8000-$FFFF, .LXR BBBB:
/// B = the 16 KB bank at $8000, R = 1 the console unit's internal ROM, 0 the plugged-in song cartridge, X = CIRAM A10 from
/// PPU A10 (0, vertical) or A11 (1, horizontal), L = a latch with no use. $C000-$FFFF is the internal ROM's last bank.
/// 8 KB CHR RAM. The 256 KB dumps are the 128 KB internal ROM followed by a 128 KB song cartridge; a 128 KB dump has no
/// cartridge, and its slot reads open bus (the wiki: "Properly implementing open bus is more accurate"), so the game's own
/// check finds no cartridge. $6000-$7FFF reads the microphone unit: D0 = its A button, D1 = B (0 = pressed), D2 = the
/// microphone's 1-bit level, D3-D7 open bus. The unit's A / B are player 2's A / B, the microphone the Famicom microphone key.
/// </summary>
public sealed class Mapper188 : BankedMapper
{
    const int InternalBanks16 = 8; // 128 KB console-side ROM
    byte _reg;
    [NonState] readonly int _external16; // song-cartridge banks after the internal ROM (0 = none plugged in)

    public Mapper188(Nes nes, Cartridge cart) : base(nes, cart)
    {
        _external16 = Math.Max(0, Prg8Count / 2 - InternalBanks16);
        SetChr8(0);
        Apply();
    }

    public override string Name => "Bandai Karaoke Studio";

    public override void Reset(bool hard) { if (hard) { _reg = 0; Apply(); } }

    public override void AfterStateLoad() => Apply();

    int InternalCount => Math.Min(InternalBanks16, Prg8Count / 2);

    /// <summary>True when $8000-$BFFF selects the song cartridge's slot and no cartridge is in it: open bus.</summary>
    bool SlotEmpty => (_reg & 0x10) == 0 && _external16 == 0;

    void Apply()
    {
        int b = _reg & 0x0F;
        int bank = (_reg & 0x10) != 0 ? b % InternalCount : InternalCount + (_external16 > 0 ? b % _external16 : 0);
        SetPrg16(0, bank);
        SetPrg16(2, InternalCount - 1);
        MirrorHv((_reg & 0x20) != 0);
    }

    protected override void WriteReg(ushort addr, byte value) { _reg = value; Apply(); }

    public override int CpuRead(ushort addr)
    {
        if (addr >= 0x8000) return addr < 0xC000 && SlotEmpty ? -1 : base.CpuRead(addr);
        if (addr >= 0x6000)
        {
            byte pad = Nes.Pads[1].Buttons;
            int v = Nes.OpenBus & 0xF8;
            if ((pad & Controller.A) == 0) v |= 0x01;
            if ((pad & Controller.B) == 0) v |= 0x02;
            if (Nes.MicrophoneOn) v |= 0x04;
            return v;
        }
        return -1;
    }

    public override void CpuWrite(ushort addr, byte value) { if (addr >= 0x8000) WriteReg(addr, value); }

    public override int CpuToPrgOffset(ushort addr) => addr is >= 0x8000 and < 0xC000 && SlotEmpty ? -1 : base.CpuToPrgOffset(addr);
}
