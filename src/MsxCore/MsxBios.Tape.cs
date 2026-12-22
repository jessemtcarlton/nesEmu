namespace MsxCore;

// The cassette routines (MSX Technical Handbook, "cassette interface"): TAPION finds the next block's header, TAPIN reads its
// bytes. A .cas file is the bytes of the tape's blocks, each block after an 8-byte header mark at an 8-byte boundary, so the
// routines read the file at the tape's position instead of the signal; writing (TAPOON / TAPOUT) is refused (no tape to record
// on). The motor follows STMOTR and TAPIOF, as on the machine.
public sealed partial class MsxBios
{
    void Tapion()
    {
        var t = _m.Tape;
        _m.Tape.Motor = true;
        SetCarry(!t.NextHeader());
        Cost(50000);
    }

    void Tapin()
    {
        int b = _m.Tape.ReadByte();
        if (b < 0) { SetCarry(true); return; }
        Cpu.A = (byte)b;
        SetCarry(false);
        Cost(2000);
    }

    void Tapiof() { _m.Tape.Motor = false; Cpu.Iff1 = Cpu.Iff2 = true; }
    void Tapoon() => SetCarry(true);
    void Tapout() => SetCarry(true);
    void Tapoof() { Cpu.Iff1 = Cpu.Iff2 = true; }

    /// <summary>Starts the tape's next file when it is a machine-code (BLOAD) file: its header block (ten D0h bytes and the
    /// name), then the data block (start, end and run address, the bytes), loaded where it says and run. False when there is no
    /// tape or the file is a BASIC one.</summary>
    bool TryStartTape()
    {
        var t = _m.Tape;
        if (!t.Inserted) return false;
        if (!t.NextHeader()) return false;
        Span<byte> head = stackalloc byte[16];
        for (int i = 0; i < 16; i++) { int b = t.ReadByte(); if (b < 0) return false; head[i] = (byte)b; }
        bool binary = true, basic = true;
        for (int i = 0; i < 10; i++) { binary &= head[i] == 0xD0; basic &= head[i] is 0xD3 or 0xEA; }
        string name = System.Text.Encoding.ASCII.GetString(head[10..16]).TrimEnd();
        if (!binary)
        {
            if (basic) Print($"The tape's first file, {name},\r\nis a BASIC program.\r\n");
            return false;
        }
        if (!t.NextHeader()) return false;
        int W() { int lo = t.ReadByte(), hi = t.ReadByte(); return lo < 0 || hi < 0 ? -1 : lo | hi << 8; }
        int start = W(), end = W(), run = W();
        if (start < 0 || end < start || run < 0) return false;
        Print($"Loading {name}\r\n");
        for (int a = start; a <= end; a++)
        {
            int b = t.ReadByte();
            if (b < 0) break;
            Poke(a, (byte)b);
        }
        t.Motor = false;
        Cpu.SP = 0xF376;
        Push(_idle);
        Cpu.PC = (ushort)(run != 0 ? run : start);
        Cpu.Iff1 = Cpu.Iff2 = true;
        return true;
    }
}
