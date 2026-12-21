using NesCore;

namespace CommodoreCore;

// The serial bus protocol, line by line, as published (Jim Butterfield, "How the VIC/64 Serial Bus Works", Compute! 1984; the
// Commodore 64 Programmer's Reference Guide's serial bus description): docs/cleanroom/COMMODORE-DRIVE.md.
//
// A byte goes from a talker to listeners like this: the talker holds CLK low; when it has a byte it releases CLK ("ready to
// send"); each listener releases DATA when it is ready ("ready for data"); the talker pulls CLK within 200 us and sends 8 bits,
// lowest first, each by putting it on DATA (released = 1) and releasing CLK while it is valid; then it pulls CLK, releases DATA,
// and a listener pulls DATA within 1 ms to acknowledge the byte. A last byte (EOI) is marked by the talker not pulling CLK for
// more than 200 us after the listeners are ready: a listener acknowledges that by pulling DATA for at least 60 us. With ATN low
// every device is a listener for the command bytes (LISTEN 20h+n, UNLISTEN 3Fh, TALK 40h+n, UNTALK 5Fh, a secondary address
// 60h+sa, CLOSE E0h+sa, OPEN F0h+sa) and must pull DATA within 1 ms of ATN to show it is there. A device addressed as talker
// takes over after ATN in the "turnaround": the computer pulls DATA and releases CLK, the device pulls CLK and releases DATA.
public sealed partial class VirtualDrive
{
    [NonState] IecBus? _bus;
    int _slot = -1;

    const int Idle = 0,
        ListenWaitTalker = 1, ListenReady = 2, ListenEoi = 3, ListenBit = 4, ListenBitEnd = 5,
        TalkTurnaround = 10, TalkPause = 11, TalkReady = 12, TalkWaitListener = 13, TalkEoiAck = 14, TalkEoiRelease = 15,
        TalkBitSetup = 16, TalkBitValid = 17, TalkWaitAck = 18, TalkDone = 19;

    // bus timing, in drive cycles (microseconds)
    const int EoiTimeout = 200, EoiAckTime = 80, BitSetup = 70, BitValid = 60, AckTimeout = 1000, BytePause = 100;

    int _state, _timer, _bitIndex, _byte;
    bool _eoi, _clkSeenLow, _atn, _pullClk, _pullData;
    bool _listener, _talker, _sendingLast;
    int _channel, _opening = -1;
    readonly byte[] _nameBuffer = new byte[64];
    int _nameLength;
    readonly byte[] _commandBuffer = new byte[64];
    int _commandLength;

    /// <summary>Connects the drive to the bus (once).</summary>
    public void Attach(IecBus bus)
    {
        _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        _slot = bus.Attach();
        ResetBus();
    }

    void ResetBus()
    {
        _state = Idle; _timer = 0; _pullClk = _pullData = false;
        _listener = _talker = false; _opening = -1; _nameLength = _commandLength = 0;
        _bus?.SetDevice(_slot, false, false);
    }

    /// <summary>Runs the drive for <paramref name="cycles"/> microseconds (drive cycles at 1 MHz; the machine converts with a
    /// fractional accumulator). The bus is sampled once per call, so call it at least every 10 or so cycles (once per computer
    /// instruction is ideal): the protocol's shortest pulses are about 20 us.</summary>
    public void Run(int cycles)
    {
        if (_bus is not { } bus) return;
        _timer += cycles;
        bool atn = bus.AtnLow;
        if (atn != _atn)
        {
            _atn = atn;
            if (atn)
            {
                // the computer had all 8 bits of a byte whose acknowledge ATN cut short: it counts as sent
                if (_state == TalkWaitAck) _position[_channel]++;
                // every device listens to the command bytes; DATA low says "present"
                _pullClk = false; _pullData = true;
                _state = ListenWaitTalker; _clkSeenLow = false; _timer = 0;
            }
            else AtnReleased();
        }
        for (int i = 0; i < 4; i++)
        {
            int before = _state;
            Step(bus);
            bus.SetDevice(_slot, _pullClk, _pullData); // the next step reads the lines with this device's new outputs
            if (_state == before) break;
        }
    }

    void AtnReleased()
    {
        _timer = 0;
        if (_talker) { _state = TalkTurnaround; return; }
        if (_listener) { _state = ListenWaitTalker; _clkSeenLow = true; return; } // DATA stays low until the computer is ready
        _state = Idle; _pullClk = _pullData = false;
    }

