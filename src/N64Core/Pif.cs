using System.Buffers.Binary;

namespace N64Core;

/// <summary>
/// The PIF: its 64 bytes of RAM, the command byte at 3Fh (boot: terminate, ROM lockout, the IPL2 checksum; running: the
/// joybus frame), and the joybus devices: four controller ports (buttons, the analog stick, and in each a Controller Pak of
/// 32 KB or a Rumble Pak), and the cartridge's channel (EEPROM 4 / 16 Kbit and the real-time clock).
/// <para>The frame: per channel a transmit length, a receive length, the bytes sent (command first) and the room for the
/// reply. A transmit length of 0 skips a channel, FFh and FDh are padding, FEh ends the frame; the receive length's bit 7
/// reports a device that did not answer, bit 6 a reply longer than its room.</para>
/// <para>Sources: n64brew "PIF-NUS", "Joybus Protocol", "Controller Pak", "Rumble Pak", "EEPROM", "Joybus RTC".
/// docs/cleanroom/N64.md.</para>
/// </summary>
public sealed class Pif
{
    public readonly byte[] Ram = new byte[64];
    /// <summary>The last write set the joybus bit (3Fh bit 0): the next read runs the frame.</summary>
    public bool JoybusPending;

    /// <summary>The controllers plugged in (bit per port).</summary>
    public int Connected = 0xF;
    /// <summary>Each controller's buttons (the joybus word: A 8000h, B 4000h, Z 2000h, Start 1000h, D-pad up / down / left /
    /// right 800h-100h, L 20h, R 10h, C up / down / left / right 8h-1h) and stick.</summary>
    public readonly ushort[] Buttons = new ushort[4];
    public readonly sbyte[] StickX = new sbyte[4], StickY = new sbyte[4];

    /// <summary>The accessory in each port (a host setting, kept in the state since the game sees it).</summary>
    public readonly N64Pak[] Paks = new N64Pak[4];
    public const int PakSize = 0x8000;
    /// <summary>The four Controller Paks' memory.</summary>
    public readonly byte[] PakData = new byte[4 * PakSize];
    /// <summary>A pak was written since the host last saved them.</summary>
    [NonState] public bool PakDirty;
    /// <summary>The Rumble Pak's motor per port (the host's rumble follows it).</summary>
    public readonly bool[] Rumble = new bool[4];
    /// <summary>The paks that changed since the last Info command (reported as "new accessory").</summary>
    public int PakChanged;

    /// <summary>Times the controllers were read (lag frames are those without one).</summary>
    public long PadReads;

    /// <summary>The real-time clock's control registers and its seconds since 1 January 2000 at power on (emulated time
    /// counts on from there).</summary>
    public ushort RtcControl = 0x0300;
    public long RtcBaseSeconds = 0;
    public bool HasRtc;

    [NonState] readonly N64 _m;

    internal Pif(N64 m) => _m = m;

    public void Reset()
    {
        Array.Clear(Ram);
        JoybusPending = false;
        Array.Clear(Rumble);
        PakChanged = 0;
    }

    /// <summary>The boot info the PIF writes at 24h-27h for the IPL (n64brew "PIF-NUS": the seeds at 24h-27h). The layout
    /// of the other fields is unverified: here byte 26h is the IPL3 seed, 27h the IPL2 seed.</summary>
    public void WriteBootInfo(uint seed, bool pal)
    {
        _ = pal;
        Ram[0x24] = 0x00;
        Ram[0x25] = 0x0A; // CIC version / reset type bits (unverified)
        Ram[0x26] = (byte)seed;
        Ram[0x27] = (byte)seed;
    }

    public uint ReadRam32(uint o) => BinaryPrimitives.ReadUInt32BigEndian(Ram.AsSpan((int)(o & 0x3C)));

