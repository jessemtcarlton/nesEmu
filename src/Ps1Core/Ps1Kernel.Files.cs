using System.Buffers.Binary;
using System.Text;
using NesCore.Media;

namespace Ps1Core;

public sealed partial class Ps1Kernel
{
    // the operations a step trap finishes
    const int OpNone = 0, OpCdFile = 1, OpCardRead = 2, OpCardWrite = 3, OpExeBody = 4, OpHeader = 5, OpCdSectors = 6;
    const int DevNone = 0, DevCdrom = 1, DevCard = 2, DevTty = 3;
    // the FCB's fields (psx-spx "File Control Blocks")
    const uint FcbStatus = 0x00, FcbPort = 0x04, FcbPos = 0x10, FcbFlags = 0x14, FcbError = 0x18, FcbDcb = 0x1C, FcbSize = 0x20,
        FcbLbn = 0x24, FcbNumber = 0x28, FcbBytes = 0x2C;

    /// <summary>The FCB of a handle in use, or 0.</summary>
    uint Fcb(int fd)
    {
        if (fd < 0 || fd >= 16) return 0;
        uint f = Ps1BuiltInBiosData.FcbTable + (uint)fd * FcbBytes;
        return Rd32(f + FcbStatus) != 0 ? f : 0;
    }

    int FreeFd()
    {
        for (int fd = 2; fd < 16; fd++)
            if (Rd32(Ps1BuiltInBiosData.FcbTable + (uint)fd * FcbBytes) == 0) return fd;
        return -1;
    }

