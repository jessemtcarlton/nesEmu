using System.Text;

namespace Ps1Core;

public sealed partial class Ps1Kernel
{
    /// <summary>A card sector through the BIOS: the original reads or writes about one sector a frame (psx-spx "Poor Memcard
    /// Performance"); BeamRacer takes a frame per sector too.</summary>
    const long CardSectorCycles = Psx.CpuClock / 60;
    const int Frame = 128, BlockBytes = 0x2000;

    // the low-level card operation of each slot: status (1 ready, 2 reading, 4 writing, 8 info, 11h no card, 21h error),
    // the operation, its sector and address, when it is through; whether _new_card said to ignore the card's "fresh" flag
    // (the card's own FLAG bit 3, Sio.CardFlag) on the next operation
    readonly int[] _cardStatus = new int[2], _cardOp = new int[2], _cardSector = new int[2];
    readonly uint[] _cardAddr = new uint[2];
    readonly long[] _cardReady = new long[2];
    readonly bool[] _cardIgnoreFresh = new bool[2];
    int _cardChan, _cardAuto;
    // the events to deliver on the next vertical blanks (class, spec)
    readonly uint[] _evClass = new uint[16], _evSpec = new uint[16];
    int _evCount;

    const uint SwCard = 0xF4000001, HwCard = 0xF0000011;
    const int CardIdle = 0, CardReading = 2, CardWriting = 4, CardInfo = 8, CardWriteTest = 9, CardLoad = 10, CardInfoSub = 11;

    void ResetCards()
    {
        for (int s = 0; s < 2; s++)
        {
            _cardStatus[s] = 1;
            _cardOp[s] = CardIdle;
            _cardSector[s] = 0;
            _cardAddr[s] = 0;
            _cardReady[s] = 0;
            _cardIgnoreFresh[s] = false;
        }
        _cardChan = _cardAuto = 0;
        _evCount = 0;
        _findDev = _findSlot = _findNext = _findLba = _findLen = 0;
        Array.Clear(_findPattern);
    }

    void QueueEvent(uint cls, uint spec)
    {
        if (_evCount >= _evClass.Length) return;
        _evClass[_evCount] = cls;
        _evSpec[_evCount] = spec;
        _evCount++;
    }

    void CardCall(int code)
    {
        int slot = (int)((R(4) >> 4) & 1);
        switch (code)
        {
            case HCardTick: CardTick(); break;
            case HCardInit2: break;
            case HCardInit:
                // SCPH-1001 (black box, ps1bios "card: _bu_init"): a formatted card's fresh flag is cleared at once (its write
                // test); an unformatted card keeps it, so its reads and _card_info give 2000h until something is written
                for (int s = 0; s < 2; s++)
                {
                    _cardIgnoreFresh[s] = false;
                    if (_m.Sio.CardInserted[s] && Formatted(s)) _m.Sio.CardFlag[s] &= unchecked((byte)~0x08);
                }
                _cardAuto = 0;
                _m.Cycles += 2 * 26 * CardSectorCycles / 8; // the directories (psx-spx: 26 sectors each), read at once
                Ret(1);
                break;
            case HCardInfo: Ret(StartCard(slot, CardInfo, 0, 0)); break;
            case HCardInfoSub: Ret(StartCard(slot, CardInfoSub, 0, 0)); break;
            case HCardLoad: Ret(StartCard(slot, CardLoad, 0, 0)); break;
            case HCardAuto: _cardAuto = (int)R(4); Ret(1); break;
            case HCardClear: Ret(StartCard(slot, CardWriteTest, 0x3F, 0)); break;
            case HCardRead: Ret(R(5) > 0x400 ? 0 : StartCard(slot, CardReading, (int)R(5), R(6))); break;
            case HCardWrite: Ret(R(5) > 0x400 ? 0 : StartCard(slot, CardWriting, (int)R(5), R(6))); break;
            case HCardNew: _cardIgnoreFresh[0] = _cardIgnoreFresh[1] = true; Ret(1); break;
            case HCardChan: Ret(_cardChan); break;
            case HCardStatus: Ret(_cardStatus[(int)(R(4) & 1)]); break;
            default: Unknown?.Invoke($"trap {code:X2}h"); Ret(0); break;
        }
    }

