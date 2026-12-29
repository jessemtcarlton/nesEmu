namespace AtariCore;

/// <summary>
/// Suzy, the Lynx's sprite and math chip (Epyx "Handy" hardware notes): the sprite engine walks the chain of sprite control
/// blocks (SCBs) from SCBNEXT, reloading as each block's SPRCTL1 says (size, stretch, tilt, the pen index table), and draws each
/// sprite's lines (literal or packed, 1-4 bits a pixel) in its four quadrants around the origin, scaled by the 8.8 sizes, with
/// stretch and tilt per line, flips, the eight sprite types and the collision buffer and depository. The math unit multiplies
/// 16 x 16 (signed or not, optionally accumulating) and divides 32 / 16. Also the joystick, the switches and the cartridge port.
/// </summary>
public sealed partial class Suzy
{
    // the sprite registers (FC00h-FC2Fh), 16 bits each
    public int TmpAdr, TiltAcum, HOff, VOff, VidBas, CollBas, VidAdr, CollAdr, ScbNext, SprDLine, HPosStrt, VPosStrt;
    public int SprHSiz, SprVSiz, Stretch, Tilt, SprDOff, SprVPos, CollOff, VSizAcum, HSizOff = 0x7F, VSizOff = 0x7F, ScbAdr, ProcAdr;
    public byte SprCtl0, SprCtl1, SprColl, SprInit, SprSys, SuzyBusEn;
    public readonly byte[] PenIndex = new byte[16];
    // math: ABCD, EFGH, JKLM, NP
    public byte MathA, MathB, MathC, MathD, MathE, MathF, MathG, MathH, MathJ, MathK, MathL, MathM, MathN, MathP;
    public bool MathCarry, MathWarning;
    public byte Joystick, Switches;
    /// <summary>Sprite engine run requested (SPRGO) and the bus time its last run took (16 MHz ticks).</summary>
    public bool Go;

    [NesCore.NonState] Func<int, byte> _read = _ => 0;
    [NesCore.NonState] Action<int, byte> _write = (_, _) => { };

    public void Attach(Func<int, byte> read, Action<int, byte> write) { _read = read; _write = write; }

    public void PowerOn()
    {
        TmpAdr = TiltAcum = HOff = VOff = VidBas = CollBas = VidAdr = CollAdr = ScbNext = SprDLine = HPosStrt = VPosStrt = 0;
        SprHSiz = SprVSiz = Stretch = Tilt = SprDOff = SprVPos = CollOff = VSizAcum = ScbAdr = ProcAdr = 0;
        HSizOff = VSizOff = 0x7F;
        SprCtl0 = SprCtl1 = SprColl = SprInit = SprSys = SuzyBusEn = 0;
        Array.Clear(PenIndex);
        MathA = MathB = MathC = MathD = MathE = MathF = MathG = MathH = MathJ = MathK = MathL = MathM = MathN = MathP = 0;
        MathCarry = MathWarning = false;
        Joystick = 0; Switches = 0;
        Go = false;
    }

    // ---------------------------------------------------------------- registers

    ref int Reg16(int r)
    {
        switch (r >> 1)
        {
            case 0x00: return ref TmpAdr;
            case 0x01: return ref TiltAcum;
            case 0x02: return ref HOff;
            case 0x03: return ref VOff;
            case 0x04: return ref VidBas;
            case 0x05: return ref CollBas;
            case 0x06: return ref VidAdr;
            case 0x07: return ref CollAdr;
            case 0x08: return ref ScbNext;
            case 0x09: return ref SprDLine;
            case 0x0A: return ref HPosStrt;
            case 0x0B: return ref VPosStrt;
            case 0x0C: return ref SprHSiz;
            case 0x0D: return ref SprVSiz;
            case 0x0E: return ref Stretch;
            case 0x0F: return ref Tilt;
            case 0x10: return ref SprDOff;
            case 0x11: return ref SprVPos;
            case 0x12: return ref CollOff;
            case 0x13: return ref VSizAcum;
            case 0x14: return ref HSizOff;
            case 0x15: return ref VSizOff;
            case 0x16: return ref ScbAdr;
            default: return ref ProcAdr;
        }
    }

