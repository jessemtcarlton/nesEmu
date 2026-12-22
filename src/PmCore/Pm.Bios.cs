using NesCore;
using NesCore.Systems;

namespace PmCore;

// The BIOS: the built-in one (PmBuiltInBios) or the user's original bios.min, and its identity for states, movies and netplay
// (IBiosCore). The built-in BIOS's traps carry out what the BIOS page documents for each system call; calls whose effect is not
// documented beyond "??" (cartridge eject, development card, the "CPU speed" pair) do nothing.
public sealed partial class Pm : IBiosCore
{
    /// <summary>The original BIOS image the next <see cref="Load"/> uses (the host's choice, from <see cref="PmBios.ForGame"/>),
    /// or null for BeamRacer's built-in one.</summary>
    [NonState] public byte[]? OriginalBios;

    /// <summary>The BIOS running now: 0 = built-in, else the CRC32 of the original.</summary>
    [NonState] uint _biosId;

    /// <summary>The BIOS identity saved with states (equal to <see cref="_biosId"/> while running).</summary>
    uint _stateBiosId;

    /// <summary>0 = the built-in BIOS, else the CRC32 of the user's original; null with no game loaded.</summary>
    public uint? BiosId => IsLoaded ? _biosId : null;

    /// <summary>The built-in BIOS runs (its traps are live).</summary>
    public bool BuiltInBios => _biosId == BiosIds.BuiltIn;

    public bool UseBios(uint id)
    {
        if (!IsLoaded) return false;
        if (id == _biosId) return true;
        byte[]? image = null;
        if (id != BiosIds.BuiltIn)
        {
            image = PmBios.Find(null);
            if (image == null || Cartridge.Crc32Of(image) != id) return false;
        }
        SetBios(image);
        return true;
    }

    void SetBios(byte[]? image)
    {
        _bios = image ?? PmBuiltInBios.Image;
        _biosId = image == null ? BiosIds.BuiltIn : Cartridge.Crc32Of(image);
        _stateBiosId = _biosId;
    }

    /// <summary>Trap <paramref name="id"/> of the built-in BIOS (0 = reset set-up, else the system call with that vector
    /// number); returns the extra clocks it took.</summary>
    internal int Trap(byte id)
    {
        var c = Cpu;
        int clocks = 16;
        switch (id)
        {
            case 0x00: BiosInit(); clocks = 200; break;
            case 0x21: // suspend
            case 0x24: // shutdown: off until the power key
                _lcdOn = false;
                _poweredOff = true;
                break;
            case 0x22: _lcdOn = false; c.Halted = true; break; // sleep
            case 0x23: c.Halted = true; break; // sleep with the display on
            case 0x26: SetDefaultContrast(c.A); break;
            case 0x27: // contrast up (Z clear) or down (Z set) by one; A = 0 done, FFh at the limit
            {
                bool down = (StackedSc() & Minx.FlagZ) != 0;
                int next = _defaultContrast + (down ? -1 : 1);
                if (next is < 0 or > 0x3F) c.A = 0xFF;
                else { SetDefaultContrast((byte)next); c.A = 0; }
                break;
            }
            case 0x28: _lcdContrast = _defaultContrast; break;
            case 0x29: c.A = _defaultContrast; break;
            case 0x2A: _lcdContrast = (byte)(c.A & 0x3F); break;
            case 0x2B: _lcdOn = true; break;
            case 0x2C: InitLcd(); clocks = 400; break;
            case 0x2D: _lcdOn = false; break;
            case 0x2E: if ((_io[0x01] & 0x80) == 0) _io[0x01] |= 0xC0; break;
            case 0x2F: _io[0x01] &= 0x3F; break;
            case 0x30: case 0x37: _io[0x24] &= 0xFD; UpdateIrq(); break; // cartridge eject interrupt off
            case 0x31: _io[0x24] |= 0x02; UpdateIrq(); break;
            case 0x3B: _io[0x71] |= 0x04; break; // cartridge power off
            case 0x3C: _io[0x71] &= 0xFB; break;
            case 0x3D: SetStackedZ((ReadIo(0x53, true) & 2) != 0); break; // Z: no cartridge
            case 0x3E: clocks += CompareStructure(); break;
            case 0x3F: _io[0x81] = (byte)((_io[0x81] & 0xF1) | (c.A & 7) << 1); _prcFrame = 0; break;
            case 0x40: c.A = (byte)((_io[0x81] >> 1) & 7); break;
            case 0x41: SetStackedZ(true); break; // not a multi-game cartridge
            case 0x4C: // IR pulse: [Y] = 2, wait B x 16 clocks, [Y] = 0
            {
                uint y = (uint)c.YP << 16 | c.IY;
                CpuWrite(y, 2);
                clocks += c.B * 16;
                CpuWrite(y, 0);
                break;
            }
        }
        return clocks;
    }

    /// <summary>What the cartridge finds at its reset entry: the page registers 0, contrast and LCD set up, both oscillators,
    /// the 256 Hz timer and the second counter running.</summary>
    void BiosInit()
    {
        Cpu.EP = Cpu.XP = Cpu.YP = 0;
        _io[0x00] = (byte)(_defaultContrast << 2 | 3);
        _io[0x19] = 0x30;
        _io[0x40] = 0x01;
        _io[0x08] = 0x01;
        InitLcd();
    }

    void SetDefaultContrast(byte v)
    {
        _defaultContrast = (byte)(v & 0x3F);
        _lcdContrast = _defaultContrast;
        _io[0x00] = (byte)((_io[0x00] & 3) | _defaultContrast << 2);
    }

    /// <summary>The SC the system call's INT pushed (the caller's flags; RETE restores it).</summary>
    byte StackedSc() => Peek(Cpu.SP);

    void SetStackedZ(bool z)
    {
        byte sc = Peek(Cpu.SP);
        CpuWrite(Cpu.SP, (byte)(z ? sc | Minx.FlagZ : sc & ~Minx.FlagZ));
    }

    uint Read24(uint a) => (uint)(Peek(a) | Peek(a + 1) << 8 | Peek(a + 2) << 16);

    /// <summary>System call 3Eh: [X] = { type, 24-bit address to write FFh to, 24-bit address to compare, value, 24-bit
    /// subroutine }. Type 0 returns A = 1 when equal; type 1 calls the subroutine with the comparison's flags pushed (it takes
    /// them with POP SC-style byte pops).</summary>
    int CompareStructure()
    {
        var c = Cpu;
        uint x = (uint)c.XP << 16 | c.IX;
        byte type = Peek(x);
        uint write = Read24(x + 1), compare = Read24(x + 4), sub = Read24(x + 8);
        byte value = Peek(x + 7);
        CpuWrite(write & 0xFFFFFF, 0xFF);
        bool equal = CpuRead(compare & 0xFFFFFF) == value;
        if (type == 0) c.A = (byte)(equal ? 1 : 0);
        else if (type == 1) c.CallWithByte(sub & 0x7FFFFF, (byte)(equal ? c.SC | Minx.FlagZ : c.SC & ~Minx.FlagZ));
        return 40;
    }
}