    int StartCard(int slot, int op, int sector, uint addr)
    {
        _cardOp[slot] = op;
        _cardSector[slot] = sector;
        _cardAddr[slot] = addr;
        // a directory read (26 sectors) only on a formatted card: SCPH-1001 answers at once for a missing or unformatted one
        bool dir = op == CardLoad && _m.Sio.CardInserted[slot] && Formatted(slot);
        _cardReady[slot] = _m.Cycles + (dir ? 26 : 1) * CardSectorCycles;
        _cardStatus[slot] = op switch { CardReading or CardLoad => 2, CardWriting or CardWriteTest => 4, _ => 8 };
        return 1;
    }

    /// <summary>On each vertical blank (the PadCard element): the card operations that are through finish; one queued event
    /// is handed back (v0 class, v1 spec), or v0 = 0. The events are those SCPH-1001 delivers (black box, ps1bios "card
    /// events"): _card_info, _card_load and card_write_test give the same spec as SwCARD (F4000001h) and HwCARD (F0000011h), a
    /// sector read or write and B(4Dh) HwCARD only; a card whose fresh flag is set (and not ignored by _new_card) answers 2000h, and is not written.</summary>
    void CardTick()
    {
        for (int s = 0; s < 2; s++)
        {
            if (_cardOp[s] == CardIdle || _m.Cycles < _cardReady[s]) continue;
            int op = _cardOp[s];
            _cardOp[s] = CardIdle;
            _cardChan = s << 4;
            bool both = op is CardInfo or CardWriteTest or CardLoad; // SwCARD as well as HwCARD
            if (!_m.Sio.CardInserted[s])
            {
                _cardStatus[s] = 0x11;
                if (both) QueueEvent(SwCard, 0x100);
                QueueEvent(HwCard, 0x100);
                continue;
            }
            _cardStatus[s] = 1;
            bool fresh = (_m.Sio.CardFlag[s] & 0x08) != 0 && !_cardIgnoreFresh[s];
            _cardIgnoreFresh[s] = false;
            int at = s * Sio.CardSize + _cardSector[s] * Frame;
            uint spec = fresh ? 0x2000u : 4u;
            switch (op)
            {
                case CardReading:
                    if (!fresh && _cardSector[s] < 0x400) WrBlock(_cardAddr[s], _m.Sio.Cards.AsSpan(at, Frame));
                    break;
                case CardWriting:
                    if (!fresh && _cardSector[s] < 0x400)
                    {
                        RdBlock(_cardAddr[s], _m.Sio.Cards.AsSpan(at, Frame));
                        _m.Sio.CardDirty = true;
                        _m.Sio.CardFlag[s] &= unchecked((byte)~0x08); // a write clears the card's fresh flag
                    }
                    break;
                case CardWriteTest:
                    _m.Sio.CardFlag[s] &= unchecked((byte)~0x08);
                    spec = 4;
                    break;
                case CardLoad:
                    spec = fresh || !Formatted(s) ? 0x2000u : 4u;
                    break;
            }
            if (both) QueueEvent(SwCard, spec);
            QueueEvent(HwCard, spec);
        }
        if (_evCount == 0) { Ret(0); return; }
        Ret(_evClass[0]);
        _m.Cpu.R[3] = _evSpec[0];
        for (int i = 1; i < _evCount; i++) { _evClass[i - 1] = _evClass[i]; _evSpec[i - 1] = _evSpec[i]; }
        _evCount--;
    }

    // ------------------------------------------------------------------ the card's file system (psx-spx "Memory Card Data
    // Format"): frame 0 "MC", directory frames 1..15 (one a block), the broken sector list in frames 16..35, the data blocks

