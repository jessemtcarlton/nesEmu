namespace AtariCore;

/// <summary>The 2600 cartridge bank-switching schemes (Kevin Horton's "Cart Information" and the AtariAge bank-switching
/// documents).</summary>
public enum Scheme2600
{
    K2, K4, CV, F8, F6, F4, EF, FA, FE, E0, E7, F3F, F3E, UA, E0840, SB, X07, Dpc, AR,
}

/// <summary>
/// A 2600 cartridge: ROM in 1 KB slices at 1000h-1FFFh, the bank-switching hotspots, on-cartridge RAM (Superchip, CBS RAM+,
/// M-Network, Commavid, Tigervision 3E) and the DPC chip of Pitfall II. <see cref="Access"/> sees every bus access, since some
/// schemes switch on addresses outside the cartridge (the Activision stack trick, Tigervision's TIA writes, UA, 0840, SB, X07).
/// </summary>
public sealed partial class Cart2600
{
    [NesCore.NonState] public byte[] Rom = [];
    [NesCore.NonState] public Scheme2600 Scheme;
    [NesCore.NonState] public bool SuperChip;
    public byte[] Ram = [];
    /// <summary>ROM offset of each 1 KB slice of 1000h-1FFFh; -1 = RAM (E7's 1 KB, 3E's banks: see the scheme).</summary>
    public readonly int[] Slice = new int[4];
    public int Bank, RamBank, E7RomBank;
    public bool PendingFe;

    public static Cart2600 Create(byte[] rom, Scheme2600 scheme, bool superChip)
    {
        var c = new Cart2600 { Rom = rom, Scheme = scheme, SuperChip = superChip };
        c.Ram = scheme switch
        {
            Scheme2600.FA => new byte[256],
            Scheme2600.E7 => new byte[2048],
            Scheme2600.CV => new byte[1024],
            Scheme2600.F3E => new byte[32 * 1024],
            Scheme2600.AR => new byte[6 * 1024],
            _ => superChip ? new byte[128] : [],
        };
        if (scheme == Scheme2600.Dpc) c.InitDpc();
        return c;
    }

    int BankCount4K => Math.Max(1, Rom.Length / 4096);
    int BankCount2K => Math.Max(1, Rom.Length / 2048);

    public void PowerOn()
    {
        Array.Clear(Ram);
        PendingFe = false;
        RamBank = 0;
        E7RomBank = Rom.Length <= 8192 ? 4 : 0;
        switch (Scheme)
        {
            case Scheme2600.E0: Slice[0] = 0; Slice[1] = 0x400; Slice[2] = 0x800; Slice[3] = 0x1C00; break;
            case Scheme2600.F3F or Scheme2600.E7: Bank = 0; break;
            case Scheme2600.F3E: Bank = 0; RamBank = -1; break;
            case Scheme2600.SB or Scheme2600.X07 or Scheme2600.UA or Scheme2600.E0840 or Scheme2600.FE: Bank = 0; break;
            default: Bank = BankCount4K - 1; break;
        }
        if (Scheme == Scheme2600.Dpc) { Bank = 1; PowerOnDpc(); }
        if (Scheme == Scheme2600.AR) PowerOnAr();
        Remap();
    }

    /// <summary>Sets the slices from the bank registers.</summary>
    public void Remap()
    {
        switch (Scheme)
        {
            case Scheme2600.K2:
                for (int i = 0; i < 4; i++) Slice[i] = (i & 1) * 0x400;
                break;
            case Scheme2600.CV:
                for (int i = 0; i < 4; i++) Slice[i] = Rom.Length - 0x800 + (i & 1) * 0x400;
                break;
            case Scheme2600.E0:
                break;
            case Scheme2600.F3F or Scheme2600.F3E:
                {
                    int last = (BankCount2K - 1) * 0x800;
                    int b = Bank % BankCount2K * 0x800;
                    Slice[0] = b; Slice[1] = b + 0x400; Slice[2] = last; Slice[3] = last + 0x400;
                    break;
                }
            case Scheme2600.E7:
                {
                    // an 8 KB image is the top half of the 16 KB layout: its banks are numbers 4-6, the fixed one last
                    int n = BankCount2K, bank = ((E7RomBank - (8 - n)) % n + n) % n;
                    int b = bank * 0x800, last = Rom.Length - 0x800;
                    Slice[0] = b; Slice[1] = b + 0x400; Slice[2] = last; Slice[3] = last + 0x400;
                    break;
                }
            default:
                {
                    int b = Bank % BankCount4K * 0x1000;
                    for (int i = 0; i < 4; i++) Slice[i] = b + i * 0x400;
                    break;
                }
        }
    }

    /// <summary>A read of 1000h-1FFFh (address bits 0..11).</summary>
    public byte Read(int a, byte bus)
    {
        a &= 0xFFF;
        if (Scheme == Scheme2600.AR) return ReadAr(a);
        Hotspot(a);
        switch (Scheme)
        {
            case Scheme2600.FA when a < 0x200:
                return a >= 0x100 ? Ram[a & 0xFF] : bus;
            case Scheme2600.CV when a < 0x800:
                return a < 0x400 ? Ram[a] : bus;
            case Scheme2600.E7 when a < 0x800 && E7RomBank == 7:
                return a >= 0x400 ? Ram[a & 0x3FF] : bus;
            case Scheme2600.E7 when a is >= 0x800 and < 0xA00:
                return a >= 0x900 ? Ram[0x400 + RamBank * 256 + (a & 0xFF)] : bus;
            case Scheme2600.F3E when a < 0x800 && RamBank >= 0:
                return a < 0x400 ? Ram[(RamBank & 31) * 0x400 + a] : bus;
            case Scheme2600.Dpc when a < 0x40:
                return ReadDpc(a);
            default:
                break;
        }
        if (SuperChip && a < 0x100) return a >= 0x80 ? Ram[a & 0x7F] : bus;
        return Rom[Slice[a >> 10] + (a & 0x3FF)];
    }