    public byte Read(int a, Func<byte> cartRead)
    {
        int r = a & 0xFF;
        if (r < 0x30)
        {
            int v = Reg16(r);
            return (byte)((r & 1) == 0 ? v : v >> 8);
        }
        switch (r)
        {
            case 0x52: return MathD;
            case 0x53: return MathC;
            case 0x54: return MathB;
            case 0x55: return MathA;
            case 0x56: return MathP;
            case 0x57: return MathN;
            case 0x60: return MathH;
            case 0x61: return MathG;
            case 0x62: return MathF;
            case 0x63: return MathE;
            case 0x6C: return MathM;
            case 0x6D: return MathL;
            case 0x6E: return MathK;
            case 0x6F: return MathJ;
            case 0x80: return SprCtl0;
            case 0x81: return SprCtl1;
            case 0x82: return SprColl;
            case 0x88: return 1; // SUZYHREV
            case 0x92:
                return (byte)((MathWarning ? 0x40 : 0) | (MathCarry ? 0x20 : 0) | (SprSys & 0x18));
            case 0xB0:
                {
                    int j = Joystick;
                    if ((SprSys & 0x08) != 0) // left-handed: the pad turned round
                        j = (j & 0x0F) | (j & 0x80) >> 1 | (j & 0x40) << 1 | (j & 0x20) >> 1 | (j & 0x10) << 1;
                    return (byte)j;
                }
            case 0xB1: return Switches;
            case 0xB2: case 0xB3: return cartRead();
            default: return 0xFF;
        }
    }

    public void Write(int a, byte v)
    {
        int r = a & 0xFF;
        if (r < 0x30)
        {
            ref int reg = ref Reg16(r);
            // a write to the low byte clears the high byte (the hardware's convention for these registers)
            if ((r & 1) == 0) reg = v;
            else reg = (reg & 0xFF) | v << 8;
            return;
        }
        switch (r)
        {
            case 0x52: MathD = v; MathC = 0; break;
            case 0x53: MathC = v; break;
            case 0x54: MathB = v; MathA = 0; break;
            case 0x55: MathA = v; Multiply(); break;
            case 0x56: MathP = v; MathN = 0; break;
            case 0x57: MathN = v; break;
            case 0x60: MathH = v; MathG = 0; break;
            case 0x61: MathG = v; break;
            case 0x62: MathF = v; MathE = 0; break;
            case 0x63: MathE = v; Divide(); break;
            case 0x6C: MathM = v; MathL = 0; break;
            case 0x6D: MathL = v; break;
            case 0x6E: MathK = v; MathJ = 0; break;
            case 0x6F: MathJ = v; break;
            case 0x80: SprCtl0 = v; break;
            case 0x81: SprCtl1 = v; break;
            case 0x82: SprColl = v; break;
            case 0x83: SprInit = v; break;
            case 0x90: SuzyBusEn = v; break;
            case 0x91: Go = (v & 1) != 0; break;
            case 0x92: SprSys = v; break;
            default: break;
        }
    }

    void Multiply()
    {
        int ab = MathA << 8 | MathB, cd = MathC << 8 | MathD;
        long result;
        if ((SprSys & 0x80) != 0) result = (long)(short)ab * (short)cd;
        else result = (long)ab * cd;
        uint r = (uint)result;
        MathE = (byte)(r >> 24); MathF = (byte)(r >> 16); MathG = (byte)(r >> 8); MathH = (byte)r;
        if ((SprSys & 0x40) != 0)
        {
            uint jklm = (uint)(MathJ << 24 | MathK << 16 | MathL << 8 | MathM);
            ulong sum = (ulong)jklm + r;
            MathCarry = sum > 0xFFFFFFFF;
            jklm = (uint)sum;
            MathJ = (byte)(jklm >> 24); MathK = (byte)(jklm >> 16); MathL = (byte)(jklm >> 8); MathM = (byte)jklm;
        }
    }

