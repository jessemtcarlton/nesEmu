using NesCore;
using System.Text;

namespace MdCore;

// Backup RAM. The internal 8 KB (the sub CPU's FE0001h-FE3FFFh, odd bytes) and the optional RAM cartridge (the main CPU's
// 400001h size code, 600001h-6FFFFFh data on odd bytes, 7FFFFFh bit 0 write enable). The built-in BIOS's _BURAM functions keep
// files in BeamRacer's own layout of the internal RAM, written down in docs/cleanroom/SEGACD.md: 128 blocks of 64 bytes, the
// last one a signature, the seven before it a directory of 28 entries (name, mode, first block, blocks), the rest data. A file in
// protected mode keeps 32 bytes a block, written twice. Sega's own layout is not documented in the manuals BeamRacer follows, so
// files written here are not readable by an original BIOS's backup RAM manager and the other way round; a game sees only the
// _BURAM functions and does not notice.
public sealed partial class MegaCd
{
    const int BramBlock = 64, BramBlocks = 128, BramDirFirst = 120, BramDataBlocks = 120, BramEntries = 28;
    static readonly byte[] BramSignature = "BEAMRACER-BRAM01"u8.ToArray();

    // the RAM cartridge
    byte[] _cartRam;
    bool _cartWrite;

    /// <summary>Size of the RAM cartridge (0: none; a power of two from 8 KB to 512 KB), chosen before the game loads.</summary>
    [NonState] public int CartRamSize;

    /// <summary>Allocates the RAM cartridge for <see cref="CartRamSize"/> (at load, before states).</summary>
    internal void SetupCartRam()
    {
        int size = CartRamSize is >= 0x2000 and <= 0x80000 && (CartRamSize & (CartRamSize - 1)) == 0 ? CartRamSize : 0;
        CartRamSize = size;
        if (_cartRam.Length != size) { _cartRam = new byte[size]; Array.Fill(_cartRam, (byte)0); }
    }

    /// <summary>Debug hook: each main-CPU access to the RAM cartridge's area (address, true for a write; NesTest scdprobe).</summary>
    [NonState] public Action<uint, bool>? CartRamTrace;

    ushort ReadCartRam(uint a)
    {
        CartRamTrace?.Invoke(a, false);
        if (_cartRam.Length == 0) return 0xFFFF;
        if (a < 0x500000) return (ushort)(0xFF00 | (System.Numerics.BitOperations.Log2((uint)_cartRam.Length) - 13)); // size code: 8 KB << n
        if (a >= 0x7FFFFE) return (ushort)(0xFF00 | (_cartWrite ? 1 : 0));
        if (a >= 0x600000 && a < 0x700000) return (ushort)(0xFF00 | _cartRam[(a - 0x600000) >> 1 & (_cartRam.Length - 1)]);
        return 0xFFFF;
    }

    void WriteCartRam(uint a, byte v, int byteMask)
    {
        CartRamTrace?.Invoke(a, true);
        if (_cartRam.Length == 0 || (byteMask & 1) == 0) return;
        if (a >= 0x7FFFFE) { _cartWrite = (v & 1) != 0; return; }
        if (_cartWrite && a >= 0x600000 && a < 0x700000) _cartRam[(a - 0x600000) >> 1 & (_cartRam.Length - 1)] = v;
    }

    /// <summary>The RAM cartridge's bytes (empty without one).</summary>
    public byte[] CartRam => _cartRam;

    // ---------------------------------------------------------------- the built-in layout

    bool BramFormatted() => _bram.AsSpan((BramBlocks - 1) * BramBlock, BramSignature.Length).SequenceEqual(BramSignature);

    void BramFormat()
    {
        Array.Clear(_bram);
        BramSignature.CopyTo(_bram, (BramBlocks - 1) * BramBlock);
    }

    // ---------------------------------------------------------------- Sega's layout (an original BIOS)

