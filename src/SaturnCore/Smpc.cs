namespace SaturnCore;

/// <summary>
/// The SMPC, the Saturn's system manager and peripheral controller (SMPC User's Manual ST-169): the command register and its
/// IREG / OREG parameters, the status flag SF and status register SR, the resettable commands (master / slave SH-2 on and off,
/// sound CPU on and off, the CD block on and off, system reset, the 320 / 352 clock change, the NMI request, reset enable and
/// disable), INTBACK (the SMPC status, the clock, the area code, then the pads with continue and break), SETSMEM (the four
/// battery-kept bytes) and SETTIME, the real-time clock counting in emulated time, and the parallel port registers (PDR, DDR,
/// IOSEL, EXLE). Registers sit on odd byte addresses (20100001h, ...) and repeat every 80h.
/// <para>A command finishes some time after it is written, as the manual's execution times say (about 30 microseconds, 300 for
/// the status part of INTBACK, 100 ms and more for SYSRES and the clock changes): <see cref="Run"/> carries it out when that
/// time has passed. Peripherals are the standard pad on each port (ID 02h in the SMPC control mode), or nothing; in the SH-2
/// direct mode the pad answers TH / TR on its data lines (<see cref="PadLines"/>).</para>
/// </summary>
public sealed class Smpc
{
    [NonState] readonly SaturnBus _m;

    public readonly byte[] Ireg = new byte[7];
    public readonly byte[] Oreg = new byte[32];
    public byte Comreg, Sr;
    public bool Sf;
    /// <summary>The four battery-kept bytes (SETSMEM).</summary>
    public readonly byte[] Smem = new byte[4];
    public byte Pdr1, Pdr2, Ddr1, Ddr2, Iosel, Exle;
    /// <summary>The command in progress (-1: none) and the master clock at which it is done.</summary>
    int _pending = -1;
    long _doneAt;
    /// <summary>INTBACK: the pads wait for a continue request (IREG0 bit 7 changed) after the status part.</summary>
    bool _awaitContinue;
    byte _continueBit;
    byte _intbackPorts;
    /// <summary>The reset button may cause an NMI (RESENAB) or not (RESDISA, the default).</summary>
    public bool ResetEnabled;
    /// <summary>SETTIME was run since the clock was powered (OREG0's STE).</summary>
    public bool TimeSet;
    /// <summary>The clock: seconds since 1 January 1980 and the master states into the current second.</summary>
    public long RtcSeconds;
    long _rtcStates;
    /// <summary>The console's area code (1 Japan, 4 North America, 0Ch Europe ...: INTBACK's OREG9).</summary>
    public byte AreaCode = 4;
    /// <summary>The pads' buttons, active high in the layout's order (see <see cref="Saturn.PadButtons"/>).</summary>
    public readonly ushort[] Pads = new ushort[2];
    /// <summary>A pad is plugged into each port.</summary>
    public readonly bool[] PadConnected = [true, true];
    /// <summary>INTBACK peripheral reads since power on (lag detection).</summary>
    public long PadReads;

    /// <summary>Command codes.</summary>
    public const byte Mshon = 0x00, Sshon = 0x02, Sshoff = 0x03, Sndon = 0x06, Sndoff = 0x07, Cdon = 0x08, Cdoff = 0x09,
        Sysres = 0x0D, Ckchg352 = 0x0E, Ckchg320 = 0x0F, Intback = 0x10, Settime = 0x16, Setsmem = 0x17, Nmireq = 0x18,
        Resenab = 0x19, Resdisa = 0x1A;

    internal Smpc(SaturnBus m) => _m = m;

    public void Reset()
    {
        Array.Clear(Ireg);
        Array.Clear(Oreg);
        Comreg = 0;
        Sr = 0;
        Sf = false;
        Pdr1 = Pdr2 = 0x7F;
        Ddr1 = Ddr2 = Iosel = Exle = 0;
        _pending = -1;
        _doneAt = 0;
        _awaitContinue = false;
        _continueBit = 0;
        ResetEnabled = false;
    }

    public bool IsConsistent() => Ireg.Length == 7 && Oreg.Length == 32 && Smem.Length == 4 && Pads.Length == 2 && PadConnected.Length == 2;

    // ------------------------------------------------------------------ registers

    /// <summary>A byte read at an SMPC address (even addresses read FFh). A read of a port's data register in the SH-2 direct
    /// mode counts as the game reading its pad (<see cref="PadReads"/>).</summary>
    public byte Read(uint a)
    {
        byte v = Peek(a);
        int r = (int)(a & 0x7F) >> 1;
        if ((a & 1) != 0 && (r == 0x3A && (Iosel & 1) != 0 || r == 0x3B && (Iosel & 2) != 0)) PadReads++;
        return v;
    }