    void Divide()
    {
        uint efgh = (uint)(MathE << 24 | MathF << 16 | MathG << 8 | MathH);
        uint np = (uint)(MathN << 8 | MathP);
        uint q, rem;
        if (np == 0) { q = 0xFFFFFFFF; rem = 0; MathWarning = true; }
        else { q = efgh / np; rem = efgh % np; MathWarning = false; }
        MathA = (byte)(q >> 24); MathB = (byte)(q >> 16); MathC = (byte)(q >> 8); MathD = (byte)q;
        MathJ = (byte)(rem >> 24); MathK = (byte)(rem >> 16); MathL = (byte)(rem >> 8); MathM = (byte)rem;
    }

    // ---------------------------------------------------------------- the sprite engine

    int Read16(int a) => _read(a & 0xFFFF) | _read((a + 1) & 0xFFFF) << 8;

    /// <summary>Draws the whole chain of sprites from SCBNEXT. Returns the 16 MHz ticks the bus was busy (the CPU sleeps).</summary>
    public int RunSprites()
    {
        Go = false;
        int ticks = 0;
        for (int guard = 0; guard < 4096 && (ScbNext & 0xFF00) != 0; guard++)
        {
            ScbAdr = ScbNext;
            int p = ScbAdr;
            SprCtl0 = _read(p); SprCtl1 = _read(p + 1); SprColl = _read(p + 2);
            ScbNext = Read16(p + 3);
            p += 5;
            ticks += 5 * 3;
            if ((SprCtl1 & 0x04) != 0) continue; // skip this sprite
            SprDLine = Read16(p); HPosStrt = Read16(p + 2); VPosStrt = Read16(p + 4);
            p += 6;
            int reload = SprCtl1 >> 4 & 3;
            if (reload >= 1) { SprHSiz = Read16(p); SprVSiz = Read16(p + 2); p += 4; }
            if (reload >= 2) { Stretch = Read16(p); p += 2; }
            if (reload >= 3) { Tilt = Read16(p); p += 2; }
            if ((SprCtl1 & 0x08) == 0)
            {
                for (int i = 0; i < 8; i++)
                {
                    byte b = _read(p + i);
                    PenIndex[i * 2] = (byte)(b >> 4);
                    PenIndex[i * 2 + 1] = (byte)(b & 0x0F);
                }
                p += 8;
            }
            ticks += (p - ScbAdr) * 3;
            if (_scbLog != null) LogSprite(); // the sprite viewer (Suzy.Inspect.cs)
            ticks += DrawSprite();
        }
        return ticks;
    }

    int _collMax;

    /// <summary>One sprite's four quadrants. Returns the ticks it took.</summary>
    int DrawSprite()
    {
        int bpp = (SprCtl0 >> 6) + 1;
        bool hflip = (SprCtl0 & 0x20) != 0, vflip = (SprCtl0 & 0x10) != 0;
        int type = SprCtl0 & 7;
        if (_owner != null) SpriteStarted(type);
        bool literal = (SprCtl1 & 0x80) != 0;
        bool collide = (SprColl & 0x20) == 0 && (SprSys & 0x20) == 0 && type is not (1 or 5);
        int collNum = SprColl & 0x0F;
        _collMax = 0;
        int x0 = (short)(HPosStrt - HOff), y0 = (short)(VPosStrt - VOff);
        // the quadrant order: down-right, up-right, up-left, down-left; the start one from SPRCTL1 bits 1 (up) and 0 (left)
        int start = (SprCtl1 & 3) switch { 0 => 0, 2 => 1, 3 => 2, _ => 3 };
        int data = SprDLine;
        int ticks = 0;
        for (int qi = 0; qi < 4; qi++)
        {
            int quadrant = (start + qi) & 3;
            int hdir = quadrant is 0 or 1 ? 1 : -1, vdir = quadrant is 0 or 3 ? 1 : -1;
            if (hflip) hdir = -hdir;
            if (vflip) vdir = -vdir;
            int y = vdir > 0 ? y0 : y0 - 1;
            int xStart = x0;
            int tiltAcc = 0;
            int vacc = VSizOff;
            int hsiz = SprHSiz, vsiz = SprVSiz;
            while (true)
            {
                int offset = _read(data & 0xFFFF);
                if (offset == 0) { WriteCollision(collide); return ticks; } // end of the sprite
                if (offset == 1) { data++; break; }                          // the next quadrant
                int lineData = data + 1, lineEnd = data + offset;
                data += offset;
                ticks += offset * 3;
                vacc += vsiz;
                int count = vacc >> 8;
                vacc &= 0xFF;
                for (int rep = 0; rep < count; rep++)
                {
                    if (y is >= 0 and < 102)
                        ticks += DrawLine(lineData, lineEnd, bpp, literal, xStart + (hdir > 0 ? 0 : -1), y, hdir, hsiz, type, collide, collNum);
                    y += vdir;
                    // stretch and tilt per destination line
                    hsiz = (hsiz + Stretch) & 0xFFFF;
                    if ((SprSys & 0x10) != 0) vsiz = (vsiz + Stretch) & 0xFFFF;
                    tiltAcc += (short)Tilt;
                    xStart += tiltAcc >> 8;
                    tiltAcc &= 0xFF;
                }
            }
        }
        WriteCollision(collide);
        return ticks;
    }