    /// <summary>The last 64 bytes of an empty internal backup RAM in Sega's layout, as Sega's BIOS (US 1.10) wrote them when its own
    /// control panel formatted the RAM (OPTION, FORMAT, YES; run as a black box, docs/cleanroom/SEGACD.md): a format writes
    /// nothing else. Its BRMINIT reads the last 16 bytes ("RAM_CARTRIDGE___") to tell a formatted RAM.</summary>
    static readonly byte[] SegaBramEmpty =
    [
        0x5F, 0x5F, 0x5F, 0x5F, 0x5F, 0x5F, 0x5F, 0x5F, 0x5F, 0x5F, 0x5F, 0x00, 0x00, 0x00, 0x00, 0x40,
        0x00, 0x7D, 0x00, 0x7D, 0x00, 0x7D, 0x00, 0x7D, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        .. "SEGA_CD_ROM"u8, 0x00, 0x01, 0x00, 0x00, 0x00,
        .. "RAM_CARTRIDGE___"u8,
    ];

    /// <summary>Whether the sub CPU has looked at the backup RAM since power-on (<see cref="PrepareBram"/> done).</summary>
    bool _bramPrepared;

    /// <summary>The internal backup RAM holds nothing (all zero): a new save.</summary>
    bool BramBlank() => !_bram.AsSpan().ContainsAnyExcept((byte)0);

    /// <summary>The RAM holds nothing but Sega's empty layout (the last 64 bytes as <see cref="SegaBramEmpty"/>, zeros before
    /// them): what a format writes and nothing else.</summary>
    bool BramSegaEmpty()
    {
        int tail = _bram.Length - SegaBramEmpty.Length;
        return _bram.AsSpan(0, tail).IndexOfAnyExcept((byte)0) < 0 && _bram.AsSpan(tail).SequenceEqual(SegaBramEmpty);
    }

    /// <summary>The RAM is in BeamRacer's layout with no file in it (a format, or the files deleted).</summary>
    bool BramFormattedEmpty() => BramFormatted() && BramFiles() == 0;

    /// <summary>With an original BIOS, a RAM with no file in it (all zero, or BeamRacer's layout with no file) gets Sega's empty
    /// layout when the sub CPU first reads it, as a console's RAM is formatted once (games otherwise stop on "backup RAM not
    /// formatted" and some cannot reach the BIOS's control panel). A RAM holding a file is left as it is. Done at the first
    /// read, not at power-on, so a save loaded after power-on is seen first.</summary>
    void PrepareBram()
    {
        _bramPrepared = true;
        if (_bios.Hle || !(BramBlank() || BramFormattedEmpty())) return;
        Array.Clear(_bram);
        SegaBramEmpty.CopyTo(_bram, _bram.Length - SegaBramEmpty.Length);
    }

    int EntryAt(int i) => BramDirFirst * BramBlock + i * 16;
    bool EntryUsed(int i) => _bram[EntryAt(i)] != 0;
    int EntryStart(int i) => _bram[EntryAt(i) + 12] << 8 | _bram[EntryAt(i) + 13];
    int EntryBlocks(int i) => _bram[EntryAt(i) + 14] << 8 | _bram[EntryAt(i) + 15];
    bool EntryProtected(int i) => _bram[EntryAt(i) + 11] == 0xFF;

    int BramFiles()
    {
        int n = 0;
        for (int i = 0; i < BramEntries; i++) if (EntryUsed(i)) n++;
        return n;
    }

    int BramFree()
    {
        int used = 0;
        for (int i = 0; i < BramEntries; i++) if (EntryUsed(i)) used += EntryBlocks(i);
        return BramDataBlocks - used;
    }

    byte[] ReadName(uint a)
    {
        var n = new byte[11];
        for (int i = 0; i < 11; i++) n[i] = Read8(a + (uint)i);
        return n;
    }

    int FindEntry(byte[] name)
    {
        for (int i = 0; i < BramEntries; i++)
            if (EntryUsed(i) && _bram.AsSpan(EntryAt(i), 11).SequenceEqual(name)) return i;
        return -1;
    }

    /// <summary>Moves the files down so that the free blocks are together at the end.</summary>
    void BramCompact()
    {
        var order = Enumerable.Range(0, BramEntries).Where(EntryUsed).OrderBy(EntryStart).ToArray();
        int next = 0;
        foreach (int i in order)
        {
            int s = EntryStart(i), n = EntryBlocks(i);
            if (s != next) Array.Copy(_bram, s * BramBlock, _bram, next * BramBlock, n * BramBlock);
            _bram[EntryAt(i) + 12] = (byte)(next >> 8); _bram[EntryAt(i) + 13] = (byte)next;
            next += n;
        }
    }

