using NesCore;

namespace MsxCore;

/// <summary>The cartridge boards BeamRacer knows (the community's MegaROM mapper descriptions, docs/cleanroom/MSX.md).</summary>
public enum MsxMapper : byte
{
    /// <summary>No mapper: up to 64 KB at a fixed place.</summary>
    Plain,
    /// <summary>ASCII 8 KB: banks at 4000h/6000h/8000h/A000h written at 6000h/6800h/7000h/7800h.</summary>
    Ascii8,
    /// <summary>ASCII 16 KB: banks at 4000h/8000h written at 6000h/7000h.</summary>
    Ascii16,
    /// <summary>Konami without SCC: 4000h fixed, banks at 6000h/8000h/A000h written in their own areas.</summary>
    Konami,
    /// <summary>Konami with the SCC: banks written at 5000h/7000h/9000h/B000h, the SCC at 9800h when the 9000h bank is 3Fh.</summary>
    KonamiScc,
    /// <summary>ASCII 8 KB with 8 KB of battery RAM (a bank number past the ROM selects it, writable at 8000h-BFFFh).</summary>
    Ascii8Sram,
    /// <summary>ASCII 16 KB with 2 KB of battery RAM (bank bit 4 selects it).</summary>
    Ascii16Sram,
    /// <summary>Irem's R-Type board: 16 KB bank 0Fh (on the 384 KB ROM the same as 17h, the last) fixed at 4000h, a 16 KB bank at
    /// 8000h written at 7000h-77FFh (msx.org wiki "MegaROM Mappers").</summary>
    RType,
    /// <summary>Micro Cabin's Harry Fox board: 16 KB banks at 4000h / 8000h written at 6000h / 7000h, segments 0 and 1 at reset.</summary>
    HarryFox,
}

/// <summary>
/// An MSX cartridge: the ROM, its mapper's bank registers, battery RAM and the SCC. The bank registers hold 8 KB bank numbers
/// for the four 8 KB areas of 4000h-BFFFh (16 KB mappers keep two consecutive ones).
/// </summary>
public sealed partial class MsxCartridge : MsxSlotDevice
{
    [NonState] readonly byte[] _rom;
    [NonState] readonly int _bankMask;
    /// <summary>The board: chosen by <see cref="Detect(byte[], string)"/>, refined by the program's first telling bank write while
    /// <see cref="Guessing"/> (state: a save keeps what was learned).</summary>
    public MsxMapper Mapper;
    /// <summary>The board was guessed from too little evidence: the first bank write that only one board has decides it.</summary>
    public bool Guessing;
    /// <summary>The last value written to each 2 KB of 4000h-BFFFh and whether it was written (replayed when the board changes).</summary>
    public readonly byte[] LastWrite = new byte[16];
    public readonly bool[] Written = new bool[16];
    /// <summary>A plain cartridge's first address.</summary>
    [NonState] public readonly int PlainBase;
    public readonly byte[] Banks = new byte[4];
    /// <summary>The 8 KB areas showing the battery RAM instead of the ROM.</summary>
    public readonly bool[] SramOn = new bool[4];
    readonly byte[]? _sram;
    public readonly Scc? Scc;
    public bool SccOn;

