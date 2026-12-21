namespace AtariCore;

// The TIA's write and read registers (Stella Programmer's Guide, "TIA 1A" register map). A write takes effect at the end of the
// CPU cycle that makes it: the bus runs the three colour clocks of the cycle first.
public sealed partial class Tia
{
    bool InBlank => Hc < HBlank || (LateHblank && Hc < HBlank + 8);

    /// <summary>A write to TIA register <paramref name="reg"/> (address bits 5..0).</summary>
    public void Write(int reg, byte v)
    {
        switch (reg & 0x3F)
        {
            case 0x00:
                // a new frame starts with VSYNC
                if ((v & 2) != 0 && (Vsync & 2) == 0) EndFrame();
                Vsync = v;
                break;
            case 0x01:
                if ((Vblank & 0x80) != 0 && (v & 0x80) == 0) DumpReleased = Clocks;
                if ((v & 0x40) == 0) Fire0Latched = Fire1Latched = false;
                Vblank = v;
                UpdateLatches();
                break;
            case 0x02: WsyncHold = true; break;
            case 0x03: break;                       // RSYNC: a test feature no game uses
            case 0x04: Nusiz0 = v; break;
            case 0x05: Nusiz1 = v; break;
            case 0x06: Colup0 = (byte)(v & 0xFE); break;
            case 0x07: Colup1 = (byte)(v & 0xFE); break;
            case 0x08: Colupf = (byte)(v & 0xFE); break;
            case 0x09: Colubk = (byte)(v & 0xFE); break;
            case 0x0A: Ctrlpf = v; break;
            case 0x0B: Refp0 = v; break;
            case 0x0C: Refp1 = v; break;
            case 0x0D: Pf0 = v; break;
            case 0x0E: Pf1 = v; break;
            case 0x0F: Pf2 = v; break;
            // a reset in the blanking puts a player at pixel 3 (a missile or the ball at 2); in the picture 5 (4) pixels later
            case 0x10: CntP0 = InBlank ? 157 : 155; NoMainP0 = true; break;
            case 0x11: CntP1 = InBlank ? 157 : 155; NoMainP1 = true; break;
            case 0x12: CntM0 = InBlank ? 158 : 156; NoMainM0 = true; break;
            case 0x13: CntM1 = InBlank ? 158 : 156; NoMainM1 = true; break;
            case 0x14: CntBl = InBlank ? 158 : 156; break;
            case 0x15: Audio.Control[0] = (byte)(v & 0x0F); break;
            case 0x16: Audio.Control[1] = (byte)(v & 0x0F); break;
            case 0x17: Audio.Frequency[0] = (byte)(v & 0x1F); break;
            case 0x18: Audio.Frequency[1] = (byte)(v & 0x1F); break;
            case 0x19: Audio.Volume[0] = (byte)(v & 0x0F); break;
            case 0x1A: Audio.Volume[1] = (byte)(v & 0x0F); break;
            // the vertical delay registers: writing one player's graphics copies the other's into its "old" register
            case 0x1B: Grp0New = v; Grp1Old = Grp1New; break;
            case 0x1C: Grp1New = v; Grp0Old = Grp0New; EnablOld = EnablNew; break;
            case 0x1D: Enam0 = v; break;
            case 0x1E: Enam1 = v; break;
            case 0x1F: EnablNew = v; break;
            case 0x20: Hmp0 = (byte)(v & 0xF0); break;
            case 0x21: Hmp1 = (byte)(v & 0xF0); break;
            case 0x22: Hmm0 = (byte)(v & 0xF0); break;
            case 0x23: Hmm1 = (byte)(v & 0xF0); break;
            case 0x24: Hmbl = (byte)(v & 0xF0); break;
            case 0x25: Vdelp0 = (byte)(v & 1); break;
            case 0x26: Vdelp1 = (byte)(v & 1); break;
            case 0x27: Vdelbl = (byte)(v & 1); break;
            case 0x28: Resmp0 = (byte)(v & 2); break;
            case 0x29: Resmp1 = (byte)(v & 2); break;
            case 0x2A:
                // HMOVE: 0..15 extra pulses (the HM value, signed, plus 8), one every 4 clocks
                HmoveLatch = true;
                HmoveActive = true;
                HmoveStart = Clocks + 1;
                MoveP0 = Hmp0 >> 4 ^ 8; MoveP1 = Hmp1 >> 4 ^ 8; MoveM0 = Hmm0 >> 4 ^ 8; MoveM1 = Hmm1 >> 4 ^ 8; MoveBl = Hmbl >> 4 ^ 8;
                break;
            case 0x2B: Hmp0 = Hmp1 = Hmm0 = Hmm1 = Hmbl = 0; break;
            case 0x2C: Collisions = 0; break;
            default: break;
        }
    }

    /// <summary>A read of TIA register <paramref name="reg"/> (address bits 3..0): bits 7 and 6; the others are the data bus
    /// left over from the last access (<paramref name="bus"/>).</summary>
    public byte Read(int reg, byte bus)
    {
        int hi;
        reg &= 0x0F;
        switch (reg)
        {
            case < 6: hi = (Collisions >> (2 * reg) & 1) << 7 | (Collisions >> (2 * reg + 1) & 1) << 6; break;
            case 6: hi = (Collisions >> 12 & 1) << 7; break;
            case 7: hi = (Collisions >> 13 & 1) << 7 | (Collisions >> 14 & 1) << 6; break;
            case < 12:
                {
                    int i = reg - 8;
                    bool high;
                    if ((Vblank & 0x80) != 0) high = false;                         // the capacitors are dumped
                    else if (PaddleCharge[i] > 0) high = Clocks - DumpReleased >= PaddleCharge[i];
                    else high = !InptLow[i];
                    hi = high ? 0x80 : 0;
                    break;
                }
            case 12: UpdateLatches(); hi = Fire0 || Fire0Latched ? 0 : 0x80; break;
            case 13: UpdateLatches(); hi = Fire1 || Fire1Latched ? 0 : 0x80; break;
            default: hi = 0; break;
        }
        return (byte)(hi | bus & 0x3F);
    }

    /// <summary>With VBLANK bit 6 set a press of a fire button is held until the bit is cleared.</summary>
    public void UpdateLatches()
    {
        if ((Vblank & 0x40) == 0) return;
        if (Fire0) Fire0Latched = true;
        if (Fire1) Fire1Latched = true;
    }
}