    int BramAllocate(int blocks)
    {
        if (blocks > BramFree()) return -1;
        BramCompact();
        int end = 0;
        for (int i = 0; i < BramEntries; i++) if (EntryUsed(i)) end = Math.Max(end, EntryStart(i) + EntryBlocks(i));
        return end + blocks <= BramDataBlocks ? end : -1;
    }

    static bool NameMatches(ReadOnlySpan<byte> name, ReadOnlySpan<byte> template)
    {
        for (int i = 0; i < 11; i++)
        {
            if (template[i] == '*') return true;
            if (template[i] != name[i]) return false;
        }
        return true;
    }

    /// <summary>The _BURAM functions (d0.w).</summary>
    void Buram()
    {
        int fn = (int)(D(0) & 0xFFFF);
        uint a0 = Sub.A[0], a1 = Sub.A[1];
        Carry(false);
        // in Sega's layout (an original BIOS's RAM, with its saves) a file call finds nothing and writes nothing
        if (fn is 2 or 3 or 4 or 5 or 7 or 8 && !BramFormatted())
        {
            // BRMVERIFY reports no file as d0 0, as it does below for a name it cannot find
            if (fn == 8) SetDw(0, 0);
            Carry(true);
            return;
        }
        void Display()
        {
            var s = "BEAMRACERRAM"u8;
            for (int i = 0; i < 12; i++) Write8(a1 + (uint)i, s[i]);
        }
        switch (fn)
        {
            case 0: // BRMINIT
                Display();
                if (BramFormatted()) SetDw(0, 1);
                else { SetDw(0, 0); SetDw(1, 1); Carry(true); }
                break;
            case 1: // BRMSTAT
                Display();
                if (!BramFormatted()) { SetDw(0, -1); SetDw(1, -1); break; }
                SetDw(0, BramFree());
                SetDw(1, BramFiles());
                break;
            case 2: // BRMSERCH
                {
                    int i = FindEntry(ReadName(a0));
                    if (i < 0) { Carry(true); break; }
                    SetDw(0, EntryBlocks(i));
                    SetD(1, D(1) & 0xFFFFFF00 | (EntryProtected(i) ? 0xFFu : 0u));
                    Sub.A[0] = 0xFE0001 + (uint)(EntryStart(i) * BramBlock * 2);
                    break;
                }
            case 3: // BRMREAD
                {
                    int i = FindEntry(ReadName(a0));
                    if (i < 0) { Carry(true); break; }
                    bool prot = EntryProtected(i);
                    int start = EntryStart(i) * BramBlock, n = EntryBlocks(i);
                    int per = prot ? 32 : 64;
                    for (int b = 0; b < n; b++)
                        for (int k = 0; k < per; k++) Write8(a1 + (uint)(b * per + k), _bram[start + b * BramBlock + k]);
                    SetDw(0, n);
                    SetD(1, D(1) & 0xFFFFFF00 | (prot ? 0xFFu : 0u));
                    break;
                }
            case 4: // BRMWRITE
                {
                    var name = ReadName(a0);
                    bool prot = Read8(a0 + 11) == 0xFF;
                    int n = Read16(a0 + 12);
                    int old = FindEntry(name);
                    if (old >= 0) Array.Clear(_bram, EntryAt(old), 16);
                    int slot = -1;
                    for (int i = 0; i < BramEntries; i++) if (!EntryUsed(i)) { slot = i; break; }
                    int start = n <= 0 || slot < 0 ? -1 : BramAllocate(n);
                    if (start < 0 || name[0] == 0) { Carry(true); break; }
                    int per = prot ? 32 : 64;
                    for (int b = 0; b < n; b++)
                        for (int k = 0; k < per; k++)
                        {
                            byte v = Read8(a1 + (uint)(b * per + k));
                            _bram[(start + b) * BramBlock + k] = v;
                            if (prot) _bram[(start + b) * BramBlock + 32 + k] = v;
                        }
                    int e = EntryAt(slot);
                    name.CopyTo(_bram, e);
                    _bram[e + 11] = (byte)(prot ? 0xFF : 0);
                    _bram[e + 12] = (byte)(start >> 8); _bram[e + 13] = (byte)start;
                    _bram[e + 14] = (byte)(n >> 8); _bram[e + 15] = (byte)n;
                    break;
                }
            case 5: // BRMDEL
                {
                    int i = FindEntry(ReadName(a0));
                    if (i < 0) { Carry(true); break; }
                    Array.Clear(_bram, EntryAt(i), 16);
                    break;
                }
            case 6: // BRMFORMAT: a RAM in Sega's layout with anything in it holds an original BIOS's saves; this format would erase them
                if (!BramFormatted() && !(BramBlank() || BramSegaEmpty())) { Carry(true); break; }
                BramFormat();
                break;
            case 7: // BRMDIR
                {
                    var template = ReadName(a0);
                    int skip = (int)(D(1) >> 16), room = (int)(D(1) & 0xFFFF), written = 0;
                    for (int i = 0; i < BramEntries; i++)
                    {
                        if (!EntryUsed(i) || !NameMatches(_bram.AsSpan(EntryAt(i), 11), template)) continue;
                        if (skip > 0) { skip--; continue; }
                        if (written >= room) { Carry(true); break; }
                        uint d = a1 + (uint)written * 16;
                        for (int k = 0; k < 11; k++) Write8(d + (uint)k, _bram[EntryAt(i) + k]);
                        Write8(d + 11, _bram[EntryAt(i) + 11]);
                        Write16(d + 12, (ushort)EntryStart(i));
                        Write16(d + 14, (ushort)EntryBlocks(i));
                        written++;
                    }
                    break;
                }
            case 8: // BRMVERIFY
                {
                    int i = FindEntry(ReadName(a0));
                    if (i < 0) { SetDw(0, 0); Carry(true); break; }
                    bool prot = Read8(a0 + 11) == 0xFF;
                    int n = Math.Min(Read16(a0 + 12), EntryBlocks(i));
                    int per = prot ? 32 : 64, start = EntryStart(i) * BramBlock;
                    for (int b = 0; b < n; b++)
                        for (int k = 0; k < per; k++)
                            if (Read8(a1 + (uint)(b * per + k)) != _bram[start + b * BramBlock + k]) { SetDw(0, -1); Carry(true); return; }
                    break;
                }
            default: Carry(true); break;
        }
    }