    Span<byte> Card(int slot) => _m.Sio.Cards.AsSpan(slot * Sio.CardSize, Sio.CardSize);

    bool Formatted(int slot) => Card(slot)[0] == 'M' && Card(slot)[1] == 'C';

    uint DirWord(int slot, int entry, int offset)
    {
        var d = Card(slot).Slice((entry + 1) * Frame + offset, 4);
        return (uint)(d[0] | d[1] << 8 | d[2] << 16 | d[3] << 24);
    }

    string DirName(int slot, int entry)
    {
        var d = Card(slot).Slice((entry + 1) * Frame + 0x0A, 21);
        int n = d.IndexOf((byte)0);
        return Encoding.ASCII.GetString(n < 0 ? d : d[..n]);
    }

    static void Checksum(Span<byte> frame)
    {
        byte x = 0;
        for (int i = 0; i < 0x7F; i++) x ^= frame[i];
        frame[0x7F] = x;
    }

    void SetDir(int slot, int entry, uint state, uint size, int next, string? name)
    {
        var f = Card(slot).Slice((entry + 1) * Frame, Frame);
        f.Clear();
        f[0] = (byte)state;
        f[4] = (byte)size; f[5] = (byte)(size >> 8); f[6] = (byte)(size >> 16); f[7] = (byte)(size >> 24);
        f[8] = (byte)next; f[9] = (byte)(next >> 8);
        if (name != null) Encoding.ASCII.GetBytes(name.Length > 20 ? name[..20] : name).CopyTo(f[0x0A..]);
        Checksum(f);
        _m.Sio.CardDirty = true;
    }

    /// <summary>The directory entry (0..14) of a file's first block, or -1; '?' wildcards allowed (psx-spx).</summary>
    int FindEntry(int slot, string name, bool deleted)
    {
        int keep = _findDev;
        _findDev = DevCard;
        try
        {
            for (int e = 0; e < 15; e++)
                if (DirWord(slot, e, 0) == (deleted ? 0xA1u : 0x51u) && Matches(DirName(slot, e), name)) return e;
            return -1;
        }
        finally { _findDev = keep; }
    }

    /// <summary>A new file of <paramref name="blocks"/> blocks (the free ones in order, chained); its first entry, or -1.</summary>
    int Create(int slot, string name, int blocks)
    {
        Span<int> free = stackalloc int[15];
        int n = 0;
        for (int e = 0; e < 15 && n < blocks; e++)
            if ((DirWord(slot, e, 0) & 0xF0) == 0xA0) free[n++] = e;
        if (n < blocks) return -1;
        for (int i = 0; i < n; i++)
        {
            uint state = i == 0 ? 0x51u : i == n - 1 ? 0x53u : 0x52u;
            SetDir(slot, free[i], state, i == 0 ? (uint)(blocks * BlockBytes) : 0, i == n - 1 ? 0xFFFF : free[i + 1], i == 0 ? name : null);
        }
        return free[0];
    }

    /// <summary>The bytes of a card file from <paramref name="pos"/> on, read into or written from memory.</summary>
    void CardFile(int fd, int pos, int len, uint addr, bool write)
    {
        uint f = Ps1BuiltInBiosData.FcbTable + (uint)fd * FcbBytes;
        int slot = (int)(Rd32(f + FcbPort) >> 4) & 1;
        int block = (int)Rd32(f + FcbLbn);
        var card = Card(slot);
        for (int skip = pos / BlockBytes; skip > 0 && block >= 0 && block < 15; skip--)
        {
            int next = (int)(DirWord(slot, block, 8) & 0xFFFF);
            block = next == 0xFFFF ? -1 : next;
        }
        int done = 0, o = pos % BlockBytes;
        while (done < len && block >= 0 && block < 15)
        {
            int n = Math.Min(BlockBytes - o, len - done);
            var area = card.Slice((block + 1) * BlockBytes + o, n);
            if (write) { RdBlock(addr + (uint)done, area); _m.Sio.CardDirty = true; }
            else WrBlock(addr + (uint)done, area);
            done += n;
            o = 0;
            int next = (int)(DirWord(slot, block, 8) & 0xFFFF);
            block = next == 0xFFFF ? -1 : next;
        }
    }

