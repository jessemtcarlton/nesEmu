
namespace Ps1Core;

/// <summary>
/// SIO0, the controller and memory card port: the data, status, mode, control and baud registers, a byte exchanged in
/// 8 bit times, the /ACK pulse a device gives after each byte but its last (DSR, IRQ 7), and the devices on the two ports:
/// a digital pad or a DualShock (analog mode, the configuration commands 43h-4Dh) and a 128 KB memory card (Read, Write,
/// GetID). SIO1, the serial port, is not wired (its status reads as idle).
/// <para>Sources: psx-spx "Serial Interfaces (SIO)", "Controllers - Communication Sequence", "Controllers - Standard
/// Digital/Analog Controllers", "Controllers - Configuration Commands", "Memory Card Read/Write Commands".</para>
/// </summary>
public sealed partial class Sio
{
    public const int CardSize = 128 * 1024;

    readonly Psx _m;

    // registers
    public readonly byte[] Rx = new byte[8];
    public int RxCount, RxLast;
    public ushort ModeReg, Control, Baud;
    public bool TxBusy, TxPending, Dsr, IrqFlag;
    public byte TxByte, TxNext;
    /// <summary>1: the byte is in flight, 2: the device's /ACK is due.</summary>
    public int Phase;

    // the device being talked to: 0 none, 1 pad, 2 card, 3 nothing answered (the rest of the transfer is ignored), 4 a mouse, gun
    // or multitap (Sio.Devices.cs)
    public int Device, Step;
    public int Port => (Control >> 13) & 1;

    /// <summary>Which ports have a pad plugged in.</summary>
    [NonState] public readonly bool[] PadPlugged = [true, true];
    /// <summary>Whether each pad is a DualShock (answers config commands, has sticks) rather than a digital pad.</summary>
    [NonState] public readonly bool[] DualShock = [true, true];
    /// <summary>The pads' buttons as the host gives them (bit set = pressed, in the wire order: Select, L3, R3, Start, Up,
    /// Right, Down, Left, L2, R2, L1, R1, Triangle, Circle, Cross, Square).</summary>
    public readonly ushort[] Buttons = new ushort[2];
    /// <summary>The sticks: right X, right Y, left X, left Y per pad (80h centre).</summary>
    public readonly byte[] Sticks = [0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80];
    public readonly bool[] Analog = new bool[2], Config = new bool[2], AnalogLocked = new bool[2];
    /// <summary>The pads start in analog mode at power on and reset (the host's setting; a DualShock itself starts digital until
    /// its Analog button is pressed or the game switches it).</summary>
    [NonState] public bool AnalogAtStart;
    public readonly byte[] PadCommand = new byte[2];
    public readonly byte[] Rumble = [0, 0, 0, 0];
    public readonly byte[] RumbleConfig = Enumerable.Repeat((byte)0xFF, 12).ToArray();
    public byte PadArg;

    /// <summary>The memory cards of slots 1 and 2, one after the other (128 KB each); slot 1's is the game's battery save.</summary>
    public readonly byte[] Cards = new byte[2 * CardSize];
    /// <summary>Which slots have a card in them.</summary>
    [NonState] public readonly bool[] CardInserted = [true, false];
    /// <summary>Pad reads since power on (a frame without one is a lag frame).</summary>
    public long PadReads;
    /// <summary>Set when a card is written; the host saves it and clears this.</summary>
    [NonState] public bool CardDirty;
    public readonly byte[] CardFlag = [0x08, 0x08];
    public byte CardCommand, CardMsb, CardLsb, CardCheck;
    public int CardSector;
    public readonly byte[] CardBuffer = new byte[128];

    internal Sio(Psx m) => _m = m;

    internal void Reset()
    {
        RxCount = 0; RxLast = 0; ModeReg = 0; Control = 0; Baud = 0x88; TxBusy = TxPending = Dsr = IrqFlag = false; Phase = 0;
        Device = 0; Step = 0;
        Array.Clear(Analog); Array.Clear(Config); Array.Clear(AnalogLocked);
        if (AnalogAtStart) Array.Fill(Analog, true);
        Array.Fill(CardFlag, (byte)0x08);
        _m.Schedule(Psx.EvSio, long.MaxValue);
    }

    // ------------------------------------------------------------------ registers

    /// <summary>Reads 1F801040h + (<paramref name="o"/> - 40h) (and SIO1 at 50h-5Fh).</summary>
    public uint Read(uint o, int size)
    {
        if (o >= 0x50)
        {
            return (o & 0xF) == 4 ? 0x805u : 0u; // SIO1: TX ready and idle, CTS on, nothing received
        }
        switch (o & 0xF)
        {
            case 0:
                {
                    uint v = RxCount > 0 ? Rx[0] : (uint)RxLast;
                    if (size >= 2) v |= (uint)(RxCount > 1 ? Rx[1] : RxLast) << 8;
                    if (size == 4) v |= (uint)(RxCount > 2 ? Rx[2] : RxLast) << 16 | (uint)(RxCount > 3 ? Rx[3] : RxLast) << 24;
                    int pops = size == 4 ? 4 : 1;
                    for (int i = 0; i < pops && RxCount > 0; i++) Pop();
                    return v;
                }
            case 4:
                return (TxPending ? 0u : 1u) | (RxCount > 0 ? 2u : 0u) | (!TxBusy && !TxPending ? 4u : 0u)
                    | (Dsr ? 0x80u : 0u) | (IrqFlag ? 0x200u : 0u);
            case 8: return ModeReg;
            case 0xA: return Control;
            case 0xE: return Baud;
            default: return 0;
        }
    }