    /// <summary>A register's value without side effects.</summary>
    public byte Peek(uint a)
    {
        int r = (int)(a & 0x7F);
        if ((r & 1) == 0) return 0xFF;
        r >>= 1;
        return r switch
        {
            >= 0x10 and < 0x30 => Oreg[r - 0x10],
            0x30 => Sr,
            0x31 => (byte)(Sf ? 1 : 0),
            0x3A => ReadPort(0, Pdr1, Ddr1),
            0x3B => ReadPort(1, Pdr2, Ddr2),
            _ => 0xFF,
        };
    }

    public void Write(uint a, byte v)
    {
        int r = (int)(a & 0x7F);
        if ((r & 1) == 0) return;
        r >>= 1;
        switch (r)
        {
            case < 7:
                Ireg[r] = v;
                if (r == 0 && _awaitContinue) IregZeroWritten(v);
                break;
            case 0x0F: Command(v); break;
            case 0x31: Sf = (v & 1) != 0; break;
            case 0x3A: Pdr1 = (byte)(v & 0x7F); break;
            case 0x3B: Pdr2 = (byte)(v & 0x7F); break;
            case 0x3C: Ddr1 = (byte)(v & 0x7F); break;
            case 0x3D: Ddr2 = (byte)(v & 0x7F); break;
            case 0x3E: Iosel = (byte)(v & 3); break;
            case 0x3F: Exle = (byte)(v & 3); break;
        }
    }

    /// <summary>A port's data register: the bits set as outputs (DDR) read as written, the others are the lines of the pad.</summary>
    byte ReadPort(int port, byte pdr, byte ddr) => (byte)((pdr & ddr) | (PadLines(port, pdr, ddr) & 0x7F & ~ddr));

    /// <summary>
    /// The standard pad's lines on a port (bits 0-3 D0-D3, 4 TL, 5 TR, 6 TH; 0 = pressed): TH and TR, where the port drives them
    /// (else pulled high), choose the buttons on D0-D3: TH 0 TR 1 Up, Down, Left, Right; TH 1 TR 0 B, C, A, Start; TH 0 TR 0 Z,
    /// Y, X, R; TH 1 TR 1 0, 0, 1, L. These are the two bytes INTBACK reports for the pad (SMPC manual), a nibble per TH / TR
    /// selection, and TH 1 TR 1 gives the ID the peripheral ID procedure reads (with TH 0: Bh, the digital pad); TL stays high.
    /// The nibble order is the public description of the pad's parallel interface (unverified against a pad). An empty port reads
    /// all high.
    /// </summary>
    byte PadLines(int port, byte pdr, byte ddr)
    {
        if (!PadConnected[port]) return 0x7F;
        bool th = (ddr & 0x40) == 0 || (pdr & 0x40) != 0, tr = (ddr & 0x20) == 0 || (pdr & 0x20) != 0;
        int p = Pads[port];
        int Bit(int button, int line) => (p >> button & 1) != 0 ? 0 : 1 << line;
        int d = (th, tr) switch
        {
            (false, true) => Bit(0, 0) | Bit(1, 1) | Bit(2, 2) | Bit(3, 3),
            (true, false) => Bit(5, 0) | Bit(6, 1) | Bit(4, 2) | Bit(12, 3),
            (false, false) => Bit(9, 0) | Bit(8, 1) | Bit(7, 2) | Bit(11, 3),
            _ => 0b0100 | Bit(10, 3),
        };
        return (byte)(0x70 | d);
    }

    void Command(byte v)
    {
        Comreg = v;
        Sf = true;
        Oreg[31] = v;
        _pending = v;
        long delay = v switch
        {
            Intback => 8600,            // about 300 microseconds for the status
            Sysres or Ckchg352 or Ckchg320 => 2_900_000, // 100 ms
            _ => 900,                   // about 30 microseconds
        };
        _doneAt = _m.Now + delay;
    }

    /// <summary>Carries out a command whose time has come and advances the clock; called by the machine as time passes.</summary>
    public void Run(long now)
    {
        if (_pending >= 0 && now >= _doneAt)
        {
            int c = _pending;
            _pending = -1;
            Execute(c);
        }
    }

    /// <summary>The master clock of the next thing the SMPC does (long.MaxValue: nothing pending).</summary>
    public long NextEvent => _pending >= 0 ? _doneAt : long.MaxValue;