    public void WriteRam32(uint o, uint v, uint mask)
    {
        var span = Ram.AsSpan((int)(o & 0x3C), 4);
        BinaryPrimitives.WriteUInt32BigEndian(span, (BinaryPrimitives.ReadUInt32BigEndian(span) & ~mask) | (v & mask));
        if ((o & 0x3C) == 0x3C) AfterWrite(); // the command byte is the last word's low byte
    }

    /// <summary>The command byte after a write: the boot commands act at once, the joybus bit waits for the next read.</summary>
    internal void AfterWrite()
    {
        byte c = Ram[0x3F];
        // the joybus bit: the frame in PIF RAM runs at every following read until a write clears the bit again. libultra
        // writes its controller frame once and then only reads, so the PIF must run it again at each read (shown by Super
        // Mario 64, Mario Kart 64 and Wave Race 64, which poll their pads that way; recorded in docs/site/errata.md)
        JoybusPending = (c & 0x01) != 0;
        Ram[0x3F] = (byte)(c & ~0x01);
        if ((c & 0x08) != 0) Ram[0x3F] &= unchecked((byte)~0x08); // terminate boot
        if ((c & 0x10) != 0) Ram[0x3F] &= unchecked((byte)~0x10); // ROM lockout (there is no PIF ROM to lock)
        if ((c & 0x20) != 0) Ram[0x3F] = (byte)((Ram[0x3F] & ~0x20) | 0x80); // acquire checksum: done
        if ((c & 0x40) != 0) Ram[0x3F] &= unchecked((byte)~0x40); // run checksum: always passes
        if ((c & 0x02) != 0)
        {
            // the CIC-NUS-6105 challenge: its transform is not publicly described; the reply here is the bit-inverted
            // challenge, as other CICs give (n64brew "CIC-NUS"); unverified for 6105 games
            for (int i = 0x30; i < 0x3F; i++) Ram[i] = (byte)~Ram[i];
            Ram[0x3F] = (byte)((Ram[0x3F] & ~0x02) | 0x80);
        }
    }

    /// <summary>Runs the joybus frame in PIF RAM: each channel's command and its reply.</summary>
    /// <summary>The joybus frames run (the debugger and the speed report).</summary>
    [NonState] public long JoybusFrames;

    public void RunJoybus()
    {
        if (!JoybusPending) return;
        JoybusFrames++;
        int ch = 0, i = 0;
        while (i < 63 && ch < 5)
        {
            byte t = Ram[i];
            if (t == 0xFE) break;
            if (t is 0xFF or 0xFD) { i++; continue; }
            if (t == 0) { ch++; i++; continue; }
            int tx = t & 0x3F;
            if (i + 1 >= 64) break;
            byte rb = Ram[i + 1];
            if (rb == 0xFE) break;
            int rx = rb & 0x3F;
            int txAt = i + 2, rxAt = txAt + tx;
            if (rxAt + rx > 64) break;
            int got = Command(ch, Ram.AsSpan(txAt, tx), Ram.AsSpan(rxAt, rx));
            if (got < 0) Ram[i + 1] = (byte)(rx | 0x80); // no device
            else if (got > rx) Ram[i + 1] = (byte)(rx | 0x40);
            i = rxAt + rx;
            ch++;
        }
    }

    /// <summary>One device's command: returns the reply's length, or -1 when nothing answers.</summary>
    int Command(int ch, ReadOnlySpan<byte> tx, Span<byte> rx)
    {
        if (tx.Length == 0) return -1;
        return ch < 4 ? Controller(ch, tx, rx) : CartridgeChannel(tx, rx);
    }

