namespace AtariCore;

/// <summary>
/// Mikey, the Lynx's system chip (Epyx "Handy" hardware notes): eight timers that count 1 to 64 µs clocks or each other's borrows
/// (0 → 2 → 4; 1 → 3 → 5 → 7 → audio 0 → 1 → 2 → 3), the interrupt register, the four audio channels (each a timer with a
/// 12-bit feedback shift register, signed volume, integrate mode, the Lynx II's stereo enables), the display DMA (102 lines of
/// 80 bytes from DISPADR, line by line on timer 0's borrows, the frame on timer 2's) through the 16 green / blue-red palette
/// registers, the serial port (ComLynx: a byte sent is heard back by the sender, as with no other Lynx on the cable) and the
/// I/O pins that address the cartridge.
/// </summary>
public sealed partial class Mikey
{
    // timers 0-7: backup, control A, count, control B (status)
    public readonly byte[] TBackup = new byte[8], TCtlA = new byte[8], TCount = new byte[8], TCtlB = new byte[8];
    public readonly int[] TPhase = new int[8];
    // audio channels 0-3
    public readonly sbyte[] AVolume = new sbyte[4], AOutput = new sbyte[4];
    public readonly byte[] AFeedback = new byte[4], ABackup = new byte[4], ACtl = new byte[4], ACount = new byte[4], AOther = new byte[4];
    public readonly int[] AShift = new int[4], APhase = new int[4];
    public readonly byte[] Atten = new byte[4];
    public byte Stereo, Pan;

    public byte Pending;
    public byte DispCtl, PBackup, IoDir, IoDat, SysCtl1, SerCtl;
    public int DispAdr;
    public readonly byte[] Green = new byte[16], BlueRed = new byte[16];
    /// <summary>A byte on its way through the serial port, and the bit times left until it is sent / heard back.</summary>
    public int SerialCount, SerialData;
    public bool TxBusy, RxReady, RxOverrun;
    public byte RxData;
    /// <summary>The cartridge EEPROM's data output (read on IODAT bit 4).</summary>
    public bool EepromOut;

    /// <summary>Raised on timer 0's borrow (a line) and timer 2's (a frame).</summary>
    public bool LineEvent, FrameEvent;

    public void PowerOn()
    {
        Array.Clear(TBackup); Array.Clear(TCtlA); Array.Clear(TCount); Array.Clear(TCtlB); Array.Clear(TPhase);
        Array.Clear(AVolume); Array.Clear(AOutput); Array.Clear(AFeedback); Array.Clear(ABackup); Array.Clear(ACtl); Array.Clear(ACount);
        Array.Clear(AOther); Array.Clear(AShift); Array.Clear(APhase);
        Array.Fill(Atten, (byte)0xFF);
        Stereo = 0; Pan = 0;
        Pending = 0; DispCtl = 0; PBackup = 0; IoDir = 0; IoDat = 0; SysCtl1 = 0; SerCtl = 0;
        DispAdr = 0;
        Array.Clear(Green); Array.Clear(BlueRed);
        SerialCount = 0; SerialData = 0; TxBusy = RxReady = RxOverrun = false; RxData = 0;
        LineEvent = FrameEvent = false;
    }

    public bool Irq => Pending != 0;

    // ---------------------------------------------------------------- the 1 µs clock

    /// <summary>One microsecond: the timers whose clocks tick count.</summary>
    public void Microsecond()
    {
        for (int t = 0; t < 8; t++)
        {
            int sel = TCtlA[t] & 7;
            if (sel == 7 || (TCtlA[t] & 0x08) == 0) continue;
            if (++TPhase[t] < 1 << sel) continue;
            TPhase[t] = 0;
            CountTimer(t);
        }
        for (int c = 0; c < 4; c++)
        {
            int sel = ACtl[c] & 7;
            if (sel == 7 || (ACtl[c] & 0x08) == 0) continue;
            if (++APhase[c] < 1 << sel) continue;
            APhase[c] = 0;
            CountAudio(c);
        }
    }

    void CountTimer(int t)
    {
        if ((TCtlB[t] & 0x08) != 0 && (TCtlA[t] & 0x10) == 0) return; // done and not reloading: stopped
        if (TCount[t] != 0) { TCount[t]--; return; }
        // borrow
        TCtlB[t] |= 0x08;
        if ((TCtlA[t] & 0x10) != 0) TCount[t] = TBackup[t];
        if ((TCtlA[t] & 0x80) != 0) Pending |= (byte)(1 << t);
        switch (t)
        {
            case 0: LineEvent = true; break;
            case 2: FrameEvent = true; break;
            case 4: SerialTick(); break;
            default: break;
        }
        Linked(t);
    }