    void Pop()
    {
        RxLast = Rx[0];
        for (int i = 1; i < RxCount; i++) Rx[i - 1] = Rx[i];
        RxCount--;
    }

    /// <summary>Writes 1F801040h + (<paramref name="o"/> - 40h).</summary>
    public void Write(uint o, uint v, int size)
    {
        if (o >= 0x50) return;
        switch (o & 0xF)
        {
            case 0:
                if (TxBusy) { TxNext = (byte)v; TxPending = true; }
                else StartByte((byte)v);
                break;
            case 8: ModeReg = (ushort)(v & 0x1FF); break;
            case 0xA:
                {
                    ushort old = Control;
                    Control = (ushort)(v & 0x3F7F & ~0x50);
                    if ((v & 0x10) != 0) IrqFlag = false; // acknowledge
                    if ((v & 0x40) != 0)
                    {
                        // reset: registers to zero, the transfer stops
                        Control = 0; ModeReg = 0; RxCount = 0; TxBusy = TxPending = false; Dsr = false; IrqFlag = false; Phase = 0;
                        _m.Schedule(Psx.EvSio, long.MaxValue);
                    }
                    // /CS released or moved to the other port: the device forgets the transfer
                    if ((Control & 2) == 0 || ((old ^ Control) & 0x2000) != 0) { Device = 0; Step = 0; }
                    break;
                }
            case 0xE: Baud = (ushort)v; break;
        }
    }

    int BitTime()
    {
        int factor = (ModeReg & 3) switch { 2 => 16, 3 => 64, _ => 1 };
        return Math.Max((Baud * factor) & ~1, 1);
    }

    void StartByte(byte v)
    {
        TxByte = v;
        TxBusy = true;
        Phase = 1;
        _m.Schedule(Psx.EvSio, _m.Cycles + BitTime() * 8);
    }

    /// <summary>The byte is through (the reply is received), or the device's /ACK comes.</summary>
    internal void Event()
    {
        if (Phase == 1)
        {
            bool selected = (Control & 2) != 0;
            byte reply = 0xFF;
            bool ack = false;
            if (selected) reply = Exchange(TxByte, out ack);
            if (RxCount < 8) Rx[RxCount++] = reply;
            else Rx[7] = reply;
            TxBusy = false;
            if (TxPending) { TxPending = false; StartByte(TxNext); }
            if (ack && !TxBusy)
            {
                Phase = 2;
                _m.Schedule(Psx.EvSio, _m.Cycles + 100);
            }
            else if (!TxBusy) Phase = 0;
            return;
        }
        if (Phase == 2)
        {
            Phase = 0;
            Dsr = true; // /ACK is a short pulse; the level reads low again at once (unverified length)
            if ((Control & 0x1000) != 0 && !IrqFlag)
            {
                IrqFlag = true;
                _m.Irq(Psx.IrqSio);
            }
            Dsr = false;
        }
    }

    // ------------------------------------------------------------------ devices

    byte Exchange(byte tx, out bool ack)
    {
        int port = Port;
        ack = false;
        if (Step == 0)
        {
            if (RouteDevice(port, tx)) // Sio.Devices.cs: a mouse, gun or multitap
            {
                Step = 1;
                ack = Device != 3;
                return 0xFF;
            }
            Device = tx == 0x01 && PadPlugged[port] ? 1 : tx == 0x81 && CardInserted[port] ? 2 : 3;
            if (Device == 1) PadReads++;
            Step = 1;
            ack = Device != 3;
            return 0xFF;
        }
        if (Device == 1) return PadByte(port, tx, out ack);
        if (Device == 2) return CardByte(port, tx, out ack);
        if (Device == 4) return DeviceByte(port, tx, out ack);
        return 0xFF;
    }