    void WriteCollision(bool collide)
    {
        if (collide) _write((ScbAdr + CollOff) & 0xFFFF, (byte)_collMax);
    }

    /// <summary>One destination line of one source line. Returns the ticks.</summary>
    int DrawLine(int p, int end, int bpp, bool literal, int x, int y, int hdir, int hsiz, int type, bool collide, int collNum)
    {
        int bitPos = 0;
        int haccum = HSizOff;
        int ticks = 0;
        int totalBits = (end - p) * 8;
        int Bits(int n)
        {
            int v = 0;
            for (int i = 0; i < n; i++)
            {
                int byteIndex = bitPos >> 3;
                int bit = (_read((p + byteIndex) & 0xFFFF) >> (7 - (bitPos & 7))) & 1;
                v = v << 1 | bit;
                bitPos++;
            }
            return v;
        }
        void Pixel(int value)
        {
            haccum += hsiz;
            int n = haccum >> 8;
            haccum &= 0xFF;
            for (int i = 0; i < n; i++)
            {
                if (x is >= 0 and < 160) Plot(x, y, PenIndex[value & 15], type, collide, collNum);
                x += hdir;
                ticks++;
            }
        }
        if (literal)
        {
            while (bitPos + bpp <= totalBits) Pixel(Bits(bpp));
            return ticks;
        }
        while (bitPos + 5 <= totalBits)
        {
            bool lit = Bits(1) != 0;
            int count = Bits(4);
            if (!lit && count == 0) break; // end of the line's data
            if (lit)
            {
                for (int i = 0; i <= count && bitPos + bpp <= totalBits; i++) Pixel(Bits(bpp));
            }
            else
            {
                if (bitPos + bpp > totalBits) break;
                int v = Bits(bpp);
                for (int i = 0; i <= count; i++) Pixel(v);
            }
        }
        return ticks;
    }

    void Plot(int x, int y, int pen, int type, bool collide, int collNum)
    {
        bool opaque = type is 0 or 1;
        if (!opaque && pen == 0) return;
        if (type is 2 or 3 && pen == 15) return; // boundary sprites: pen 15 is not drawn
        if (_plotHook != null) { _plotHook(x, y, pen); return; } // a viewer's copy of the chip draws for itself (Suzy.Inspect.cs)
        int a = (VidBas + y * 80 + (x >> 1)) & 0xFFFF;
        byte old = _read(a);
        int shift = (x & 1) == 0 ? 4 : 0;
        int cur = old >> shift & 0x0F;
        int nv = type == 6 ? cur ^ pen : pen;
        _write(a, (byte)(old & ~(0x0F << shift) | nv << shift));
        if (_owner != null) Own(x, y, type);
        if (collide && pen != 14 || collide && type is 3 or 4)
        {
            int ca = (CollBas + y * 80 + (x >> 1)) & 0xFFFF;
            byte co = _read(ca);
            int cc = co >> shift & 0x0F;
            if (cc > _collMax) _collMax = cc;
            if (type is not (0 or 2 or 7 or 6) || pen != 14) _write(ca, (byte)(co & ~(0x0F << shift) | collNum << shift));
        }
    }

    public bool IsConsistent() => PenIndex.All(p => p < 16);
}