    /// <summary>B(41h) format("bu00:"): a new empty card (psx-spx's layout: "MC", fifteen free entries, an empty broken
    /// sector list, FFh in the unused frames, the write test frame as frame 0).</summary>
    int Format(uint nameAddr)
    {
        if (Device(Cstr(nameAddr, 64), out int port, out _) != DevCard || (port >> 4) > 1) return 0;
        int slot = port >> 4;
        if (!_m.Sio.CardInserted[slot]) return 0;
        FormatCard(Card(slot));
        _m.Sio.CardDirty = true;
        _m.Sio.CardFlag[slot] &= unchecked((byte)~0x08); // written: no longer a fresh card
        _m.Cycles += 64 * CardSectorCycles;
        return 1;
    }

    /// <summary>Writes an empty, formatted card image.</summary>
    public static void FormatCard(Span<byte> card)
    {
        card[..BlockBytes].Clear();
        var h = card[..Frame];
        h[0] = (byte)'M';
        h[1] = (byte)'C';
        Checksum(h);
        for (int e = 0; e < 15; e++)
        {
            var d = card.Slice((e + 1) * Frame, Frame);
            d[0] = 0xA0;
            d[8] = 0xFF;
            d[9] = 0xFF;
            Checksum(d);
        }
        for (int b = 0; b < 20; b++)
        {
            var d = card.Slice((16 + b) * Frame, Frame);
            d[0] = d[1] = d[2] = d[3] = 0xFF;
            d[8] = d[9] = 0xFF;
            Checksum(d);
        }
        card.Slice(36 * Frame, 27 * Frame).Fill(0xFF);
        card[..Frame].CopyTo(card.Slice(63 * Frame, Frame));
    }

    int Rename(uint oldAddr, uint newAddr)
    {
        int d1 = Device(Cstr(oldAddr, 64), out int p1, out string n1), d2 = Device(Cstr(newAddr, 64), out int p2, out string n2);
        if (d1 != DevCard || d2 != DevCard || p1 != p2) { Fail(0x12); return 0; }
        int slot = (p1 >> 4) & 1;
        int e = FindEntry(slot, n1, false);
        if (e < 0) { Fail(2); return 0; }
        if (FindEntry(slot, n2, false) >= 0) { Fail(0x11); return 0; }
        SetDir(slot, e, DirWord(slot, e, 0), DirWord(slot, e, 4), (int)(DirWord(slot, e, 8) & 0xFFFF), n2);
        _m.Cycles += CardSectorCycles;
        return 1;
    }

    /// <summary>B(45h) erase / B(46h) undelete: the file's entries marked free (A1h-A3h) or in use again (51h-53h).</summary>
    int Erase(uint nameAddr, bool undelete)
    {
        if (Device(Cstr(nameAddr, 64), out int port, out string name) != DevCard) { Fail(0x13); return 0; }
        int slot = (port >> 4) & 1;
        if (!_m.Sio.CardInserted[slot]) { Fail(0x10); return 0; }
        int e = FindEntry(slot, name, undelete);
        if (e < 0) { Fail(2); return 0; }
        if (undelete && FindEntry(slot, name, false) >= 0) { Fail(0x11); return 0; }
        for (int guard = 0; guard < 15 && e >= 0 && e < 15; guard++)
        {
            uint state = DirWord(slot, e, 0);
            uint now = undelete ? state - 0x50 : state + 0x50;
            var f = Card(slot).Slice((e + 1) * Frame, Frame);
            f[0] = (byte)now;
            Checksum(f);
            int next = (int)(DirWord(slot, e, 8) & 0xFFFF);
            e = next == 0xFFFF ? -1 : next;
        }
        _m.Sio.CardDirty = true;
        _m.Cycles += CardSectorCycles;
        return 1;
    }
}