    /// <summary>A borrow passed on to the timer linked after <paramref name="t"/> (audio channels are 8-11).</summary>
    void Linked(int t)
    {
        int next = t switch { 0 => 2, 2 => 4, 1 => 3, 3 => 5, 5 => 7, 7 => 8, 8 => 9, 9 => 10, 10 => 11, 11 => 1, _ => -1 };
        if (next < 0) return;
        if (next < 8) { if ((TCtlA[next] & 7) == 7 && (TCtlA[next] & 0x08) != 0) CountTimer(next); }
        else { int c = next - 8; if ((ACtl[c] & 7) == 7 && (ACtl[c] & 0x08) != 0) CountAudio(c); }
    }

    void CountAudio(int c)
    {
        if ((AOther[c] & 0x08) != 0 && (ACtl[c] & 0x10) == 0) return;
        if (ACount[c] != 0) { ACount[c]--; return; }
        AOther[c] |= 0x08;
        if ((ACtl[c] & 0x10) != 0) ACount[c] = ABackup[c];
        // the shift register: the new bit 0 is the inverted XOR of the taps
        int s = AShift[c], fb = AFeedback[c];
        int taps = (s & fb & 0x3F) | ((fb & 0x40) != 0 ? s >> 1 & 0x40 : 0) | ((fb & 0x80) != 0 ? s >> 3 & 0x80 : 0)
            | ((ACtl[c] & 0x80) != 0 ? s >> 3 & 0x100 : 0);
        int bit = (System.Numerics.BitOperations.PopCount((uint)taps) & 1) ^ 1;
        s = ((s << 1) | bit) & 0xFFF;
        AShift[c] = s;
        int vol = AVolume[c];
        if ((ACtl[c] & 0x20) != 0) AOutput[c] = (sbyte)Math.Clamp(AOutput[c] + (bit != 0 ? vol : -vol), -128, 127);
        else AOutput[c] = (sbyte)(bit != 0 ? vol : -vol);
        Linked(8 + c);
    }

    // ---------------------------------------------------------------- serial (ComLynx with no other Lynx)

    void SerialTick()
    {
        if (!TxBusy) return;
        if (--SerialCount > 0) return;
        TxBusy = false;
        // the sender hears its own byte on the cable
        if (RxReady) RxOverrun = true;
        RxData = (byte)SerialData;
        RxReady = true;
        UpdateSerialIrq();
    }

    void UpdateSerialIrq()
    {
        bool irq = (SerCtl & 0x80) != 0 && !TxBusy || (SerCtl & 0x40) != 0 && RxReady;
        if (irq) Pending |= 0x10;
    }

    // ---------------------------------------------------------------- registers

    public byte Read(int a)
    {
        int r = a & 0xFF;
        if (r < 0x20)
        {
            int t = r >> 2;
            return (r & 3) switch { 0 => TBackup[t], 1 => TCtlA[t], 2 => TCount[t], _ => TCtlB[t] };
        }
        if (r < 0x40)
        {
            int c = (r - 0x20) >> 3;
            return (r & 7) switch
            {
                0 => (byte)AVolume[c], 1 => AFeedback[c], 2 => (byte)AOutput[c], 3 => (byte)AShift[c], 4 => ABackup[c],
                5 => ACtl[c], 6 => ACount[c], _ => (byte)((AShift[c] >> 4 & 0xF0) | (AOther[c] & 0x0F)),
            };
        }
        if (r is >= 0x40 and < 0x44) return Atten[r - 0x40];
        switch (r)
        {
            case 0x44: return Pan;
            case 0x50: return Stereo;
            case 0x80: case 0x81: return Pending;
            case 0x88: return 1;     // MIKEYHREV
            case 0x8A: return IoDir;
            case 0x8B: return (byte)((IoDat & IoDir) | (EepromOut && (IoDir & 0x10) == 0 ? 0x10 : 0)); // inputs: the EEPROM's data on AUDIN
            case 0x8C:
                return (byte)((!TxBusy ? 0xA0 : 0) | (RxReady ? 0x40 : 0) | (RxOverrun ? 0x08 : 0));
            case 0x8D:
                RxReady = false;
                return RxData;
            case 0x92: return DispCtl;
            case 0x93: return PBackup;
            case 0x94: return (byte)DispAdr;
            case 0x95: return (byte)(DispAdr >> 8);
            default:
                if (r is >= 0xA0 and < 0xB0) return Green[r - 0xA0];
                if (r is >= 0xB0 and < 0xC0) return BlueRed[r - 0xB0];
                return 0xFF;
        }
    }

