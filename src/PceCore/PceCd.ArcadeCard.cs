namespace PceCore;

// The Arcade Card: 2 MB of RAM reached through four ports. Each port has a 24-bit base, a 16-bit offset, a 16-bit increment
// and a control byte at 1A00h + 10h * n: +0 / +1 data, +2-+4 base, +5 / +6 offset, +7 / +8 increment, +9 control, +A a write adds
// the offset to the base. Control bit 0: step after each access; bit 1: the address is base + offset; bit 3: the offset is signed;
// bit 4: the step is added to the base (else to the offset); bits 5-6: writing the offset's low byte (20h), its high byte (40h) or
// the base's high byte (60h) adds the offset to the base. Pages 40h-43h read and write ports 0-3 (any address in the page).
// 1AE0h-1AE3h hold a 32-bit value that 1AE4h shifts (signed count, left when positive) and 1AE5h rotates; 1AFEh is the card's
// version, 1AFFh its 51h signature. All of it is (unverified): docs/cleanroom/PCECD.md.
public sealed partial class PceCd
{
    /// <summary>One Arcade Card port.</summary>
    public sealed class ArcadePort
    {
        public int Base;
        public ushort Offset, Increment;
        public byte Control;
    }

    /// <summary>The Arcade Card's four ports (empty without one).</summary>
    public ArcadePort[] ArcadePorts { get; }
    uint _arcadeShift;
    byte _arcadeShiftCount, _arcadeRotateCount;

    void ResetArcade()
    {
        foreach (var p in ArcadePorts) { p.Base = 0; p.Offset = 0; p.Increment = 0; p.Control = 0; }
        _arcadeShift = 0; _arcadeShiftCount = 0; _arcadeRotateCount = 0;
    }

    static int ArcadeAddress(ArcadePort p)
    {
        int a = p.Base;
        if ((p.Control & 0x02) != 0) a += (p.Control & 0x08) != 0 ? (short)p.Offset : p.Offset;
        return a & 0x1FFFFF;
    }

    static void ArcadeStep(ArcadePort p)
    {
        if ((p.Control & 0x01) == 0) return;
        if ((p.Control & 0x10) != 0) p.Base = (p.Base + p.Increment) & 0xFFFFFF;
        else p.Offset = (ushort)(p.Offset + p.Increment);
    }

    byte ArcadeRead(int port, bool step)
    {
        var p = ArcadePorts[port];
        byte v = ArcadeRam[ArcadeAddress(p)];
        if (step) ArcadeStep(p);
        return v;
    }

    void ArcadeWrite(int port, byte v)
    {
        var p = ArcadePorts[port];
        ArcadeRam[ArcadeAddress(p)] = v;
        ArcadeStep(p);
    }

    byte ArcadeRegister(int r)
    {
        if (r < 0x40)
        {
            var p = ArcadePorts[(r >> 4) & 3];
            return (r & 0xF) switch
            {
                0 or 1 => ArcadeRead((r >> 4) & 3, true),
                2 => (byte)p.Base, 3 => (byte)(p.Base >> 8), 4 => (byte)(p.Base >> 16),
                5 => (byte)p.Offset, 6 => (byte)(p.Offset >> 8),
                7 => (byte)p.Increment, 8 => (byte)(p.Increment >> 8),
                9 => p.Control,
                _ => 0xFF,
            };
        }
        return r switch
        {
            >= 0xE0 and <= 0xE3 => (byte)(_arcadeShift >> ((r - 0xE0) * 8)),
            0xE4 => _arcadeShiftCount,
            0xE5 => _arcadeRotateCount,
            0xFE => 0x10,
            0xFF => 0x51,
            _ => 0xFF,
        };
    }

    void ArcadeWriteRegister(int r, byte v)
    {
        if (r < 0x40)
        {
            int n = (r >> 4) & 3;
            var p = ArcadePorts[n];
            switch (r & 0xF)
            {
                case 0: case 1: ArcadeWrite(n, v); break;
                case 2: p.Base = (p.Base & 0xFFFF00) | v; break;
                case 3: p.Base = (p.Base & 0xFF00FF) | v << 8; break;
                case 4: p.Base = (p.Base & 0x00FFFF) | v << 16; if ((p.Control & 0x60) == 0x60) AddOffset(p); break;
                case 5: p.Offset = (ushort)((p.Offset & 0xFF00) | v); if ((p.Control & 0x60) == 0x20) AddOffset(p); break;
                case 6: p.Offset = (ushort)((p.Offset & 0x00FF) | v << 8); if ((p.Control & 0x60) == 0x40) AddOffset(p); break;
                case 7: p.Increment = (ushort)((p.Increment & 0xFF00) | v); break;
                case 8: p.Increment = (ushort)((p.Increment & 0x00FF) | v << 8); break;
                case 9: p.Control = (byte)(v & 0x7F); break;
                case 0xA: AddOffset(p); break;
            }
            return;
        }
        switch (r)
        {
            case >= 0xE0 and <= 0xE3:
                {
                    int sh = (r - 0xE0) * 8;
                    _arcadeShift = (_arcadeShift & ~(0xFFu << sh)) | (uint)v << sh;
                    break;
                }
            case 0xE4:
                {
                    _arcadeShiftCount = (byte)(v & 0x0F);
                    int n = (v & 0x08) != 0 ? (v & 0x0F) - 16 : v & 0x0F;
                    _arcadeShift = n >= 0 ? _arcadeShift << n : _arcadeShift >> -n;
                    break;
                }
            case 0xE5:
                {
                    _arcadeRotateCount = (byte)(v & 0x0F);
                    int n = (v & 0x08) != 0 ? (v & 0x0F) - 16 : v & 0x0F;
                    _arcadeShift = n >= 0 ? uint.RotateLeft(_arcadeShift, n) : uint.RotateRight(_arcadeShift, -n);
                    break;
                }
        }
    }

    static void AddOffset(ArcadePort p)
    {
        int off = (p.Control & 0x08) != 0 ? (short)p.Offset : p.Offset;
        p.Base = (p.Base + off) & 0xFFFFFF;
    }
}