    void Execute(int c)
    {
        switch (c)
        {
            case Mshon: break; // the master is always on
            case Sshon: _m.SlaveOn(true); break;
            case Sshoff: _m.SlaveOn(false); break;
            case Sndon: _m.SoundCpuOn(true); break;
            case Sndoff: _m.SoundCpuOn(false); break;
            case Cdon: _m.Cd.SetPower(true); break;
            case Cdoff: _m.Cd.SetPower(false); break;
            case Sysres: _m.SystemReset(); break;
            case Ckchg352: _m.ChangeClock(true); break;
            case Ckchg320: _m.ChangeClock(false); break;
            case Nmireq: _m.Master.Nmi(); break;
            case Resenab: ResetEnabled = true; break;
            case Resdisa: ResetEnabled = false; break;
            case Setsmem: Array.Copy(Ireg, Smem, 4); break;
            case Settime: SetTime(); break;
            case Intback: Interrupt(); return;
        }
        Oreg[31] = (byte)c;
        Sf = false;
    }

    /// <summary>The reset button: an NMI to the master SH-2 when RESENAB allowed it.</summary>
    public void ResetButton()
    {
        if (ResetEnabled) _m.Master.Nmi();
    }

    // ------------------------------------------------------------------ INTBACK

    void Interrupt()
    {
        bool status = Ireg[0] == 1;
        bool pads = (Ireg[1] & 0x08) != 0;
        _intbackPorts = Ireg[1];
        if (status)
        {
            WriteStatus();
            if (pads)
            {
                // the pads follow on a continue request
                Sr = (byte)(0x40 | 0x20 | (_intbackPorts >> 4));
                _awaitContinue = true;
                _continueBit = (byte)(Ireg[0] & 0x80);
            }
            else
            {
                Sr = 0x40 | 0x0F;
                _awaitContinue = false;
                Sf = false;
            }
            _m.Scu.Raise(Scu.IrqSystemManager);
            return;
        }
        if (pads) WritePads();
        Sf = false;
        _m.Scu.Raise(Scu.IrqSystemManager);
    }

    /// <summary>V-blank-in: an INTBACK still waiting for its continue request ends there (the SMPC manual's termination
    /// conditions for an INTBACK acquiring peripheral data: collection not completed by V-BLANK-IN, "time over"), so SF reads 0
    /// again. A game that takes the status and never asks for the pads waits on SF for that.</summary>
    public void VBlankIn()
    {
        if (!_awaitContinue) return;
        _awaitContinue = false;
        Sr &= 0x0F;
        Sf = false;
    }

    /// <summary>IREG0 written while the pads wait: bit 6 is a break, a change of bit 7 a continue.</summary>
    void IregZeroWritten(byte v)
    {
        if ((v & 0x40) != 0)
        {
            _awaitContinue = false;
            Sr &= 0x0F;
            Sf = false;
            return;
        }
        if ((v & 0x80) == _continueBit) return;
        _continueBit = (byte)(v & 0x80);
        _awaitContinue = false;
        WritePads();
        Sf = false;
        _m.Scu.Raise(Scu.IrqSystemManager);
    }

    void WriteStatus()
    {
        var o = Oreg;
        Array.Clear(o, 0, 31);
        o[0] = (byte)((TimeSet ? 0x80 : 0) | (ResetEnabled ? 0 : 0x40));
        var (year, month, day, wday, h, mi, s) = Calendar(RtcSeconds);
        o[1] = Bcd(year / 100);
        o[2] = Bcd(year % 100);
        o[3] = (byte)(wday << 4 | month);
        o[4] = Bcd(day);
        o[5] = Bcd(h);
        o[6] = Bcd(mi);
        o[7] = Bcd(s);
        o[8] = 0; // cartridge code
        o[9] = AreaCode;
        // system status 1: DOTSEL (bit 6), bits 5, 4 and 2 always set, MSHNMI, SYSRES, SNDRES (unverified: the bit values
        // when the signals are inactive)
        o[10] = (byte)((_m.Clock352 ? 0x40 : 0) | 0x34 | (_m.SoundCpuRunning ? 0 : 0x01));
        o[11] = (byte)(_m.Cd.Powered ? 0 : 0x40);
        Array.Copy(Smem, 0, o, 12, 4);
        o[31] = Intback;
    }