    /// <summary>A write; returns true when it is CPUSLEEP (the CPU waits for the sprite engine or an interrupt).</summary>
    public bool Write(int a, byte v, LynxCart cart)
    {
        int r = a & 0xFF;
        if (r < 0x20)
        {
            int t = r >> 2;
            switch (r & 3)
            {
                case 0: TBackup[t] = v; break;
                case 1:
                    TCtlA[t] = (byte)(v & 0xBF);
                    if ((v & 0x40) != 0) TCtlB[t] &= 0xF7; // reset timer done
                    break;
                case 2: TCount[t] = v; break;
                default: TCtlB[t] = v; break;
            }
            return false;
        }
        if (r < 0x40)
        {
            int c = (r - 0x20) >> 3;
            switch (r & 7)
            {
                case 0: AVolume[c] = (sbyte)v; break;
                case 1: AFeedback[c] = v; break;
                case 2: AOutput[c] = (sbyte)v; break;
                case 3: AShift[c] = (AShift[c] & 0xF00) | v; break;
                case 4: ABackup[c] = v; break;
                case 5:
                    ACtl[c] = (byte)(v & 0xBF);
                    if ((v & 0x40) != 0) AOther[c] &= 0xF7;
                    break;
                case 6: ACount[c] = v; break;
                default:
                    AShift[c] = (AShift[c] & 0xFF) | (v & 0xF0) << 4;
                    AOther[c] = (byte)(v & 0x0F);
                    break;
            }
            return false;
        }
        if (r is >= 0x40 and < 0x44) { Atten[r - 0x40] = v; return false; }
        switch (r)
        {
            case 0x44: Pan = v; break;
            case 0x50: Stereo = v; break;
            case 0x80: Pending &= (byte)~v; break;
            case 0x81: Pending |= v; break;
            case 0x87:
                SysCtl1 = v;
                cart.SetStrobe((v & 1) != 0, (IoDat & 2) != 0);
                break;
            case 0x8A: IoDir = v; break;
            case 0x8B: IoDat = v; break;
            case 0x8C:
                SerCtl = v;
                if ((v & 0x08) != 0) RxOverrun = false;
                UpdateSerialIrq();
                break;
            case 0x8D:
                SerialData = v;
                TxBusy = true;
                SerialCount = 11; // 11 bits, one on each of timer 4's borrows
                break;
            case 0x91: return true; // CPUSLEEP
            case 0x92: DispCtl = v; break;
            case 0x93: PBackup = v; break;
            case 0x94: DispAdr = (DispAdr & 0xFF00) | v; break;
            case 0x95: DispAdr = (DispAdr & 0x00FF) | v << 8; break;
            default:
                if (r is >= 0xA0 and < 0xB0) Green[r - 0xA0] = v;
                else if (r is >= 0xB0 and < 0xC0) BlueRed[r - 0xB0] = v;
                break;
        }
        return false;
    }

    /// <summary>The ARGB colour of pen <paramref name="pen"/> (4 bits each of red, green, blue).</summary>
    public uint Colour(int pen)
    {
        int g = Green[pen] & 0x0F, b = BlueRed[pen] >> 4, r = BlueRed[pen] & 0x0F;
        return 0xFF000000u | (uint)(r * 17) << 16 | (uint)(g * 17) << 8 | (uint)(b * 17);
    }

    /// <summary>The frame rate the timers give: timer 0's period times timer 2's count.</summary>
    public double FrameRate
    {
        get
        {
            int sel = TCtlA[0] & 7;
            if (sel == 7 || (TCtlA[0] & 0x08) == 0 || (TCtlA[2] & 0x08) == 0) return 1e6 / 159 / 105;
            double line = (TBackup[0] + 1) * (double)(1 << sel);
            double rate = 1e6 / line / (TBackup[2] + 1);
            return rate is > 20 and < 200 ? rate : 1e6 / 159 / 105;
        }
    }

    public bool IsConsistent() => TPhase.All(p => p is >= 0 and < 64) && APhase.All(p => p is >= 0 and < 64) && AShift.All(s => s is >= 0 and < 0x1000)
        && DispAdr is >= 0 and < 0x10000 && SerialCount is >= -1 and < 100;
}