    int Controller(int port, ReadOnlySpan<byte> tx, Span<byte> rx)
    {
        if ((Connected & (1 << port)) == 0) return -1;
        switch (tx[0])
        {
            case 0x00:
            case 0xFF:
                if (rx.Length < 3) return 3;
                rx[0] = 0x05; rx[1] = 0x00;
                rx[2] = Paks[port] == N64Pak.None ? (byte)0x02 : (PakChanged & (1 << port)) != 0 ? (byte)0x03 : (byte)0x01;
                PakChanged &= ~(1 << port);
                return 3;
            case 0x01:
                if (rx.Length < 4) return 4;
                PadReads++;
                rx[0] = (byte)(Buttons[port] >> 8);
                rx[1] = (byte)Buttons[port];
                rx[2] = (byte)StickX[port];
                rx[3] = (byte)StickY[port];
                return 4;
            case 0x02:
                {
                    if (tx.Length < 3 || rx.Length < 33) return 33;
                    int addr = tx[1] << 8 | tx[2];
                    bool valid = AddressCrc(addr) == (addr & 0x1F) && Paks[port] != N64Pak.None;
                    PakRead(port, addr & ~0x1F, rx[..32], valid);
                    rx[32] = valid ? DataCrc(rx[..32]) : (byte)~DataCrc(rx[..32]);
                    _m.Trace?.Invoke($"pak {port} read {addr:X4}{(valid ? "" : " refused")} data CRC {rx[32]:X2}");
                    return 33;
                }
            case 0x03:
                {
                    if (tx.Length < 35 || rx.Length < 1) return 1;
                    int addr = tx[1] << 8 | tx[2];
                    bool valid = AddressCrc(addr) == (addr & 0x1F) && Paks[port] != N64Pak.None;
                    if (valid) PakWrite(port, addr & ~0x1F, tx.Slice(3, 32));
                    byte crc = DataCrc(tx.Slice(3, 32));
                    rx[0] = valid ? crc : (byte)~crc;
                    _m.Trace?.Invoke($"pak {port} write {addr:X4}{(valid ? "" : " refused")} data CRC {crc:X2}");
                    return 1;
                }
            default: return -1;
        }
    }

    void PakRead(int port, int addr, Span<byte> dest, bool valid)
    {
        if (!valid) { dest.Clear(); return; }
        switch (Paks[port])
        {
            case N64Pak.ControllerPak:
                if (addr < PakSize) PakData.AsSpan(port * PakSize + addr, 32).CopyTo(dest);
                else dest.Clear();
                break;
            case N64Pak.RumblePak:
                // the Rumble Pak answers 80h at 8000h-8FFFh once it has been woken with 80h there (n64brew "Rumble Pak")
                dest.Fill(addr is >= 0x8000 and < 0x9000 ? (byte)0x80 : (byte)0x00);
                break;
            default: dest.Clear(); break;
        }
    }

    void PakWrite(int port, int addr, ReadOnlySpan<byte> src)
    {
        switch (Paks[port])
        {
            case N64Pak.ControllerPak:
                if (addr < PakSize)
                {
                    src.CopyTo(PakData.AsSpan(port * PakSize + addr, 32));
                    PakDirty = true;
                }
                break;
            case N64Pak.RumblePak:
                if (addr is >= 0xC000 and < 0xD000) Rumble[port] = (src[0] & 1) != 0;
                break;
        }
    }

    /// <summary>The 5-bit checksum of an accessory address (n64brew "Joybus Protocol": an XOR of a table entry per set bit,
    /// bits 15 down to 5).</summary>
    public static int AddressCrc(int addr)
    {
        ReadOnlySpan<byte> table = [0x01, 0x1A, 0x0D, 0x1C, 0x0E, 0x07, 0x19, 0x16, 0x0B, 0x1F, 0x15];
        int crc = 0;
        for (int b = 15, k = 0; b >= 5; b--, k++)
            if ((addr & (1 << b)) != 0) crc ^= table[k];
        return crc;
    }

    /// <summary>The CRC-8 of accessory data: seed 0, polynomial 85h, most significant bit first.</summary>
    public static byte DataCrc(ReadOnlySpan<byte> data)
    {
        int crc = 0;
        foreach (byte d in data)
        {
            crc ^= d;
            for (int b = 0; b < 8; b++) crc = (crc & 0x80) != 0 ? ((crc << 1) ^ 0x85) & 0xFF : (crc << 1) & 0xFF;
        }
        return (byte)crc;
    }