    /// <summary>The pads in the SMPC control mode: per port its status (F1h a pad plugged in directly, F0h nothing), the
    /// peripheral ID 02h (digital, two bytes) and the buttons, active low (Right Left Down Up Start A C B, then R X Y Z L and
    /// three bits set). A port in 0-byte mode is left out.</summary>
    void WritePads()
    {
        var o = Oreg;
        Array.Clear(o);
        int n = 0;
        for (int p = 0; p < 2; p++)
        {
            int mode = (_intbackPorts >> (4 + p * 2)) & 3;
            if (mode == 3) continue;
            if (!PadConnected[p]) { o[n++] = 0xF0; continue; }
            ushort b = Pads[p];
            o[n++] = 0xF1;
            o[n++] = 0x02;
            o[n++] = (byte)~PadByte1(b);
            o[n++] = (byte)~PadByte2(b);
        }
        // SR (SMPC manual, figure 3.13 "Peripheral Control Status"): bit 7 always 1, PDL (bit 6) 1 for the first peripheral data,
        // NPE (bit 5) 0 with nothing left, then the port modes. Quake took the data for its menus only with PDL set.
        Sr = (byte)(0xC0 | (_intbackPorts >> 4));
        PadReads++;
    }

    // the layout's order: Up Down Left Right A B C X Y Z L R Start
    static byte PadByte1(ushort b) => (byte)(
        ((b & 0x0008) != 0 ? 0x80 : 0) | ((b & 0x0004) != 0 ? 0x40 : 0) | ((b & 0x0002) != 0 ? 0x20 : 0) | ((b & 0x0001) != 0 ? 0x10 : 0)
        | ((b & 0x1000) != 0 ? 0x08 : 0) | ((b & 0x0010) != 0 ? 0x04 : 0) | ((b & 0x0040) != 0 ? 0x02 : 0) | ((b & 0x0020) != 0 ? 0x01 : 0));

    static byte PadByte2(ushort b) => (byte)(
        ((b & 0x0800) != 0 ? 0x80 : 0) | ((b & 0x0080) != 0 ? 0x40 : 0) | ((b & 0x0100) != 0 ? 0x20 : 0) | ((b & 0x0200) != 0 ? 0x10 : 0)
        | ((b & 0x0400) != 0 ? 0x08 : 0));

    // ------------------------------------------------------------------ the clock

    /// <summary>Counts the clock on by <paramref name="states"/> master states at <paramref name="clockHz"/>.</summary>
    public void Tick(long states, long clockHz)
    {
        _rtcStates += states;
        if (_rtcStates >= clockHz)
        {
            long secs = _rtcStates / clockHz;
            RtcSeconds += secs;
            _rtcStates -= secs * clockHz;
        }
    }

    /// <summary>SETTIME: IREG0-6 as OREG1-7 give them (year in four BCD digits, weekday and month, day, hours, minutes,
    /// seconds).</summary>
    void SetTime()
    {
        int year = FromBcd(Ireg[0]) * 100 + FromBcd(Ireg[1]);
        int month = Math.Clamp(Ireg[2] & 15, 1, 12);
        int day = Math.Clamp(FromBcd(Ireg[3]), 1, 31);
        int h = Math.Min(FromBcd(Ireg[4]), 23), mi = Math.Min(FromBcd(Ireg[5]), 59), s = Math.Min(FromBcd(Ireg[6]), 59);
        RtcSeconds = SecondsOf(Math.Clamp(year, 1980, 2099), month, day, h, mi, s);
        _rtcStates = 0;
        TimeSet = true;
    }

    static byte Bcd(int v) => (byte)((v / 10 % 10) << 4 | v % 10);
    static int FromBcd(byte v) => (v >> 4) * 10 + (v & 15);

    static readonly int[] MonthDays = [31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31];
    static bool Leap(int y) => (y % 4 == 0 && y % 100 != 0) || y % 400 == 0;

    /// <summary>Seconds since 1 January 1980 00:00 of a date (integer arithmetic only, so every machine agrees).</summary>
    public static long SecondsOf(int year, int month, int day, int h, int mi, int s)
    {
        long days = 0;
        for (int y = 1980; y < year; y++) days += Leap(y) ? 366 : 365;
        for (int mo = 1; mo < month; mo++) days += MonthDays[mo - 1] + (mo == 2 && Leap(year) ? 1 : 0);
        days += day - 1;
        return ((days * 24 + h) * 60 + mi) * 60 + s;
    }

    static (int Year, int Month, int Day, int WeekDay, int H, int Mi, int S) Calendar(long secs)
    {
        if (secs < 0) secs = 0;
        long days = secs / 86400;
        int rem = (int)(secs % 86400);
        int wday = (int)((days + 2) % 7); // 1 January 1980 was a Tuesday
        int year = 1980;
        while (true)
        {
            int len = Leap(year) ? 366 : 365;
            if (days < len) break;
            days -= len;
            year++;
        }
        int month = 1;
        while (true)
        {
            int len = MonthDays[month - 1] + (month == 2 && Leap(year) ? 1 : 0);
            if (days < len) break;
            days -= len;
            month++;
        }
        return (year, month, (int)days + 1, wday, rem / 3600, rem / 60 % 60, rem % 60);
    }
}
