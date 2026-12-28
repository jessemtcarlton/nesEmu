namespace PceCore;

// The hardware page (physical page FFh): the video chips (with the one-cycle access penalty), the VCE, the PSG, the timer, the
// joypad port, the interrupt controller and the CD-ROM² registers; the I/O buffer that 0800h-17FFh read back (pcetech.txt).
public sealed partial class Pce
{
    byte ReadIo(int off)
    {
        if (off < 0x400)
        {
            Cpu.Penalty++;
            return ReadVideo(off);
        }
        if (off < 0x800)
        {
            Cpu.Penalty++;
            return Vce.Read(off);
        }
        if (off < 0x1800)
        {
            if (Cpu.InBlockTransfer) return 0; // block transfers read zero here (pcetech.txt)
            byte v;
            if (off < 0xC00) v = _ioBuffer;
            else if (off < 0x1000) v = (byte)((_ioBuffer & 0x80) | (TimerCountAtRead() & 0x7F));
            else if (off < 0x1400) v = ReadJoypad();
            else
            {
                v = (off & 3) switch
                {
                    2 => (byte)((_ioBuffer & 0xF8) | (Cpu.IrqDisable & 7)),
                    3 => (byte)((_ioBuffer & 0xF8) | (Cpu.IrqLines & 7)),
                    _ => _ioBuffer,
                };
            }
            _ioBuffer = v;
            return v;
        }
        if (off < 0x1C00) return Cd != null ? Cd.ReadRegister(off) : ReadBramRegister(off);
        return 0xFF;
    }

    void WriteIo(int off, byte v)
    {
        if (off < 0x400)
        {
            Cpu.Penalty++;
            WriteVideo(off, v);
            return;
        }
        if (off < 0x800)
        {
            Cpu.Penalty++;
            Vce.Write(off, v);
            return;
        }
        if (off < 0x1800)
        {
            _ioBuffer = v;
            if (off < 0xC00) { RunAudio(); Psg.Write(off, v); if ((off & 0xF) == 6) PsgDataWrites++; }
            else if (off < 0x1000)
            {
                if ((off & 1) == 0) _timerReload = (byte)(v & 0x7F);
                else
                {
                    bool on = (v & 1) != 0;
                    if (on && !_timerOn) _timerCounter = _timerReload;
                    _timerOn = on;
                }
            }
            else if (off < 0x1400) WriteJoypad(v);
            else if ((off & 3) == 2)
            {
                // a request this write unmasks waits one instruction, as after CLI: the interrupt was polled before the write's
                // cycle. After Burner II's timer handler re-enables the timer's interrupt (still pending) with "STA 1402h" and
                // acknowledges it with the next instruction, "STZ 1403h", under CLI; taken at once, the handler nests for ever.
                if ((Cpu.IrqDisable & ~v & Cpu.IrqLines & 7) != 0) Cpu.PollBeforeWrite();
                Cpu.IrqDisable = (byte)(v & 7);
            }
            else if ((off & 3) == 3) Cpu.IrqLines &= unchecked((byte)~HuC6280.IrqTimer); // acknowledges the timer
            return;
        }
        if (off < 0x1C00)
        {
            if (Cd != null) Cd.WriteRegister(off, v);
            else WriteBramRegister(off, v);
        }
    }

    /// <summary>Without the CD unit, a backup-RAM device (Tennokoe Bank, backup booster) answers the lock at 1803h and the unlock at
    /// 1807h; everything else there reads FFh.</summary>
    byte ReadBramRegister(int off)
    {
        if ((off & 0xF) == 3 && (off & 0x3F0) == 0) { _bramUnlocked = false; return 0; }
        return 0xFF;
    }

    void WriteBramRegister(int off, byte v)
    {
        if ((off & 0x3FF) == 7 && (v & 0x80) != 0) _bramUnlocked = true;
    }

    /// <summary>The CD unit locks or unlocks the backup RAM (1803h read, 1807h bit 7).</summary>
    internal bool BramUnlocked { get => _bramUnlocked; set => _bramUnlocked = value; }

    // ---------------------------------------------------------------- video chip area

    byte ReadVideo(int off)
    {
        byte v;
        if ((off & 3) == 0 && (!SuperGrafx || (off & 0x1F) is < 8 or (>= 0x10 and < 0x18))) CatchUpLineEvents(); // a VDC's status at the read's own cycle
        if (!SuperGrafx) v = Vdc1.ReadPort(off);
        else
        {
            int r = off & 0x1F;
            if (r < 8) v = Vdc1.ReadPort(r);
            else if (r < 0x10) v = ReadVpc(r - 8);
            else if (r < 0x18) v = Vdc2.ReadPort(r);
            else v = 0xFF;
        }
        if ((off & 3) == 0) UpdateIrq(); // a status read acknowledges
        return v;
    }

    void WriteVideo(int off, byte v)
    {
        if (!SuperGrafx) { Vdc1.WritePort(off, v); return; }
        int r = off & 0x1F;
        if (r < 8) Vdc1.WritePort(r, v);
        else if (r < 0x10) WriteVpc(r - 8, v);
        else if (r < 0x18) Vdc2.WritePort(r, v);
    }

    byte ReadVpc(int r) => r switch
    {
        0 or 1 or 2 or 4 => _vpc[r],
        3 or 5 => (byte)(_vpc[r] & 3),
        _ => 0,
    };

    void WriteVpc(int r, byte v) => _vpc[r] = r is 3 or 5 ? (byte)(v & 3) : r == 6 ? (byte)(v & 1) : v;

    /// <summary>ST0 / ST1 / ST2: the VDC's ports, VDC 2's on a SuperGrafx whose VPC says so (sgxtech.txt).</summary>
    public void StoreVdc(int port, byte value)
    {
        Cpu.Penalty++;
        if (SuperGrafx && (_vpc[6] & 1) != 0) Vdc2.WritePort(port, value);
        else Vdc1.WritePort(port, value);
    }
}