    /// <summary>The device of a file name ("cdrom:\DIR\FILE;1", "bu00:NAME", "tty00:"), its port number and the rest.</summary>
    static int Device(string name, out int port, out string path)
    {
        port = 0;
        path = "";
        int colon = name.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0) return DevNone;
        string dev = name[..colon];
        path = name[(colon + 1)..];
        int d = dev.Length;
        while (d > 0 && Uri.IsHexDigit(dev[d - 1])) d--;
        if (d < dev.Length) port = Convert.ToInt32(dev[d..], 16);
        return dev[..d] switch { "cdrom" => DevCdrom, "bu" => DevCard, "tty" => DevTty, _ => DevNone };
    }

    uint DcbOf(int dev) => dev switch
    {
        DevTty => Ps1BuiltInBiosData.DcbTable,
        DevCdrom => Ps1BuiltInBiosData.DcbTable + 0x50,
        _ => Ps1BuiltInBiosData.DcbTable + 0xA0,
    };

    /// <summary>C(12h) InstallDevices: the FCBs cleared (handles 0 and 1 the TTY's), the DCBs of tty, cdrom and bu (psx-spx
    /// "Device Control Blocks": the names, flags, sector sizes; the function pointers are the A(5Bh..6Eh) functions).</summary>
    void InstallDevices()
    {
        for (uint o = 0; o < FcbBytes * 16; o += 4) Wr32(Ps1BuiltInBiosData.FcbTable + o, 0);
        for (uint o = 0; o < 0x50 * 10; o += 4) Wr32(Ps1BuiltInBiosData.DcbTable + o, 0);
        uint names = Ps1BuiltInBiosData.DeviceNames;
        uint tty = names, ttyLong = names + 4, cd = names + 12, cdLong = names + 18, bu = names + 25, buLong = names + 28;
        void Dcb(uint d, uint shortName, uint flags, uint sector, uint longName, int firstFn, int count)
        {
            Wr32(d + 0x00, shortName);
            Wr32(d + 0x04, flags);
            Wr32(d + 0x08, sector);
            Wr32(d + 0x0C, longName);
            for (int i = 0; i < count; i++) Wr32(d + 0x10 + (uint)i * 4, Rd32(0x80000200 + (uint)(firstFn + i) * 4));
        }
        Dcb(DcbOf(DevTty), tty, 1, 1, ttyLong, 0x5B, 1);
        Dcb(DcbOf(DevCdrom), cd, 0x14, 0x800, cdLong, 0x5F, 0);
        Dcb(DcbOf(DevCard), bu, 0x14, 0x80, buLong, 0x65, 0);
        for (int fd = 0; fd < 2; fd++)
        {
            uint f = Ps1BuiltInBiosData.FcbTable + (uint)fd * FcbBytes;
            Wr32(f + FcbStatus, fd == 0 ? 1u : 2u);
            Wr32(f + FcbFlags, 1);
            Wr32(f + FcbDcb, DcbOf(DevTty));
            Wr32(f + FcbNumber, (uint)fd);
        }
    }

    // ------------------------------------------------------------------ open, seek, close

    int Open(uint nameAddr, uint mode)
    {
        string name = Cstr(nameAddr, 128);
        int dev = Device(name, out int port, out string path);
        if (dev == DevNone) return Fail(0x13);
        int fd = FreeFd();
        if (fd < 0) return Fail(0x18);
        uint f = Ps1BuiltInBiosData.FcbTable + (uint)fd * FcbBytes;
        uint size, lbn;
        switch (dev)
        {
            case DevCdrom:
                {
                    var disc = _m.Cd.Disc;
                    if (disc == null || Ps1Disc.Find(disc, path) is not { } found) { _m.Cycles += SeekCycles; return Fail(2); }
                    size = (uint)found.Size;
                    lbn = (uint)found.Lba;
                    _m.Cycles += SeekCycles;
                    break;
                }
            case DevCard:
                {
                    int slot = port >> 4;
                    if ((port & 0xF) != 0 || slot > 1) return Fail(6);
                    if (!_m.Sio.CardInserted[slot] || !Formatted(slot)) return Fail(0x10);
                    int entry = FindEntry(slot, path, false);
                    if ((mode & 0x200) != 0)
                    {
                        if (entry >= 0) return Fail(0x11);
                        int blocks = Math.Max(1, (int)(mode >> 16));
                        entry = Create(slot, path, blocks);
                        if (entry < 0) return Fail(0x1C);
                    }
                    else if (entry < 0) return Fail(2);
                    size = DirWord(slot, entry, 4);
                    lbn = (uint)entry;
                    _m.Cycles += CardSectorCycles;
                    break;
                }
            default:
                size = 0;
                lbn = 0;
                break;
        }
        for (uint o = 0; o < FcbBytes; o += 4) Wr32(f + o, 0);
        Wr32(f + FcbStatus, mode == 0 ? 1 : mode);
        Wr32(f + FcbPort, (uint)port);
        Wr32(f + FcbFlags, dev == DevTty ? 1u : 0x14u);
        Wr32(f + FcbDcb, DcbOf(dev));
        Wr32(f + FcbSize, size);
        Wr32(f + FcbLbn, lbn);
        Wr32(f + FcbNumber, (uint)fd);
        return fd;
    }

    int DevOf(uint f)
    {
        uint d = Rd32(f + FcbDcb);
        return d == DcbOf(DevCdrom) ? DevCdrom : d == DcbOf(DevCard) ? DevCard : DevTty;
    }

    int Lseek(int fd, int offset, int type)
    {
        uint f = Fcb(fd);
        if (f == 0) return Fail(9);
        int pos = (int)Rd32(f + FcbPos);
        switch (type)
        {
            case 0: pos = offset; break;
            case 1: pos += offset; break;
            case 2: pos = (int)Rd32(f + FcbSize) + offset; break; // psx-spx: "bugs" (the original's result is not given)
            default: Wr32(f + FcbError, 0x16); return Fail(0x16);
        }
        Wr32(f + FcbPos, (uint)pos);
        return pos;
    }

    int Close(int fd)
    {
        uint f = Fcb(fd);
        if (f == 0) return Fail(9);
        if (fd >= 2) Wr32(f + FcbStatus, 0);
        return fd;
    }

    // ------------------------------------------------------------------ read and write (started here, finished by Step)

    uint ReadStart(int fd, uint addr, int len, bool write)
    {
        uint f = Fcb(fd);
        if (f == 0) return (uint)Fail(9);
        int dev = DevOf(f);
        uint pos = Rd32(f + FcbPos), size = Rd32(f + FcbSize);
        if (len < 0) { Wr32(f + FcbError, 0x16); return (uint)Fail(0x16); }
        if (dev == DevTty)
        {
            if (!write) return 0;
            if (Tty != null) for (int i = 0; i < len; i++) Tty.Append((char)_m.Peek8(addr + (uint)i));
            return (uint)len;
        }
        if (dev == DevCdrom)
        {
            if (write) return 0; // psx-spx: writing to the CD-ROM returns 0
            int n = (int)Math.Min((long)len, Math.Max(0, (long)size - pos));
            if (n == 0) return 0;
            int sectors = (int)((pos % 2048 + n + 2047) / 2048);
            Begin(OpCdFile, fd, addr, n, (int)Rd32(f + FcbLbn), (int)pos, SeekCycles + sectors * SectorCycles, (uint)n);
            Wr32(f + FcbPos, pos + (uint)n);
            return Busy;
        }
        // the memory card: whole sectors only
        if ((pos & 0x7F) != 0 || (len & 0x7F) != 0) { Wr32(f + FcbError, 0x16); return (uint)Fail(0x16); }
        if (pos >= size) { Wr32(f + FcbError, 0x16); return (uint)Fail(0x16); }
        int m = (int)Math.Min((long)len, (long)size - pos);
        if ((Rd32(f + FcbStatus) & 0x8000) != 0) QueueEvent((uint)fd, 4); // asynchronous: the handle's event as well
        Begin(write ? OpCardWrite : OpCardRead, fd, addr, m, (int)Rd32(f + FcbLbn), (int)pos, (m / 128) * CardSectorCycles, (uint)m);
        Wr32(f + FcbPos, pos + (uint)m);
        return Busy;
    }

    void Begin(int op, int fd, uint addr, int len, int lba, int size, long cycles, uint result)
    {
        _op = op;
        _opFd = fd;
        _opAddr = addr;
        _opLen = len;
        _opLba = lba;
        _opSize = size;
        _opResult = result;
        _opReady = _m.Cycles + cycles;
    }

    /// <summary>The step of the operation in progress: BUSY until its data has arrived (the time up to then, or up to the next
    /// event, passes at once: the CPU would only wait), then its result.</summary>
    uint Step()
    {
        if (_op == OpNone) return 0xFFFFFFFF;
        if (_m.Cycles < _opReady)
        {
            long to = Math.Min(_opReady, _m.NextEvent);
            if (to > _m.Cycles) _m.Cycles = to;
            if (_m.Cycles < _opReady) return Busy;
        }
        int op = _op;
        _op = OpNone;
        switch (op)
        {
            case OpCdFile: CopyFromDisc(_opLba, _opSize, _opLen, _opAddr); break;
            case OpCdSectors: CopyFromDisc(_opLba, 0, _opLen, _opAddr); break;
            case OpExeBody:
                CopyFromDisc(_opLba, 0, _opLen, _opAddr);
                _m.Cpu.InvalidateDecode();
                Array.Clear(_m.Cpu.ICacheTag);
                break;
            case OpCardRead: CardFile(_opFd, _opSize, _opLen, _opAddr, false); break;
            case OpCardWrite: CardFile(_opFd, _opSize, _opLen, _opAddr, true); break;
        }
        if (op is OpCardRead or OpCardWrite) QueueEvent(0xF4000001, 4);
        return _opResult;
    }

    /// <summary><paramref name="len"/> bytes of the file at <paramref name="lba"/> from byte <paramref name="pos"/> on.</summary>
    void CopyFromDisc(int lba, int pos, int len, uint addr)
    {
        var disc = _m.Cd.Disc;
        if (disc == null) return;
        Span<byte> sector = stackalloc byte[CdImage.UserDataSize];
        int done = 0;
        while (done < len)
        {
            int at = pos + done;
            if (!disc.ReadUser(lba + at / 2048, sector)) return;
            int o = at % 2048, n = Math.Min(2048 - o, len - done);
            WrBlock(addr + (uint)done, sector.Slice(o, n));
            done += n;
        }
    }

    int Getc(int fd)
    {
        uint f = Fcb(fd);
        if (f == 0) return Fail(9);
        if (DevOf(f) != DevCdrom) return -1;
        uint pos = Rd32(f + FcbPos), size = Rd32(f + FcbSize);
        if (pos >= size) return -1;
        var disc = _m.Cd.Disc;
        Span<byte> sector = stackalloc byte[CdImage.UserDataSize];
        if (disc == null || !disc.ReadUser((int)Rd32(f + FcbLbn) + (int)(pos / 2048), sector)) return -1;
        Wr32(f + FcbPos, pos + 1);
        return (sbyte)sector[(int)(pos % 2048)];
    }

    int Putc(int c, int fd)
    {
        uint f = Fcb(fd);
        if (f == 0) return Fail(9);
        if (DevOf(f) == DevTty) { Tty?.Append((char)(c & 0xFF)); return 1; }
        return 0;
    }

    // ------------------------------------------------------------------ executables

    /// <summary>A(42h) Load / A(41h) LoadTest: the header's bytes 10h..4Bh to <paramref name="hdr"/> now, the body (Load) when
    /// its sectors have arrived. 1 when started, -1 when the file is missing or not a PS-X EXE.</summary>
    uint LoadStart(uint nameAddr, uint hdr, bool body)
    {
        string name = Cstr(nameAddr, 128);
        var disc = _m.Cd.Disc;
        if (Device(name, out _, out string path) != DevCdrom || disc == null || Ps1Disc.Find(disc, path) is not { } f)
        {
            _m.Cycles += SeekCycles;
            return (uint)Fail(2);
        }
        Span<byte> head = stackalloc byte[CdImage.UserDataSize];
        if (!disc.ReadUser(f.Lba, head) || !head[..8].SequenceEqual("PS-X EXE"u8)) { _m.Cycles += SeekCycles; return (uint)Fail(0x10); }
        WrBlock(hdr, head.Slice(0x10, 0x3C));
        if (!body)
        {
            Begin(OpHeader, 0, 0, 0, 0, 0, SeekCycles + SectorCycles, 1);
            return Busy;
        }
        uint dest = BinaryPrimitives.ReadUInt32LittleEndian(head[0x18..]);
        int size = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(head[0x1C..]), (uint)Math.Max(0, f.Size - 0x800));
        int sectors = 1 + (size + 2047) / 2048;
        Begin(OpExeBody, 0, dest, size, f.Lba + 1, 0, SeekCycles + sectors * SectorCycles, 1);
        return Busy;
    }

    // ------------------------------------------------------------------ CD-ROM sectors

    int CdGetLbn(uint nameAddr)
    {
        var disc = _m.Cd.Disc;
        string name = Cstr(nameAddr, 128);
        int colon = name.IndexOf(':', StringComparison.Ordinal);
        if (colon >= 0) name = name[(colon + 1)..];
        _m.Cycles += SeekCycles;
        return disc != null && Ps1Disc.Find(disc, name) is { } f ? f.Lba : -1;
    }

    uint CdReadStart(int count, int sector, uint addr)
    {
        if (_m.Cd.Disc == null || count <= 0) return 0xFFFFFFFF;
        Begin(OpCdSectors, 0, addr, count * 2048, sector, 0, SeekCycles + count * SectorCycles, (uint)count);
        return Busy;
    }

    // ------------------------------------------------------------------ directories (firstfile / nextfile)

    // the search: its device, slot, next entry and pattern
    int _findDev, _findSlot, _findNext, _findLba, _findLen;
    readonly byte[] _findPattern = new byte[64];

    uint FirstFile(uint patternAddr, uint dirent)
    {
        string name = Cstr(patternAddr, 128);
        int dev = Device(name, out int port, out string path);
        _findDev = dev;
        _findSlot = port >> 4;
        _findNext = 0;
        string pat = path;
        if (dev == DevCdrom)
        {
            path = path.Replace('/', '\\');
            int slash = path.LastIndexOf('\\');
            string dir = slash > 0 ? path[..slash] : "";
            pat = slash >= 0 ? path[(slash + 1)..] : path;
            var disc = _m.Cd.Disc;
            if (disc == null || DirExtent(disc, dir) is not { } ext) return 0;
            (_findLba, _findLen) = ext;
        }
        Array.Clear(_findPattern);
        Encoding.ASCII.GetBytes(pat.Length > 63 ? pat[..63] : pat).CopyTo(_findPattern, 0);
        return NextFile(dirent);
    }

    uint NextFile(uint dirent)
    {
        string pat = Encoding.ASCII.GetString(_findPattern).TrimEnd('\0');
        if (_findDev == DevCard)
        {
            if (_findSlot > 1 || !_m.Sio.CardInserted[_findSlot]) return 0;
            bool deleted = Rd32(Ps1BuiltInBiosData.CardFindMode) == 1;
            for (int e = _findNext; e < 15; e++)
            {
                uint state = DirWord(_findSlot, e, 0);
                if (state != (deleted ? 0xA1u : 0x51u)) continue;
                string n = DirName(_findSlot, e);
                if (!Matches(n, pat)) continue;
                _findNext = e + 1;
                WriteDirent(dirent, n, deleted ? 0xA0u : 0x50u, DirWord(_findSlot, e, 4), (uint)(e + 1) * 64);
                return dirent;
            }
            _findNext = 15;
            return 0;
        }
        if (_findDev == DevCdrom)
        {
            var disc = _m.Cd.Disc;
            if (disc == null) return 0;
            int i = 0;
            foreach (var (n, lba, size, isDir) in DirEntries(disc, _findLba, _findLen))
            {
                if (i++ < _findNext) continue;
                _findNext = i;
                if (isDir || !Matches(n, pat)) continue;
                WriteDirent(dirent, n, 0, (uint)size, (uint)lba);
                return dirent;
            }
        }
        return 0;
    }

    void WriteDirent(uint d, string name, uint attr, uint size, uint sector)
    {
        for (uint o = 0; o < 0x28; o += 4) Wr32(d + o, 0);
        WrCstr(d, name, 0x14);
        Wr32(d + 0x14, attr);
        Wr32(d + 0x18, size);
        Wr32(d + 0x20, sector);
    }

    /// <summary>A name against a pattern: '?' any one character (an ending 0 included: psx-spx "BUG"), '*' all the rest.
    /// Case is ignored on the CD (its names are upper case), not on the card.</summary>
    bool Matches(string name, string pat)
    {
        bool cd = _findDev == DevCdrom;
        if (cd) { int semi = name.IndexOf(';', StringComparison.Ordinal); if (semi >= 0) name = name[..semi]; int ps = pat.IndexOf(';', StringComparison.Ordinal); if (ps >= 0) pat = pat[..ps]; }
        for (int i = 0; i < pat.Length; i++)
        {
            char p = pat[i];
            if (p == '*') return true;
            if (i >= name.Length) return p == '?';
            if (p == '?') continue;
            if (cd ? char.ToUpperInvariant(p) != char.ToUpperInvariant(name[i]) : p != name[i]) return false;
        }
        return name.Length == pat.Length;
    }

    /// <summary>The first sector and size of a directory ("" the root).</summary>
    static (int Lba, int Size)? DirExtent(CdImage disc, string dir)
    {
        var pvd = new byte[CdImage.UserDataSize];
        if (!disc.ReadUser(16, pvd) || pvd[0] != 1) return null;
        int lba = BinaryPrimitives.ReadInt32LittleEndian(pvd.AsSpan(156 + 2));
        int size = BinaryPrimitives.ReadInt32LittleEndian(pvd.AsSpan(156 + 10));
        foreach (var part in dir.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            bool found = false;
            foreach (var (name, l, n, isDir) in DirEntries(disc, lba, size))
            {
                if (!isDir || !name.Equals(part, StringComparison.OrdinalIgnoreCase)) continue;
                (lba, size, found) = (l, n, true);
                break;
            }
            if (!found) return null;
        }
        return (lba, size);
    }

    /// <summary>A directory's records: name, first sector, size, whether it is a directory (the . and .. records left out).</summary>
    static IEnumerable<(string Name, int Lba, int Size, bool Dir)> DirEntries(CdImage disc, int lba, int size)
    {
        var sector = new byte[CdImage.UserDataSize];
        int sectors = Math.Min((size + 2047) / 2048, 64);
        for (int s = 0; s < sectors; s++)
        {
            if (!disc.ReadUser(lba + s, sector)) yield break;
            int pos = 0;
            while (pos < CdImage.UserDataSize - 33)
            {
                int len = sector[pos];
                if (len == 0) break;
                if (pos + len > CdImage.UserDataSize || len < 34) yield break;
                int nameLen = sector[pos + 32];
                if (33 + nameLen > len) yield break;
                if (!(nameLen == 1 && sector[pos + 33] <= 1))
                {
                    yield return (Encoding.ASCII.GetString(sector, pos + 33, nameLen),
                        BinaryPrimitives.ReadInt32LittleEndian(sector.AsSpan(pos + 2)),
                        BinaryPrimitives.ReadInt32LittleEndian(sector.AsSpan(pos + 10)),
                        (sector[pos + 25] & 2) != 0);
                }
                pos += len;
            }
        }
    }
}
