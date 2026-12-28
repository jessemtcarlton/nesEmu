namespace NesCore.Mappers;

/// <summary>
/// A serial EEPROM on an I2C bus, as the Bandai boards wire them (NESdev wiki "Bandai FCG board", "INES Mapper 157"): an X24C01
/// (128 bytes: the first byte after a start is the word address and R/W, it answers any start) or a 24C02 (256 bytes: a device
/// byte 1010xxx R/W comes first, a write's next byte is the word address). Both move data MSB first. The contents live in a
/// slice of the board's battery RAM (the memory each <see cref="Bus"/> call is given, from the offset), so they are saved with it.
/// </summary>
public sealed class I2cEeprom
{
    readonly int _size, _offset;
    bool _scl = true, _sda = true, _out = true;
    int _phase, _bit, _shift, _address;
    const int Idle = 0, Device = 1, Word = 2, Write = 3, Read = 4, Ignore = 5;
    bool _ackClock, _sendingAck;

    /// <summary>An X24C01 (<paramref name="size"/> 128) or a 24C02 (256) whose bytes are <paramref name="offset"/> on in the
    /// memory each <see cref="Bus"/> call is given.</summary>
    public I2cEeprom(int size, int offset)
    {
        if (size is not (128 or 256)) throw new ArgumentOutOfRangeException(nameof(size));
        _size = size; _offset = offset;
    }

    /// <summary>The EEPROM's SDA output (true: released, reads 1).</summary>
    public bool Out => _out;

    /// <summary>One change of the lines. SDA falling while SCL is high is a start, rising while SCL is high a stop; data moves MSB
    /// first, sampled while SCL rises and changed while it is low; the receiver pulls SDA low in the ninth clock to acknowledge
    /// (the I2C protocol of the 24Cxx data sheets).</summary>
    public void Bus(bool scl, bool sda, byte[] memory)
    {
        if (_scl && scl && _sda && !sda) { _phase = _size == 128 ? Word : Device; _bit = 0; _shift = 0; _out = true; _ackClock = false; }
        else if (_scl && scl && !_sda && sda) { _phase = Idle; _out = true; }
        else if (!_scl && scl) Rise(sda);
        else if (_scl && !scl) Fall(memory);
        _scl = scl; _sda = sda;
    }

    void Rise(bool sda)
    {
        if (_phase is Idle or Ignore) return;
        if (_ackClock)
        {
            // in a read the master acknowledges each byte; without it the EEPROM stops sending
            if (!_sendingAck && _phase == Read && sda) _phase = Ignore;
            return;
        }
        if (_phase != Read && _bit < 8) { _shift = (_shift << 1) | (sda ? 1 : 0); _bit++; }
    }

    byte Mem(byte[] m, int a) => (uint)(_offset + a) < (uint)m.Length ? m[_offset + a] : (byte)0xFF;

    void Fall(byte[] mem)
    {
        if (_phase is Idle or Ignore) { _out = true; return; }
        if (_ackClock)
        {
            // the ninth clock is over: release SDA, start the next byte
            _ackClock = false; _out = true; _bit = 0; _shift = 0;
            if (_phase == Read) { _shift = Mem(mem, _address); _out = (_shift & 0x80) != 0; _bit = 1; }
            return;
        }
        if (_phase == Read)
        {
            if (_bit < 8) { _out = (_shift & (0x80 >> _bit)) != 0; _bit++; }
            else { _out = true; _ackClock = true; _sendingAck = false; _address = (_address + 1) % _size; }
            return;
        }
        if (_bit < 8) return;
        // a whole byte received: act on it and acknowledge
        int b = _shift & 0xFF;
        bool ack = true;
        switch (_phase)
        {
            case Device:
                if ((b & 0xF0) != 0xA0) { ack = false; _phase = Ignore; }
                else _phase = (b & 1) != 0 ? Read : Word;
                break;
            case Word when _size == 128:
                _address = (b >> 1) & 0x7F; _phase = (b & 1) != 0 ? Read : Write;
                break;
            case Word:
                _address = b % _size; _phase = Write;
                break;
            case Write:
                if ((uint)(_offset + _address) < (uint)mem.Length) mem[_offset + _address] = (byte)b;
                int page = _size == 128 ? 4 : 8; // a write wraps inside its page
                _address = (_address & ~(page - 1)) | ((_address + 1) & (page - 1));
                break;
        }
        if (ack) { _out = false; _ackClock = true; _sendingAck = true; }
        else _out = true;
    }
}
