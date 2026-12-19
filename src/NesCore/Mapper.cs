namespace NesCore;

/// <summary>
/// Cartridge board logic. Owns everything on the cartridge side of both buses:
///   CPU $4020-$FFFF (PRG ROM/RAM, mapper registers)
///   PPU $0000-$3EFF (CHR ROM/RAM at $0000-$1FFF, and nametables at $2000-$3EFF via CIRAM + mirroring,
///   since on real hardware the cartridge controls CIRAM A10 / /CE).
/// Palette RAM ($3F00-$3FFF) lives inside the PPU and never reaches the mapper.
/// </summary>
public abstract class Mapper
{
    protected readonly Nes Nes;
    protected readonly Cartridge Cart;
    protected byte[] PrgRam;
    /// <summary>Console-internal 2KB nametable RAM plus 2KB extra for four-screen boards.</summary>
    public readonly byte[] Ciram = new byte[0x1000];
    public MirrorMode Mirroring;

    protected Mapper(Nes nes, Cartridge cart)
    {
        Nes = nes;
        Cart = cart;
        PrgRam = new byte[cart.PrgRamSize];
        Mirroring = cart.Mirroring;
    }

    public abstract string Name { get; }

    public virtual void Reset(bool hard) { }

    /// <summary>Called after a save state was loaded into the console: rebuild what the board keeps outside the state
    /// ([NonState] shortcuts derived from saved fields).</summary>
    public virtual void AfterStateLoad() { }

    /// <summary>CPU write to $4016 (controller strobe port); used by Vs. System boards (mapper 99) for bank switching.</summary>
    public virtual void Write4016(byte value) { }

    // ---------------- CPU side ----------------
    /// <summary>Read $4020-$FFFF. Return -1 for open bus.</summary>
    public abstract int CpuRead(ushort addr);
    /// <summary>Side-effect-free read for debuggers. Override if CpuRead has side effects.</summary>
    public virtual int CpuPeek(ushort addr) => CpuRead(addr);
    public abstract void CpuWrite(ushort addr, byte value);
    /// <summary>Called once at the start of every CPU cycle (M2). Use for cycle-based IRQ counters / filters.</summary>
    public virtual void CpuCycle() { }
    /// <summary>True if the board has expansion audio; the APU then adds <see cref="ExpansionAudio"/> to its mix every cycle.</summary>
    public virtual bool HasExpansionAudio => false;
    /// <summary>
    /// Current expansion-audio output level, in units of the 2A03 mixer's full scale (pulse+TND at max ~= 1.0).
    /// Updated by the chip in <see cref="CpuCycle"/>; read by the APU once per CPU cycle before filtering/downsampling.
    /// </summary>
    public virtual float ExpansionAudio => 0f;
    /// <summary>Read of $4018-$401F (normally unmapped: the CPU test registers). Return -1 for open bus. Used by the NSF2 IRQ timer.</summary>
    public virtual int ReadIo(ushort addr, bool peek) => -1;
    /// <summary>Write to $4018-$401F (ignored by the APU). Used by the NSF2 IRQ timer.</summary>
    public virtual void WriteIo(ushort addr, byte value) { }
    /// <summary>Cartridge IRQ line (true = asserted).</summary>
    public virtual bool Irq => false;

    // ---------------- PPU side ----------------
    /// <summary>Pattern table read $0000-$1FFF.</summary>
    public abstract byte ChrRead(ushort addr);
    public abstract void ChrWrite(ushort addr, byte value);

    /// <summary>
    /// Called whenever the PPU drives a new address onto its bus (every rendering fetch, and when v changes via
    /// $2006 / $2007). Used e.g. by MMC3 to watch A12. PpuRead/PpuWrite already call it.
    /// </summary>
    public virtual void PpuAddressChanged(ushort addr) { }

    /// <summary>A PPU bus read of $0000-$3EFF (rendering fetch or $2007 access).</summary>
    public virtual byte PpuRead(ushort addr)
    {
        addr &= 0x3FFF;
        PpuAddressChanged(addr);
        return addr < 0x2000 ? ChrRead(addr) : ReadNametable(addr);
    }

    public virtual void PpuWrite(ushort addr, byte value)
    {
        addr &= 0x3FFF;
        PpuAddressChanged(addr);
        if (addr < 0x2000) ChrWrite(addr, value);
        else WriteNametable(addr, value);
    }

    /// <summary>Debugger / script write to PPU memory ($0000-$3EFF: CHR RAM through the current banks, nametables) without the
    /// address-bus side effects of <see cref="PpuWrite"/> (no A12 IRQ clocking). Writes to CHR ROM are ignored as on the bus.</summary>
    public void PpuPoke(ushort addr, byte value)
    {
        addr &= 0x3FFF;
        if (addr < 0x2000) ChrWrite(addr, value);
        else WriteNametable(addr, value);
    }

    /// <summary>Side-effect-free PPU read for viewers ($0000-$3EFF).</summary>
    public virtual byte PpuPeek(ushort addr)
    {
        addr &= 0x3FFF;
        return addr < 0x2000 ? ChrPeek(addr) : ReadNametable(addr);
    }