    /// <summary>The names of the files in the built-in layout (for tests and the debugger).</summary>
    public IReadOnlyList<string> BackupFiles()
    {
        var list = new List<string>();
        if (!BramFormatted()) return list;
        for (int i = 0; i < BramEntries; i++)
            if (EntryUsed(i)) list.Add(Encoding.ASCII.GetString(_bram, EntryAt(i), 11).TrimEnd('\0', ' '));
        return list;
    }

    /// <summary>The layouts a save's internal backup RAM can be in (<see cref="LayoutOf"/>).</summary>
    public enum BramLayout { Blank, BeamRacer, Sega, Other }

    /// <summary>The layout of a save file's internal 8 KB: all zero, BeamRacer's (its signature in block 127), Sega's (the last 16
    /// bytes "RAM_CARTRIDGE___", the string BRMINIT looks for), or neither. The host compares the layout of a save it read with
    /// the one it is about to write (<see cref="NesCore.Sync.SaveLayoutGuard"/>).</summary>
    public static BramLayout LayoutOf(ReadOnlySpan<byte> save)
    {
        const int size = BramBlocks * BramBlock;
        if (save.Length < size) return BramLayout.Other;
        var bram = save[..size];
        if (!bram.ContainsAnyExcept((byte)0)) return BramLayout.Blank;
        if (bram.Slice((BramBlocks - 1) * BramBlock, BramSignature.Length).SequenceEqual(BramSignature)) return BramLayout.BeamRacer;
        if (bram[^16..].SequenceEqual("RAM_CARTRIDGE___"u8)) return BramLayout.Sega;
        return BramLayout.Other;
    }

    /// <summary>The guard for a Sega CD save file hosts write: its backups are named for the layouts (<c>.sega.bak</c>,
    /// <c>.beamracer.bak</c>), one per layout.</summary>
    public static NesCore.Sync.SaveLayoutGuard NewLayoutGuard() =>
        new(l => ((BramLayout)l).ToString().ToLowerInvariant(), save => (int)LayoutOf(save));
}