    // ------------------------------------------------------------------ the cartridge's channel: EEPROM and the clock

    int CartridgeChannel(ReadOnlySpan<byte> tx, Span<byte> rx)
    {
        var cart = _m.Cart;
        bool eeprom = cart.SaveType is N64SaveType.Eeprom4K or N64SaveType.Eeprom16K
            || (cart.SaveType == N64SaveType.Auto && cart.ConfiguredSave == N64SaveType.Auto);
        switch (tx[0])
        {
            case 0x00:
            case 0xFF:
                if (!eeprom) return -1;
                if (cart.SaveType == N64SaveType.Auto) cart.SaveType = N64SaveType.Eeprom4K; // the game asked: it has one
                if (rx.Length < 3) return 3;
                rx[0] = 0x00;
                rx[1] = cart.SaveType == N64SaveType.Eeprom16K ? (byte)0xC0 : (byte)0x80;
                rx[2] = 0x00;
                return 3;
            case 0x04:
                {
                    if (!eeprom || tx.Length < 2) return -1;
                    if (cart.SaveType == N64SaveType.Auto) cart.SaveType = N64SaveType.Eeprom4K;
                    int block = tx[1] & (cart.SaveType == N64SaveType.Eeprom16K ? 0xFF : 0x3F);
                    cart.Eeprom.AsSpan(block * 8, Math.Min(8, rx.Length)).CopyTo(rx);
                    return 8;
                }
            case 0x05:
                {
                    if (!eeprom || tx.Length < 10) return -1;
                    if (cart.SaveType == N64SaveType.Auto) cart.SaveType = N64SaveType.Eeprom4K;
                    int block = tx[1] & (cart.SaveType == N64SaveType.Eeprom16K ? 0xFF : 0x3F);
                    tx.Slice(2, 8).CopyTo(cart.Eeprom.AsSpan(block * 8, 8));
                    cart.SaveDirty = true;
                    if (rx.Length > 0) rx[0] = 0x00;
                    return 1;
                }
            case 0x06:
                if (!HasRtc) return -1;
                if (rx.Length < 3) return 3;
                rx[0] = 0x00; rx[1] = 0x10; rx[2] = 0x00;
                return 3;
            case 0x07:
                {
                    if (!HasRtc || tx.Length < 2 || rx.Length < 9) return -1;
                    rx[..9].Clear();
                    switch (tx[1])
                    {
                        case 0: rx[0] = (byte)RtcControl; rx[1] = (byte)(RtcControl >> 8); break;
                        case 2: RtcTime(rx); break;
                    }
                    return 9;
                }
            case 0x08:
                {
                    if (!HasRtc || tx.Length < 10) return -1;
                    if (tx[1] == 0) RtcControl = (ushort)(tx[2] | tx[3] << 8);
                    if (rx.Length > 0) rx[0] = 0;
                    return 1;
                }
            default: return -1;
        }
    }

    static byte Bcd(int v) => (byte)((v / 10) << 4 | (v % 10));

    /// <summary>The clock's time block (BCD): seconds, minutes, hours (bit 7: 24-hour), day, weekday, month, year, century.
    /// It counts emulated time from <see cref="RtcBaseSeconds"/>, so it stays deterministic.</summary>
    void RtcTime(Span<byte> rx)
    {
        long secs = RtcBaseSeconds + _m.Cycles / N64.CpuClock;
        var t = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(secs);
        rx[0] = Bcd(t.Second);
        rx[1] = Bcd(t.Minute);
        rx[2] = (byte)(Bcd(t.Hour) | 0x80);
        rx[3] = Bcd(t.Day);
        rx[4] = Bcd((int)t.DayOfWeek);
        rx[5] = Bcd(t.Month);
        rx[6] = Bcd(t.Year % 100);
        rx[7] = (byte)(t.Year >= 2000 ? 1 : 0);
        rx[8] = 0;
    }
}