    void Step(IecBus bus)
    {
        bool clk = bus.ClkLow;
        switch (_state)
        {
            case ListenWaitTalker:
                if (clk) _clkSeenLow = true;
                else if (_clkSeenLow) { _pullData = false; _eoi = false; _state = ListenReady; _timer = 0; }
                break;
            case ListenReady:
                if (clk) { _bitIndex = 0; _byte = 0; _state = ListenBit; }
                else if (!_eoi && _timer > EoiTimeout) { _eoi = true; _pullData = true; _state = ListenEoi; _timer = 0; }
                break;
            case ListenEoi:
                if (_timer >= EoiAckTime) { _pullData = false; _state = ListenReady; _timer = 0; }
                break;
            case ListenBit:
                if (!clk)
                {
                    if (!bus.DataLow) _byte |= 1 << _bitIndex;
                    _state = ListenBitEnd;
                }
                break;
            case ListenBitEnd:
                if (!clk) break;
                if (++_bitIndex < 8) { _state = ListenBit; break; }
                _pullData = true; // acknowledge the byte
                _state = ListenWaitTalker; _clkSeenLow = true; _timer = 0;
                Received((byte)_byte, _atn);
                break;

            case TalkTurnaround:
                if (clk) break;
                _pullClk = true; _pullData = false; _state = TalkPause; _timer = 0;
                break;
            case TalkPause:
                if (_timer >= BytePause) { _state = TalkReady; _timer = 0; }
                break;
            case TalkReady:
                if (!PeekChannel(_channel, out _, out _sendingLast))
                {
                    _pullClk = false; _state = TalkDone; // nothing to send: the computer times out (FILE NOT FOUND, end of file)
                    break;
                }
                _pullClk = false; _state = TalkWaitListener; _timer = 0;
                break;
            case TalkWaitListener:
                if (bus.DataLow) break;
                _state = _sendingLast ? TalkEoiAck : TalkBitSetup;
                if (!_sendingLast) StartByte();
                _timer = 0;
                break;
            case TalkEoiAck:
                if (bus.DataLow) { _state = TalkEoiRelease; _timer = 0; }
                break;
            case TalkEoiRelease:
                if (!bus.DataLow) { StartByte(); _state = TalkBitSetup; }
                break;
            case TalkBitSetup:
                if (_timer < BitSetup) break;
                _pullClk = false; _state = TalkBitValid; _timer = 0;
                break;
            case TalkBitValid:
                if (_timer < BitValid) break;
                _pullClk = true; _timer = 0;
                if (++_bitIndex < 8) { _pullData = (_byte >> _bitIndex & 1) == 0; _state = TalkBitSetup; }
                else { _pullData = false; _state = TalkWaitAck; }
                break;
            case TalkWaitAck:
                if (bus.DataLow)
                {
                    _position[_channel]++;
                    _state = _sendingLast ? TalkDone : TalkPause; _timer = 0;
                    if (_sendingLast) _pullClk = false;
                }
                else if (_timer > AckTimeout) { _pullClk = false; _state = TalkDone; }
                break;
        }
    }

    /// <summary>Pulls CLK and puts the first bit of the channel's next byte on DATA.</summary>
    void StartByte()
    {
        PeekChannel(_channel, out byte b, out _);
        _byte = b; _bitIndex = 0;
        _pullClk = true;
        _pullData = (b & 1) == 0;
        _timer = 0;
    }

    /// <summary>A byte received as listener: a command under ATN, else data for the open, command or write channel.</summary>
    void Received(byte b, bool underAtn)
    {
        if (!underAtn)
        {
            if (!_listener) return;
            if (_opening >= 0) { if (_nameLength < _nameBuffer.Length) _nameBuffer[_nameLength++] = b; }
            else if (_channel == 15) { if (_commandLength < _commandBuffer.Length) _commandBuffer[_commandLength++] = b; }
            else WriteChannel(_channel, b);
            return;
        }
        int dev = b & 0x1F;
        switch (b & 0xE0)
        {
            case 0x20:
                if (b == 0x3F) { Unlisten(); break; }
                if (dev == DeviceNumber) { _listener = true; _talker = false; }
                else if (_listener) Unlisten(); // another device takes over
                break;
            case 0x40:
                if (b == 0x5F) { _talker = false; break; }
                _talker = dev == DeviceNumber; // one talker on the bus
                if (_talker) _listener = false;
                break;
            case 0x60:
                if (_listener || _talker) _channel = b & 15;
                break;
            case 0xE0 when (b & 0xF0) == 0xE0:
                if (_listener) CloseChannel(b & 15, true);
                break;
            case 0xE0:
                if (_listener) { _opening = b & 15; _channel = _opening; _nameLength = 0; }
                break;
        }
    }

    /// <summary>UNLISTEN: an OPEN's name is complete, or a command sent to channel 15 is.</summary>
    void Unlisten()
    {
        if (_listener)
        {
            if (_opening >= 0)
            {
                int ch = _opening;
                _opening = -1;
                OpenChannel(ch, _nameBuffer.AsSpan(0, _nameLength));
                _nameLength = 0;
            }
            else if (_channel == 15 && _commandLength > 0)
            {
                Command(_commandBuffer.AsSpan(0, _commandLength));
                _commandLength = 0;
            }
        }
        _listener = false;
    }
}