    /// <summary>A write to 1000h-1FFFh.</summary>
    public void Write(int a, byte v)
    {
        a &= 0xFFF;
        if (Scheme == Scheme2600.AR) return; // the Supercharger's RAM is written by reads (see Access)
        Hotspot(a);
        switch (Scheme)
        {
            case Scheme2600.FA when a < 0x100: Ram[a] = v; return;
            case Scheme2600.CV when a is >= 0x400 and < 0x800: Ram[a & 0x3FF] = v; return;
            case Scheme2600.E7 when a < 0x400 && E7RomBank == 7: Ram[a] = v; return;
            case Scheme2600.E7 when a is >= 0x800 and < 0x900: Ram[0x400 + RamBank * 256 + (a & 0xFF)] = v; return;
            case Scheme2600.F3E when a is >= 0x400 and < 0x800 && RamBank >= 0: Ram[(RamBank & 31) * 0x400 + (a & 0x3FF)] = v; return;
            case Scheme2600.Dpc when a is >= 0x40 and < 0x80: WriteDpc(a, v); return;
            default: break;
        }
        if (SuperChip && a < 0x80) Ram[a] = v;
    }

    /// <summary>The hotspots inside the cartridge's own space.</summary>
    void Hotspot(int a)
    {
        if (a < 0xFE0) return;
        int old = Bank;
        switch (Scheme)
        {
            case Scheme2600.F8 or Scheme2600.Dpc: if (a is 0xFF8 or 0xFF9) Bank = a - 0xFF8; break;
            case Scheme2600.F6: if (a is >= 0xFF6 and <= 0xFF9) Bank = a - 0xFF6; break;
            case Scheme2600.F4: if (a is >= 0xFF4 and <= 0xFFB) Bank = a - 0xFF4; break;
            case Scheme2600.EF: if (a is >= 0xFE0 and <= 0xFEF) Bank = a - 0xFE0; break;
            case Scheme2600.FA: if (a is >= 0xFF8 and <= 0xFFA) Bank = a - 0xFF8; break;
            case Scheme2600.E0:
                if (a < 0xFF8)
                {
                    int slice = (a - 0xFE0) >> 3;
                    Slice[slice] = (a & 7) * 0x400;
                }
                return;
            case Scheme2600.E7:
                if (a <= 0xFE7) { E7RomBank = a - 0xFE0; Remap(); }
                else if (a <= 0xFEB) RamBank = a - 0xFE8;
                return;
            default: return;
        }
        if (Bank != old) Remap();
    }

    /// <summary>Every bus access (address bits 0..12, the data that was on the bus), for schemes that switch outside the
    /// cartridge's space.</summary>
    public void Access(int a, byte data, bool write)
    {
        switch (Scheme)
        {
            case Scheme2600.FE:
                // the byte after an access to 01FEh (the high byte of a JSR target or an RTS return) picks the bank: D000h-DFFFh
                // is the second 4 KB, F000h-FFFFh the first
                if (PendingFe)
                {
                    PendingFe = false;
                    int b = (data & 0x20) != 0 ? 0 : 1;
                    if (b != Bank) { Bank = b; Remap(); }
                }
                if ((a & 0x1FFF) == 0x01FE) PendingFe = true;
                break;
            case Scheme2600.F3F or Scheme2600.F3E:
                if (write && (a & 0x1FFF) < 0x40)
                {
                    if (Scheme == Scheme2600.F3E && (a & 0x3F) == 0x3E) RamBank = data;
                    else if ((a & 0x3F) == 0x3F) { Bank = data; RamBank = -1; Remap(); }
                }
                break;
            case Scheme2600.AR:
                AccessAr(a, write);
                break;
            case Scheme2600.UA:
                if ((a & 0x1260) == 0x0220) { Bank = 0; Remap(); }
                else if ((a & 0x1260) == 0x0240) { Bank = 1; Remap(); }
                break;
            case Scheme2600.E0840:
                if ((a & 0x1840) == 0x0800) { Bank = 0; Remap(); }
                else if ((a & 0x1840) == 0x0840) { Bank = 1; Remap(); }
                break;
            case Scheme2600.SB:
                if ((a & 0x1800) == 0x0800) { Bank = a & (BankCount4K - 1); Remap(); }
                break;
            case Scheme2600.X07:
                if ((a & 0x180F) == 0x080D) { Bank = a >> 4 & 0x0F; Remap(); }
                else if ((a & 0x1880) == 0 && (Bank & 0x0E) == 0x0E) { Bank = 0x0E | (a >> 6 & 1); Remap(); }
                break;
            default: break;
        }
    }

    /// <summary>The schemes that need <see cref="Access"/>.</summary>
    public bool WatchesBus => Scheme is Scheme2600.FE or Scheme2600.F3F or Scheme2600.F3E or Scheme2600.UA or Scheme2600.E0840
        or Scheme2600.SB or Scheme2600.X07 or Scheme2600.AR;

    /// <summary>Checks the bank registers a state brought back.</summary>
    public bool IsConsistent()
    {
        if (Scheme == Scheme2600.AR) return ArConsistent();
        foreach (int s in Slice) if (s < 0 || s + 0x400 > Rom.Length) return false;
        return Bank >= 0 && Bank < 256 && E7RomBank is >= 0 and <= 7 && RamBank is >= -1 and < 256 && (Scheme != Scheme2600.Dpc || DpcConsistent());
    }
}