    byte PadByte(int p, byte tx, out bool ack)
    {
        int step = Step++;
        bool config = Config[p];
        bool analog = Analog[p] || (config && PadCommand[p] == 0x42);
        int length = config ? 9 : analog ? 9 : 5; // bytes in the whole transfer, the address included
        ack = step + 1 < length;
        ushort keys = (ushort)~Buttons[p];
        if (!Analog[p] && !config) keys |= 0x06; // L3 / R3 read released in digital mode
        if (step == 1)
        {
            PadCommand[p] = tx;
            if (!DualShock[p] && tx != 0x42) { ack = false; Device = 3; return 0xFF; }
            if (!config && tx != 0x42 && tx != 0x43) { ack = false; Device = 3; return 0xFF; }
            return config ? (byte)0xF3 : Analog[p] ? (byte)0x73 : (byte)0x41;
        }
        if (step == 2) return 0x5A;
        byte cmd = PadCommand[p];
        if (cmd == 0x42 || (cmd == 0x43 && !config))
        {
            if (step == 3 && cmd == 0x42) Rumble[p * 2] = tx;
            if (step == 4 && cmd == 0x42) Rumble[p * 2 + 1] = tx;
            if (step == 3 && cmd == 0x43) PadArg = tx;
            if (cmd == 0x43 && step == length - 1) Config[p] = PadArg == 1;
            return step switch
            {
                3 => (byte)keys,
                4 => (byte)(keys >> 8),
                5 => Sticks[p * 4 + 0],
                6 => Sticks[p * 4 + 1],
                7 => Sticks[p * 4 + 2],
                _ => Sticks[p * 4 + 3],
            };
        }
        // configuration mode: six reply bytes after the 5Ah
        if (step == 3) PadArg = tx;
        byte r = 0;
        switch (cmd)
        {
            case 0x43:
                if (step == 8) Config[p] = PadArg == 1;
                break;
            case 0x44:
                if (step == 3) { if (tx <= 1) Analog[p] = tx == 1; }
                if (step == 4) AnalogLocked[p] = (tx & 3) == 3;
                break;
            case 0x45: r = step switch { 3 => 1, 4 => 2, 5 => Analog[p] ? (byte)1 : (byte)0, 6 => 2, 7 => 1, _ => 0 }; break;
            case 0x46:
                r = PadArg switch
                {
                    0 => step switch { 5 => 1, 6 => 2, 7 => 0, 8 => 0x0A, _ => 0 },
                    1 => step switch { 5 => 1, 6 => 1, 7 => 1, 8 => 0x14, _ => 0 },
                    _ => 0,
                };
                break;
            case 0x47: r = step switch { 5 => 2, 7 => 1, _ => 0 }; break;
            case 0x48: r = step == 7 && PadArg <= 1 ? (byte)1 : (byte)0; break;
            case 0x4C: r = step == 6 ? PadArg switch { 0 => (byte)4, 1 => (byte)7, _ => (byte)0 } : (byte)0; break;
            case 0x4D:
                r = RumbleConfig[p * 6 + step - 3];
                RumbleConfig[p * 6 + step - 3] = tx;
                break;
        }
        return r;
    }

    byte CardByte(int p, byte tx, out bool ack)
    {
        int cardBase = p * CardSize;
        int step = Step++;
        ack = true;
        if (step == 1)
        {
            CardCommand = tx;
            if (tx != (byte)'R' && tx != (byte)'W' && tx != (byte)'S') { ack = false; Device = 3; }
            return CardFlag[p];
        }
        if (step == 2) return 0x5A;
        if (step == 3) return 0x5D;
        switch ((char)CardCommand)
        {
            case 'R':
                switch (step)
                {
                    case 4: CardMsb = tx; return 0;
                    case 5:
                        CardLsb = tx;
                        CardSector = CardMsb << 8 | CardLsb;
                        return CardMsb;
                    case 6: return 0x5C;
                    case 7: return 0x5D;
                    case 8:
                        if (CardSector > 0x3FF) { ack = true; return 0xFF; }
                        return CardMsb;
                    case 9:
                        if (CardSector > 0x3FF) { ack = false; Device = 3; return 0xFF; }
                        CardCheck = (byte)(CardMsb ^ CardLsb);
                        return CardLsb;
                    default:
                        if (step < 10 + 128)
                        {
                            byte b = Cards[cardBase + CardSector * 128 + step - 10];
                            CardCheck ^= b;
                            return b;
                        }
                        if (step == 138) return CardCheck;
                        ack = false;
                        return 0x47;
                }
            case 'W':
                switch (step)
                {
                    case 4: CardMsb = tx; return 0;
                    case 5:
                        CardLsb = tx;
                        CardSector = CardMsb << 8 | CardLsb;
                        CardCheck = (byte)(CardMsb ^ CardLsb);
                        return CardMsb;
                    default:
                        if (step < 6 + 128) { CardBuffer[step - 6] = tx; CardCheck ^= tx; return step == 6 ? CardLsb : CardBuffer[step - 7]; }
                        if (step == 134) { bool good = CardCheck == tx; CardCheck = good ? (byte)0x47 : (byte)0x4E; return CardBuffer[127]; }
                        if (step == 135) return 0x5C;
                        if (step == 136) return 0x5D;
                        ack = false;
                        if (CardSector > 0x3FF) return 0xFF;
                        if (CardCheck == 0x47)
                        {
                            CardBuffer.CopyTo(Cards, cardBase + CardSector * 128);
                            CardDirty = true;
                            CardFlag[p] &= unchecked((byte)~0x08);
                        }
                        return CardCheck;
                }
            default: // 'S'
                ack = step < 9;
                return step switch { 4 => 0x5C, 5 => 0x5D, 6 => 0x04, 7 => 0x00, 8 => 0x00, _ => 0x80 };
        }
    }
}