    /// <summary>Side-effect-free CHR read. Override if ChrRead has side effects (e.g. MMC2 latches).</summary>
    public virtual byte ChrPeek(ushort addr) => ChrRead(addr);

    protected virtual byte ReadNametable(ushort addr) => Ciram[NametableOffset(addr)];
    protected virtual void WriteNametable(ushort addr, byte value) => Ciram[NametableOffset(addr)] = value;

    /// <summary>Maps $2000-$3EFF to an offset in Ciram according to Mirroring.</summary>
    protected int NametableOffset(ushort addr)
    {
        int a = addr & 0x0FFF;
        int table = a >> 10, off = a & 0x3FF;
        int page = Mirroring switch
        {
            MirrorMode.Horizontal => table >> 1,
            MirrorMode.Vertical => table & 1,
            MirrorMode.SingleScreenA => 0,
            MirrorMode.SingleScreenB => 1,
            _ => table,
        };
        return page * 0x400 + off;
    }

    // ---------------- debugger address mapping ----------------
    /// <summary>
    /// Offset into the PRG ROM image that CPU address <paramref name="addr"/> currently reads, or -1 if it is not PRG ROM
    /// (RAM, registers, PRG RAM, open bus). Default: fixed mapping for boards with at most 32KB PRG; bank-switched boards
    /// derived from BankedMapper report their current bank. Used by the symbol table, CDL and disassembler.
    /// </summary>
    public virtual int CpuToPrgOffset(ushort addr)
        => addr >= 0x8000 && Cart.Prg.Length > 0 && Cart.Prg.Length <= 0x8000 ? (addr - 0x8000) % Cart.Prg.Length : -1;

    /// <summary>Offset into CHR ROM that PPU address addr ($0000-$1FFF) currently reads, or -1 (CHR RAM / unknown).</summary>
    public virtual int PpuToChrOffset(ushort addr)
        => addr < 0x2000 && !Cart.ChrIsRam && Cart.Chr.Length > 0 && Cart.Chr.Length <= 0x2000 ? addr % Cart.Chr.Length : -1;

    // ---------------- helpers ----------------
    /// <summary>Monotonic PPU dot counter (frame = 262 or 312 lines, counted from vblank start); used by A12 low-time filters.</summary>
    protected long PpuDotTime
    {
        get
        {
            int lines = Nes.Region == Region.Ntsc ? 262 : 312;
            return Nes.Ppu.FrameCount * (lines * 341) + ((Nes.Ppu.Scanline + lines - Nes.Ppu.VblankLine) % lines) * 341 + Nes.Ppu.Dot;
        }
    }

    protected int PrgRamRead(ushort addr) => PrgRam[(addr - 0x6000) % PrgRam.Length];
    protected void PrgRamWrite(ushort addr, byte v) => PrgRam[(addr - 0x6000) % PrgRam.Length] = v;

    /// <summary>Battery-backed save RAM (exposed for the UI to persist).</summary>
    public byte[] SaveRam => PrgRam;

    // ---------------- factory ----------------
    public static Mapper Create(Nes nes, Cartridge cart)
    {
        if (cart.Nsf == null && cart.FdsSides == null) PadImages(cart);
        return CreateFor(nes, cart);
    }

    /// <summary>
    /// Truncated or odd-sized dumps (a cut-off file, NES 2.0 exponent sizes, UNIF chunks): mappers switch PRG in 8 KB and CHR in
    /// 1 KB units, and the simple boards read a whole 8 KB of CHR, so the images are rounded up here, repeating the data as
    /// unconnected address lines would. Before, such a ROM read past the end of its arrays and stopped with an exception.
    /// Runs after the CRC and database lookups, so they still see the file's own data; normal dumps are left untouched.
    /// </summary>
    static void PadImages(Cartridge cart)
    {
        if (cart.Prg.Length == 0) throw new InvalidDataException("The ROM has no PRG data (the file is truncated)");
        cart.Prg = Mirrored(cart.Prg, 0x2000, 0x2000);
        if (!cart.ChrIsRam && cart.Chr.Length > 0) cart.Chr = Mirrored(cart.Chr, 0x400, 0x2000);
    }

    static byte[] Mirrored(byte[] data, int unit, int min)
    {
        int len = Math.Max(min, (data.Length + unit - 1) / unit * unit);
        if (len == data.Length) return data;
        var r = new byte[len];
        for (int o = 0; o < len; o += data.Length) Array.Copy(data, 0, r, o, Math.Min(data.Length, len - o));
        return r;
    }

    static Mapper CreateFor(Nes nes, Cartridge cart) => cart.MapperNumber switch
    {
        _ when cart.Nsf != null => new Nsf.NsfMapper(nes, cart),
        0 => new Mappers.Mapper000(nes, cart),
        20 when cart.FdsSides != null => new Mappers.FdsMapper(nes, cart),
        _ => MapperRegistry.Create(nes, cart)
            ?? throw new NotSupportedException($"Mapper {cart.MapperNumber} not supported"),
    };
}