    public MsxCartridge(byte[] rom, MsxMapper mapper, bool guessing = false)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (rom.Length == 0) throw new InvalidDataException("The cartridge is empty");
        if (rom.Length > 8 << 20) throw new InvalidDataException("The cartridge is larger than 8 MB");
        Mapper = mapper;
        if (mapper == MsxMapper.Plain)
        {
            if (rom.Length > 0x10000) throw new InvalidDataException("A cartridge without a mapper holds at most 64 KB");
            PlainBase = PlainAddress(rom);
            _rom = rom;
        }
        else
        {
            // pad to a power of two of 8 KB banks, so the bank mask wraps like the board's address lines
            int banks = 1;
            while (banks * 0x2000 < rom.Length) banks <<= 1;
            _rom = new byte[banks * 0x2000];
            Array.Fill(_rom, (byte)0xFF);
            rom.CopyTo(_rom, 0);
            _bankMask = banks - 1;
        }
        if (mapper == MsxMapper.Ascii8Sram) _sram = new byte[0x2000];
        if (mapper == MsxMapper.Ascii16Sram) _sram = new byte[0x800];
        Guessing = guessing && mapper != MsxMapper.Plain;
        if (mapper == MsxMapper.KonamiScc || Guessing) Scc = new Scc();
        Reset();
    }

    /// <summary>The ROM size as loaded.</summary>
    public int RomSize => _rom.Length;

    /// <summary>Where a plain cartridge sits: its "AB" header at 4000h (most), 8000h (BASIC cartridges whose header comes later)
    /// or 0000h for 48 / 64 KB images, and 32 KB ones, whose header is at 4000h (unless that header points into page 2).</summary>
    static int PlainAddress(byte[] rom)
    {
        bool Ab(int at) => rom.Length >= at + 2 && rom[at] == (byte)'A' && rom[at + 1] == (byte)'B';
        if (rom.Length > 0x8000) return 0x0000; // 48 / 64 KB: 0000h-BFFFh / FFFFh
        if (Ab(0))
        {
            // a 16 KB or smaller cartridge whose INIT and TEXT point into 8000h-BFFFh is a page-2 cartridge
            int init = rom[2] | rom[3] << 8, text = rom.Length > 9 ? rom[8] | rom[9] << 8 : 0;
            if (rom.Length <= 0x4000 && (init >= 0x8000 && init < 0xC000 || init == 0 && text >= 0x8000 && text < 0xC000)) return 0x8000;
            return 0x4000;
        }
        if (rom.Length == 0x8000 && Ab(0x4000))
        {
            // the second half's header: INIT or TEXT in 8000h-BFFFh puts it at 8000h (BASIC cartridges such as Demon Crystal and
            // Poiny X: their first 16 KB at 4000h has no header); otherwise the cartridge starts in page 0 with its header at 4000h
            int init = rom[0x4002] | rom[0x4003] << 8, text = rom[0x4008] | rom[0x4009] << 8;
            return init is >= 0x8000 and < 0xC000 || text is >= 0x8000 and < 0xC000 ? 0x4000 : 0x0000;
        }
        return 0x4000;
    }

    public override byte[]? Sram => _sram;

    public override void Reset()
    {
        for (int i = 0; i < 4; i++) { Banks[i] = (byte)i; SramOn[i] = false; }
        if (Mapper == MsxMapper.Ascii8 || Mapper == MsxMapper.Ascii8Sram) Array.Clear(Banks);
        if (Mapper is MsxMapper.Ascii16 or MsxMapper.Ascii16Sram) { Banks[0] = 0; Banks[1] = 1; Banks[2] = 0; Banks[3] = 1; }
        if (Mapper == MsxMapper.RType) { Banks[0] = 0x1E; Banks[1] = 0x1F; Banks[2] = 0; Banks[3] = 1; }
        Array.Clear(Written);
        SccOn = false;
        Scc?.Reset();
    }

    /// <summary>The ROM offset <see cref="Read"/> answers from at <paramref name="a"/>, or -1 where it answers from something
    /// else (battery RAM, the SCC, nothing): the debugger's code/data logger. The offset is in the ROM as loaded (a banked ROM
    /// padded to a power of two of 8 KB banks).</summary>
    public long RomOffsetAt(ushort a)
    {
        if (Mapper == MsxMapper.Plain)
        {
            int i = a - PlainBase;
            if (_rom.Length <= 0x2000 && i >= 0 && i < 0x4000) i &= 0x1FFF;
            else if (a < 0x4000 && PlainBase == 0x4000 && _rom.Length <= 0x8000) i = (a & 0x3FFF) % Math.Min(_rom.Length, 0x4000) + (_rom.Length > 0x4000 ? 0x4000 : 0);
            return (uint)i < (uint)_rom.Length ? i : -1;
        }
        if (a < 0x4000 || a >= 0xC000) return -1;
        int area = (a - 0x4000) >> 13;
        if (SccOn && a >= 0x9800 && a < 0xA000) return -1;
        if (SramOn[area]) return -1;
        return (Banks[area] & _bankMask) << 13 | (a & 0x1FFF);
    }

    public override bool HasSound => Scc != null && Mapper == MsxMapper.KonamiScc;
    public override float SoundTick() => Scc!.Tick();

    public override byte Read(ushort a)
    {
        if (Mapper == MsxMapper.Plain)
        {
            int i = a - PlainBase;
            if (_rom.Length <= 0x2000 && i >= 0 && i < 0x4000) i &= 0x1FFF; // an 8 KB chip decodes 13 lines: mirrored in its page
            // page 0 below a cartridge at 4000h shows it again (cartridges decoded by the slot select alone; those that start
            // in page 0 rely on it; the BIOS looks for headers only in pages 1 and 2, so no second header is seen)
            else if (a < 0x4000 && PlainBase == 0x4000 && _rom.Length <= 0x8000) i = (a & 0x3FFF) % Math.Min(_rom.Length, 0x4000) + (_rom.Length > 0x4000 ? 0x4000 : 0);
            return (uint)i < (uint)_rom.Length ? _rom[i] : (byte)0xFF;
        }
        if (a < 0x4000 || a >= 0xC000) return 0xFF;
        int area = (a - 0x4000) >> 13;
        if (SccOn && a >= 0x9800 && a < 0xA000) return Scc!.Read(a & 0xFF);
        if (SramOn[area]) return _sram![(a & 0x1FFF) % _sram.Length];
        return _rom[(Banks[area] & _bankMask) << 13 | (a & 0x1FFF)];
    }

    public override byte Peek(ushort address) => Read(address);

    /// <summary>A test probe told of every write to the cartridge (NesTest msxmapscan); null in normal use.</summary>
    [NonState] public Action<ushort, byte>? WriteProbe;

    public override void Write(ushort a, byte v)
    {
        WriteProbe?.Invoke(a, v);
        if (Guessing && a >= 0x4000 && a < 0xC000)
        {
            int r = (a - 0x4000) >> 11;
            if (!(SccOn && a >= 0x9800 && a < 0xA000)) { LastWrite[r] = v; Written[r] = true; }
            var told = Tells(a);
            if (told is { } m)
            {
                Guessing = false;
                if (m != Mapper) Switch(m);
            }
        }
        switch (Mapper)
        {
            case MsxMapper.Konami:
                if (a >= 0x6000 && a < 0xC000) Banks[(a - 0x4000) >> 13] = v;
                break;
            case MsxMapper.KonamiScc:
                if (SccOn && a >= 0x9800 && a < 0xA000) { Scc!.Write(a & 0xFF, v); return; }
                if ((a & 0x1800) == 0x1000 && a >= 0x5000 && a < 0xC000)
                {
                    int area = (a - 0x4000) >> 13;
                    Banks[area] = v;
                    if (area == 2) SccOn = (v & 0x3F) == 0x3F;
                }
                break;
            case MsxMapper.Ascii8:
            case MsxMapper.Ascii8Sram:
                if (a >= 0x6000 && a < 0x8000)
                {
                    int area = (a >> 11) & 3;
                    if (Mapper == MsxMapper.Ascii8Sram && (v & ~_bankMask) != 0)
                    {
                        // a bank number past the ROM selects the battery RAM (readable anywhere, writable at 8000h-BFFFh)
                        SramOn[area] = true;
                        return;
                    }
                    SramOn[area] = false;
                    Banks[area] = v;
                }
                else if (Mapper == MsxMapper.Ascii8Sram && a >= 0x8000 && a < 0xC000 && SramOn[(a - 0x4000) >> 13]) _sram![a & 0x1FFF] = v;
                break;
            case MsxMapper.Ascii16:
            case MsxMapper.Ascii16Sram:
                if (a >= 0x6000 && a < 0x6800 || a >= 0x7000 && a < 0x7800)
                {
                    int area = a < 0x7000 ? 0 : 2;
                    if (Mapper == MsxMapper.Ascii16Sram && (v & 0x10) != 0)
                    {
                        SramOn[area] = SramOn[area + 1] = true;
                        return;
                    }
                    SramOn[area] = SramOn[area + 1] = false;
                    Banks[area] = (byte)(v * 2); Banks[area + 1] = (byte)(v * 2 + 1);
                }
                else if (Mapper == MsxMapper.Ascii16Sram && a >= 0x8000 && a < 0xC000 && SramOn[2]) _sram![a & 0x7FF] = v;
                break;
            case MsxMapper.HarryFox:
                // the registers' mirrors are not documented: decoded like ASCII 16's (unverified)
                if (a >= 0x6000 && a < 0x6800 || a >= 0x7000 && a < 0x7800)
                {
                    int area = a < 0x7000 ? 0 : 2;
                    Banks[area] = (byte)(v * 2); Banks[area + 1] = (byte)(v * 2 + 1);
                }
                break;
            case MsxMapper.RType:
                if (a >= 0x7000 && a < 0x7800)
                {
                    // the 384 KB ROM's segments 10h-17h: with bit 4 set, bit 3 does not take part (18h-1Fh would be past the ROM; unverified)
                    int b = v & ((v & 0x10) != 0 ? 0x17 : 0x1F);
                    Banks[2] = (byte)(b * 2); Banks[3] = (byte)(b * 2 + 1);
                }
                break;
        }
    }

    /// <summary>The board a write to <paramref name="a"/> proves: the SCC's bank registers (5000h, 9000h, B000h), ASCII8's
    /// second registers (6800h, 7800h), Konami's 8000h / A000h registers (written at exactly those addresses, not into battery RAM), ASCII16's habitual 77FFh; null for the addresses
    /// several boards share (6000h, 7000h).</summary>
    MsxMapper? Tells(int a) => (a & 0xF800) switch
    {
        0x5000 or 0x9000 or 0xB000 => MsxMapper.KonamiScc,
        0x6800 or 0x7800 => Mapper is MsxMapper.Ascii8Sram ? MsxMapper.Ascii8Sram : MsxMapper.Ascii8,
        0x8000 or 0xA000 => (a & 0x1FFF) == 0 && !SramOn[(a - 0x4000) >> 13] ? MsxMapper.Konami : null,
        _ => a == 0x77FF ? (Mapper is MsxMapper.Ascii16Sram ? MsxMapper.Ascii16Sram : MsxMapper.Ascii16) : null,
    };

    /// <summary>Changes the board and replays the bank writes so far under it.</summary>
    void Switch(MsxMapper m)
    {
        Mapper = m;
        for (int i = 0; i < 4; i++) { Banks[i] = (byte)i; SramOn[i] = false; }
        if (m is MsxMapper.Ascii8 or MsxMapper.Ascii8Sram) Array.Clear(Banks);
        if (m is MsxMapper.Ascii16 or MsxMapper.Ascii16Sram) { Banks[0] = 0; Banks[1] = 1; Banks[2] = 0; Banks[3] = 1; }
        SccOn = false;
        for (int r = 0; r < 16; r++)
        {
            if (!Written[r]) continue;
            ushort at = (ushort)(0x4000 + r * 0x800);
            if (m is MsxMapper.Ascii16 or MsxMapper.Ascii16Sram && (r & 3) == 3) at = (ushort)(at + 0x7FF); // 77FFh
            Write(at, LastWrite[r]);
        }
    }

    /// <summary>Loads battery RAM saved earlier (a shorter or longer file fills what fits).</summary>
    public void LoadSram(ReadOnlySpan<byte> data)
    {
        if (_sram == null) return;
        data[..Math.Min(data.Length, _sram.Length)].CopyTo(_sram);
    }

    // ------------------------------------------------------------------ detection

    /// <summary>
    /// The board of a cartridge image: plain for 32 KB and less, and for 48 / 64 KB images without bank switching code; else the
    /// mapper whose bank registers the program writes most (LD (nnnn),A instructions to each mapper's register addresses, a
    /// heuristic the MSX community documents), with battery RAM for the games known to have it (by name: the set's No-Intro
    /// titles), and Irem's R-Type board by its title.
    /// </summary>
    public static MsxMapper Detect(byte[] rom, string name) => Detect(rom, name, out _);

    /// <summary><see cref="Detect(byte[], string)"/>, saying whether the evidence was too thin to be sure
    /// (<paramref name="guess"/>: the board is then refined by the program's first telling write).</summary>
    public static MsxMapper Detect(byte[] rom, string name, out bool guess)
    {
        guess = false;
        ArgumentNullException.ThrowIfNull(rom);
        name ??= "";
        if (rom.Length <= 0x8000) return MsxMapper.Plain;
        if (name.Contains("R-Type", StringComparison.OrdinalIgnoreCase)) return MsxMapper.RType;
        if (KnownBoard(rom) is { } known)
        {
            if (known == MsxMapper.Ascii8 && HasSram8(name)) return MsxMapper.Ascii8Sram;
            return known == MsxMapper.Ascii16 && HasSram16(name) ? MsxMapper.Ascii16Sram : known;
        }
        var (konami, scc, ascii8, ascii16) = Evidence(rom);
        // a 48 / 64 KB image whose header is at its start with INIT in 4000h-7FFFh is banked (it would sit at 4000h, not 0000h)
        bool bankedHeader = rom[0] == 'A' && rom[1] == 'B' && !(rom[0x4000] == 'A' && rom[0x4001] == 'B') && (rom[3] & 0xC0) == 0x40;
        if (rom.Length <= 0x10000 && konami + scc + ascii8 + ascii16 < 4 && !bankedHeader) return MsxMapper.Plain;
        MsxMapper best = MsxMapper.Ascii16;
        int score = ascii16;
        if (ascii8 > score) { best = MsxMapper.Ascii8; score = ascii8; }
        if (konami > score) { best = MsxMapper.Konami; score = konami; }
        if (scc > score) { best = MsxMapper.KonamiScc; score = scc; }
        int second = new[] { ascii16, ascii8, konami, scc }.Order().ElementAt(2);
        guess = score < 8 || score < second * 2;
        if (best == MsxMapper.Ascii8 && HasSram8(name)) return MsxMapper.Ascii8Sram;
        if (best == MsxMapper.Ascii16 && HasSram16(name)) return MsxMapper.Ascii16Sram;
        return best;
    }

    /// <summary>The detector's evidence: the program's stores to each board's bank registers (a store to 6000h or 7000h counts
    /// for every board that has a register there).</summary>
    public static (int Konami, int Scc, int Ascii8, int Ascii16) Evidence(byte[] rom)
    {
        ArgumentNullException.ThrowIfNull(rom);
        int konami = 0, scc = 0, ascii8 = 0, ascii16 = 0;
        for (int i = 0; i + 2 < rom.Length; i++)
        {
            byte op = rom[i];
            if (op is not (0x32 or 0x21 or 0x11 or 0x01)) continue;
            int a = rom[i + 1] | rom[i + 2] << 8;
            if (a is not (0x5000 or 0x6000 or 0x6800 or 0x7000 or 0x7800 or 0x77FF or 0x8000 or 0x9000 or 0xA000 or 0xB000)) continue;
            // LD (nn),A, or LD HL / DE / BC,nn followed within four bytes by a store through that pair
            if (op != 0x32 && !StoresThrough(rom, i + 3, op)) continue;
            switch (a)
            {
                case 0x5000: case 0x9000: case 0xB000: scc++; break;
                case 0x8000: case 0xA000: konami++; break;
                case 0x6800: case 0x7800: ascii8++; break;
                case 0x77FF: ascii16++; break;
                case 0x6000: konami++; ascii8++; ascii16++; break;
                case 0x7000: scc++; ascii8++; ascii16++; break;
            }
        }
        return (konami, scc, ascii8, ascii16);
    }

    static bool StoresThrough(byte[] rom, int from, byte op)
    {
        for (int i = from; i < from + 4 && i < rom.Length; i++)
        {
            byte b = rom[i];
            if (op == 0x21 && b is 0x77 or 0x36 or 0x70 or 0x71 or 0x72 or 0x73) return true;
            if (op == 0x11 && b == 0x12 || op == 0x01 && b == 0x02) return true;
        }
        return false;
    }

    // the battery-backed ASCII games (their manuals' "save" feature; titles as the No-Intro set names them)
    static readonly string[] Sram8Titles = ["Xanadu", "Royal Blood", "Daisenryaku", "Harry Fox", "Ikari", "Super Daisenryaku", "Dires", "Nobunaga", "Sangokushi", "Genghis Khan", "Aoki Ookami", "Teitoku"];
    static readonly string[] Sram16Titles = ["Hydlide II", "Hydlide 2", "Hydlide - Shine of Darkness"];

    static bool HasSram8(string name) => Sram8Titles.Any(t => name.Contains(t, StringComparison.OrdinalIgnoreCase));
    static bool HasSram16(string name) => Sram16Titles.Any(t => name.Contains(t, StringComparison.OrdinalIgnoreCase));
}
