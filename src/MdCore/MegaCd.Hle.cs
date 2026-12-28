using NesCore;
using M68kCore;
using NesCore.Media;
using NesCore.Scripting;

namespace MdCore;

// BeamRacer's own Sega CD BIOS (used unless the user gives an original boot ROM). The main CPU's ROM holds the vectors, a jump
// table in work RAM at FFFD00h for the interrupts (FFFD06h the vertical interrupt, FFFD0Ch the horizontal one, FFFD12h level 2,
// then the traps and the error exceptions), and a boot routine: one line-A opcode (A000h) that shows BeamRacer's boot screen,
// waits for the disc, loads the initial program (IP) to FF0000h and the system program (SP) to program RAM at 6000h from the
// places the disc's header names, releases the sub CPU and starts the IP's code after its security block (BeamRacer never runs
// that block, which on a real console shows Sega's licence screen). The sub CPU gets a BIOS image in program RAM below 6000h:
// vectors into the documented jump table at 5F0Ah-5FFFh, the user calls set from the SP's header, the main loop of the BIOS
// manual's user call sequence, and line-A opcodes for _CDBIOS, _BURAM, _CDBOOT and _WAITVSYNC whose functions are done here in
// C# against the drive, decoder and backup RAM models. Function numbers, parameters and results are the Mega-CD BIOS Manual's;
// the status table's layout is its CDBSTAT description (docs/cleanroom/SEGACD.md).
public sealed partial class MegaCd
{
    // the sub CPU's BIOS layout
    const int SubEntry = 0x1000, SubLevel2 = 0x1020, SubCdbios = 0x1040, SubBuram = 0x1044, SubCdboot = 0x1048, SubWaitV = 0x104C,
        SubSetJmp = 0x1050, SubRts = 0x1054, SubRte = 0x1056;
    const int StatusTable = 0x5E80, UserMode = 0x5EA6;
    const int SpBase = 0x6000;
    /// <summary>Where the IP starts on the disc (after the 200h-byte system header).</summary>
    const int IpStart = 0x200;

    // the main CPU's ROM layout
    const int MainBoot = 0x200, MainRte = 0x300, MainVint = 0x310, MainNoBackupRam = 0x1500;
    const uint MainJumpTable = 0xFFFD00;

    // boot
    int _hlePhase;
    long _hleBootFrame;
    int _hleMessage = -1;
    // level 2 interrupts handled, and the count the main loop / _WAITVSYNC wait to pass
    long _hleL2Count, _hleMainMark, _hleWaitV = -1;
    // the decoder queue: buffer position of each decoded sector's header and the header itself (mm ss ff mode)
    readonly int[] _qPt = new int[8], _qHdr = new int[8];
    int _qHead, _qCount;
    bool _cdcOn, _stalled, _rereadSector;
    bool _readPrepared;
    int _ledMode;
    int _lastHeader;
    int _hleStatusLow;

    const int QueueMax = 5;

    // ---------------------------------------------------------------- the ROM image

    internal static byte[] BuildMainRom()
    {
        var rom = new byte[McdBios.Size];
        void L(int at, uint v) { rom[at] = (byte)(v >> 24); rom[at + 1] = (byte)(v >> 16); rom[at + 2] = (byte)(v >> 8); rom[at + 3] = (byte)v; }
        void W(int at, int v) { rom[at] = (byte)(v >> 8); rom[at + 1] = (byte)v; }
        L(0, MainJumpTable);
        L(4, MainBoot);
        for (int v = 2; v < 64; v++) L(v * 4, MainRte);
        for (int v = 2; v <= 11; v++) L(v * 4, MainJumpTable + 0x7E + (uint)(v - 2) * 6);
        L(26 * 4, MainJumpTable + 0x12); // level 2
        L(28 * 4, MainJumpTable + 0x0C); // level 4 (H interrupt)
        L(30 * 4, MainJumpTable + 0x06); // level 6 (V interrupt)
        for (int t = 0; t < 16; t++) L((32 + t) * 4, MainJumpTable + 0x18 + (uint)t * 6);
        var sig = "BEAMRACER CD BOOT ROM  CLEAN-ROOM HLE BIOS, NOT SEGA'S"u8;
        sig.CopyTo(rom.AsSpan(0x100));
        W(MainBoot, 0x46FC); W(MainBoot + 2, 0x2700); // move #$2700,sr
        W(MainBoot + 4, 0xA000);                        // the boot (C#)
        W(MainBoot + 6, 0x4ED0);                        // jmp (a0)
        W(MainRte, 0x4E73);
        // Boot ROM routines games' IPs call by address (a jump table of BRA.Ws from 340h), done as Sega's BIOS was seen to do
        // them run as a black box (NesTest scdromcall; docs/cleanroom/SEGACD.md, "Boot ROM routines")
        // the entries not known yet: a line-A opcode BeamRacer's debug hook sees (scdprobe lists them), then RTS
        // (280h-2FFh too: Dune calls 2A0h; 300h-33Fh hold the built-in BIOS's own RTE, 308h and vertical interrupt)
        for (int e = 0x280; e < 0x400; e += 4) if (e is < 0x300 or >= 0x340) { W(e, 0xA0FE); W(e + 2, 0x4E75); }
        void Routine(int entry, int at, params ushort[] code)
        {
            W(entry, 0x6000); W(entry + 2, at - (entry + 2));
            for (int i = 0; i < code.Length; i++) W(at + i * 2, code[i]);
        }
        Routine(0x340, 0x1000, 0x7000, 0x4DF8, 0xFDDE, 0x3CC0, 0x3CC0, 0x3CC0, 0x3CC0, 0x3CC0, 0x3CC0, 0x3CC0, 0x3CC0, 0x3CC0, 0x4E75);
        Routine(0x35C, 0x1080, 0x31C0, 0xFDE4, 0x31C1, 0xFDE6, 0x4E75);
        Routine(0x368, 0x10C0, 0x21C9, 0xFD08, 0x4E75);
        // 344h, a game's vertical interrupt calls it each frame (Final Fight CD, Lords of Thunder): main flag bit 0; when the sub
        // CPU's flag has bit 0, both flags to FFFDDEh, the command words from FFFDE0h to A12010h (each cleared after), the
        // status words from A12020h to FFFDF0h; then the sub CPU's level 2 and main flag bit 1. A4-A6 and D0 left as seen.
        Routine(0x344, 0x1100,
            0x08F9, 0x0000, 0x00A1, 0x200E, // bset #0,$A1200E
            0x4DF8, 0xFDDE,                 // lea $FFFDDE,a6
            0x4BF9, 0x00A1, 0x2001,         // lea $A12001,a5
            0x0839, 0x0000, 0x00A1, 0x200F, // btst #0,$A1200F
            0x671E,                         // beq.s the interrupt
            0x3CF9, 0x00A1, 0x200E,         // move.w $A1200E,(a6)+
            0x49F9, 0x00A1, 0x2010,         // lea $A12010,a4
            0x7007, 0x38D6, 0x425E, 0x51C8, 0xFFFA, // moveq #7,d0; move.w (a6),(a4)+; clr.w (a6)+; dbra
            0x7007, 0x3CDC, 0x51C8, 0xFFFC, // moveq #7,d0; move.w (a4)+,(a6)+; dbra
            0x08ED, 0x0000, 0xFFFF,         // bset #0,-1(a5): the sub CPU's level 2
            0x08F9, 0x0001, 0x00A1, 0x200E, // bset #1,$A1200E
            0x4E75);
        // 360h: only the sub CPU's level 2 (Vay, Eye of the Beholder call it from their vertical interrupt)
        Routine(0x360, 0x1180, 0x08F9, 0x0000, 0x00A1, 0x2000, 0x4E75);
        // 308h waits for the next vertical blank: Panic! calls it from its main loop and Sega's BIOS returned a frame later (seen
        // with scdprobe --romdiff 308); the wait reads the V counter until line 224 (E0h), so it needs no interrupt handler of the
        // BIOS's own and still ends with the display off (the VB flag reads 1 all the time then)
        Routine(0x308, 0x1200, 0x0C39, 0x00E0, 0x00C0, 0x0008, 0x66F6, 0x4E75);
        // 2D8h and 2DCh turn the display on and off: bit 6 of VDP register 1 in its copy at FFFDB7h, then the register written;
        // 358h puts D0 and D1 into the command words at FFFDECh and FFFDEEh (as 35Ch does at FFFDE4h): Panic! (scdprobe --romdiff)
        Routine(0x2D8, 0x1240, 0x08F8, 0x0006, 0xFDB7, 0x3F00, 0x303C, 0x8100, 0x1038, 0xFDB7, 0x33C0, 0x00C0, 0x0004, 0x301F, 0x4E75);
        Routine(0x2DC, 0x1280, 0x08B8, 0x0006, 0xFDB7, 0x3F00, 0x303C, 0x8100, 0x1038, 0xFDB7, 0x33C0, 0x00C0, 0x0004, 0x301F, 0x4E75);
        Routine(0x358, 0x12C0, 0x31C0, 0xFDEC, 0x31C1, 0xFDEE, 0x4E75);
        // 350h: D0 and D1 into the command words at FFFDE0h and FFFDE2h (Final Fight CD)
        Routine(0x350, 0x12E0, 0x31C0, 0xFDE0, 0x31C1, 0xFDE2, 0x4E75);
        // 298h, called from games' vertical interrupts (Lords of Thunder, Keio Flying Squadron): both pads read into FFFE20h-
        // FFFE23h, for each the buttons held and those newly pressed (Start A C B Right Left Down Up, 1 = pressed); A5 ends at
        // FFFE24h and A6 at A10005h, D6 and D7 0, as seen
        Routine(0x298, 0x1300,
            0x4BF8, 0xFE20,                 // lea $FFFE20,a5
            0x4DF9, 0x00A1, 0x0003,         // lea $A10003,a6
            0x6106,                         // bsr.s pad
            0x548E,                         // addq.l #2,a6
            0x6102,                         // bsr.s pad
            0x4E75,
            0x1D7C, 0x0040, 0x0006,         // pad: move.b #$40,6(a6) (TH an output)
            0x1CBC, 0x0040, 0x4E71, 0x4E71, // move.b #$40,(a6): TH high
            0x1E16, 0x0207, 0x003F,         // C B Right Left Down Up
            0x1CBC, 0x0000, 0x4E71, 0x4E71, // TH low
            0x1C16, 0x1CBC, 0x0040,         // Start A, TH high again
            0x0206, 0x0030, 0xE50E, 0x8E06, 0x4607, // into bits 7 and 6; 1 = pressed
            0x1C15, 0x1AC7,                 // the old held byte; the new one stored
            0x4606, 0xCC07, 0x1AC6,         // newly pressed: new and not old
            0x7C00, 0x7E00, 0x4E75);
        // 2B0h loads the 19 VDP register words at A1 (8000h-9200h) into the copy at FFFDB4h and the VDP (Dune); 2ACh loads the
        // table Sega's BIOS leaves before the IP (Panic!, Formula One). A 0 word in a table is kept in the copy, not written.
        Routine(0x2B0, 0x1400,
            0x45F8, 0xFDB4,                 // lea $FFFDB4,a2
            0x7012,                         // moveq #18,d0
            0x3219, 0x34C1,                 // move.w (a1)+,d1; move.w d1,(a2)+
            0x6A06,                         // bpl.s +6
            0x33C1, 0x00C0, 0x0004,         // move.w d1,$C00004
            0x51C8, 0xFFF2,                 // dbra d0
            0x7000, 0x4E75);
        Routine(0x2AC, 0x1480, 0x43F9, 0x0000, 0x14A0, 0x6000, 0xFF78);
        ushort[] vdpTable = [0x8004, 0x8124, 0x8230, 0x8334, 0x8407, 0x855C, 0, 0x8700, 0, 0, 0x8A00, 0x8B00, 0x8C81, 0x8D2F, 0, 0x8F02,
            0x9011, 0x9100, 0x9200];
        for (int i = 0; i < vdpTable.Length; i++) W(0x14A0 + i * 2, vdpTable[i]);
        // the main CPU's backup RAM call (FFFDAEh) answers "no RAM": carry set (BRMINIT: "cs: no RAM"), D0 and D1 0 (size 0, no RAM)
        // and the other flags clear, as Sega's BIOS answered with no cartridge in (scdprobe --romdiff on the routine it points at)
        W(MainNoBackupRam, 0x7000); W(MainNoBackupRam + 2, 0x7200); W(MainNoBackupRam + 4, 0x44FC); W(MainNoBackupRam + 6, 0x0001);
        W(MainNoBackupRam + 8, 0x4E75);
        // the default vertical interrupt: the sub CPU's level 2, as a game's own handler does
        W(MainVint, 0x13FC); W(MainVint + 2, 0x0001); L(MainVint + 4, 0x00A12000); W(MainVint + 8, 0x4E73);
        return rom;
    }

    // ---------------------------------------------------------------- attach

    [NonState] Func<ushort, uint, LineAResult>? _mainHook, _subHook;

    internal void HleAttach()
    {
        _mainHook ??= MainLineA;
        _subHook ??= SubLineA;
        _md.Cpu.LineAHook = _mainHook;
        Sub.LineAHook = _subHook;
    }

    internal void HleDetach()
    {
        if (_md.Cpu.LineAHook == _mainHook) _md.Cpu.LineAHook = null;
        Sub.LineAHook = null;
    }

    internal void HlePowerOn()
    {
        HleAttach();
        _hlePhase = 0; _hleBootFrame = 0; _hleMessage = -1;
        _hleL2Count = _hleMainMark = 0; _hleWaitV = -1;
        HleClearQueue();
        _cdcOn = _stalled = _rereadSector = _readPrepared = false;
        _ledMode = 0; _lastHeader = 0; _hleStatusLow = 0;
        // a RAM with no file in it (all zero, or Sega's empty layout) gets BeamRacer's layout; one holding a save in Sega's
        // layout is left as it is for Sega's BIOS
        if (!BramFormatted() && (BramBlank() || BramSegaEmpty())) BramFormat();
    }

    void HleClearQueue()
    {
        Array.Clear(_qPt); Array.Clear(_qHdr);
        _qHead = _qCount = 0;
        _readPrepared = false;
    }

    internal void HleDiscChanged()
    {
        HleClearQueue();
        _cdcOn = _stalled = false;
    }

    internal void HleDriveTick() { }

    /// <summary>A data sector reached the decoder: queued for CDCSTAT / CDCREAD while the BIOS reads; when the queue is full the
    /// drive pauses on this sector (it is read again when CDCACK makes room).</summary>
    internal void HleSectorDecoded(int lba)
    {
        if (!_cdcOn) return;
        if (_qCount >= QueueMax)
        {
            _stalled = true;
            _rereadSector = true;
            _wa = (ushort)(_wa - CdImage.RawSectorSize);
            DrivePause();
            return;
        }
        int i = (_qHead + _qCount) % _qPt.Length;
        _qPt[i] = _pt;
        _qHdr[i] = _head[0] << 24 | _head[1] << 16 | _head[2] << 8 | _head[3];
        _qCount++;
        _ = lba;
    }

    // ---------------------------------------------------------------- the main CPU's boot

    /// <summary>Debug hook: a game called a boot ROM routine the built-in BIOS does not know yet (its address; it returns at
    /// once).</summary>
    [NonState] public Action<uint>? UnknownRomCall;

    LineAResult MainLineA(ushort op, uint pc)
    {
        if (op == 0xA0FE && pc is >= 0x280 and < 0x400 && _bios.Hle) { UnknownRomCall?.Invoke(pc); return LineAResult.Done; }
        if (pc >= 0x20000 || op != 0xA000 || !_bios.Hle) return LineAResult.Exception;
        var cpu = _md.Cpu;
        if (_hlePhase == 0)
        {
            InitBootScreen();
            InstallMainJumpTable();
            InstallSubBios();
            _subRunning = false;
            _hleBootFrame = _md.FrameCount;
            _hlePhase = 1;
        }
        int msg;
        var disc = _disc;
        if (disc == null) msg = 1;
        else if (_cddState is CddState.TrayOpen or CddState.ReadingToc) msg = 0;
        else if (!IsSegaCdDisc(disc)) msg = 2;
        else if (_md.FrameCount - _hleBootFrame < 90) msg = 0;
        else msg = 3;
        if (msg != _hleMessage) { ShowBootMessage(msg, disc); _hleMessage = msg; }
        if (msg != 3) { cpu.Cycles += 2000; return LineAResult.Repeat; }
        uint entry = BootDisc(disc!);
        cpu.A[0] = entry;
        cpu.A[7] = MainJumpTable;
        // the IP runs with interrupts enabled: games install their vertical interrupt handler (FFFD08h) and wait for it without
        // lowering the mask themselves (docs/cleanroom/SEGACD.md, "The IP")
        cpu.SetSR(0x2000);
        cpu.Cycles += 20000;
        _hlePhase = 2;
        return LineAResult.Done;
    }

    /// <summary>A Sega CD game disc: its first data sector starts "SEGADISCSYSTEM".</summary>
    public static bool IsSegaCdDisc(CdImage disc)
    {
        ArgumentNullException.ThrowIfNull(disc);
        var t = disc.FirstDataTrack;
        if (t == null) return false;
        Span<byte> s = stackalloc byte[CdImage.UserDataSize];
        return disc.ReadUser(t.Start, s) && s[..14].SequenceEqual("SEGADISCSYSTEM"u8);
    }

    /// <summary>The CRC32 of the first <paramref name="length"/> bytes of the IP (the disc's bytes from 200h, where the security
    /// block of the disc's region starts).</summary>
    public static uint IpCrc(CdImage disc, int length)
    {
        ArgumentNullException.ThrowIfNull(disc);
        var b = new byte[Math.Clamp(length, 0, 0x8000)];
        ReadDiscBytes(disc, IpStart, b);
        return NesCore.RomPatcher.Crc32(b);
    }

    /// <summary>The CRC32 of the US security block (584h bytes from 200h), the same on 61 of the 62 discs of the user's collection:
    /// a fingerprint, not the block (BeamRacer never holds or runs it).</summary>
    const uint UsSecurityCrc = 0xF361AB57;

    /// <summary>The region whose security block the disc carries, when it is known (only the US block is): Snatcher's header names
    /// only Japan, but its IP starts with the US block, so Sega's Japanese BIOS shows its CD player and the built-in BIOS started
    /// the IP's code at the Japanese block's end, inside the US block.</summary>
    public static MdRegion? SecurityRegion(CdImage disc) => IpCrc(disc, 0x584) == UsSecurityCrc ? MdRegion.Usa : null;

    /// <summary>Reads <paramref name="dest"/>.Length bytes of the first data track from byte <paramref name="offset"/>.</summary>
    static void ReadDiscBytes(CdImage disc, long offset, Span<byte> dest)
    {
        var t = disc.FirstDataTrack;
        dest.Clear();
        if (t == null) return;
        Span<byte> s = stackalloc byte[CdImage.UserDataSize];
        int done = 0;
        while (done < dest.Length)
        {
            long at = offset + done;
            int lba = t.Start + (int)(at / CdImage.UserDataSize);
            int within = (int)(at % CdImage.UserDataSize);
            if (lba >= t.End || !disc.ReadUser(lba, s)) return;
            int n = Math.Min(CdImage.UserDataSize - within, dest.Length - done);
            s.Slice(within, n).CopyTo(dest[done..]);
            done += n;
        }
    }

    static uint Be32(ReadOnlySpan<byte> d, int at) => (uint)(d[at] << 24 | d[at + 1] << 16 | d[at + 2] << 8 | d[at + 3]);

    /// <summary>Loads the IP and SP, releases the sub CPU and returns where the IP's own code starts.</summary>
    uint BootDisc(CdImage disc)
    {
        Span<byte> head = stackalloc byte[0x200];
        ReadDiscBytes(disc, 0, head);
        // The IP occupies the disc from 200h (the security block, then the IP's own code) to the end of the area the header names
        // (typically offset 800h, size 800h): games' code at FF0584h refers to addresses past FF0600h that hold disc bytes from
        // 800h on, so the whole run from 200h is loaded at FF0000h (docs/cleanroom/SEGACD.md, "The IP").
        long ipEnd = Math.Max((long)Be32(head, 0x30) + Be32(head, 0x34), IpStart);
        int ipSize = (int)Math.Min(ipEnd - IpStart, 0x8000);
        uint spOff = Be32(head, 0x40), spSize = Math.Min(Be32(head, 0x44), (uint)(_prg.Length - SpBase));
        var ram = _md.WorkRam;
        Array.Clear(ram, 0, 0x8000);
        ReadDiscBytes(disc, IpStart, ram.AsSpan(0, ipSize));
        ReadDiscBytes(disc, spOff, _prg.AsSpan(SpBase, (int)spSize));
        // Word RAM to the main CPU in 2M mode, the drive paused at the start
        _mode1M = false; _ret = true; _dmna = false; _wramToSubAt = 0;
        _cddLba = 0;
        if (_cddState is CddState.Stopped or CddState.TocReady) _cddState = CddState.Paused;
        _subRunning = true;
        _subBusReq = false;
        Sub.Reset();
        // the Z80 out of reset, running a loop (di; jr $): Sega's BIOS leaves it running its own program, and games request its
        // bus and wait for the grant (Lunar: Eternal Blue; docs/cleanroom/SEGACD.md)
        _md.StartZ80([0xF3, 0x18, 0xFE]);
        // the security block the IP starts with: its size by the console's region (the disc's own block for that region)
        uint security = _md.Japanese ? 0x156u : _md.Pal ? 0x56Eu : 0x584u;
        return ipSize > (int)security ? 0xFF0000 + security : 0xFF0000;
    }

    void InstallMainJumpTable()
    {
        var ram = _md.WorkRam;
        void Jmp(uint at, uint target)
        {
            int o = (int)(at & 0xFFFF);
            ram[o] = 0x4E; ram[o + 1] = 0xF9;
            ram[o + 2] = (byte)(target >> 24); ram[o + 3] = (byte)(target >> 16); ram[o + 4] = (byte)(target >> 8); ram[o + 5] = (byte)target;
        }
        Jmp(MainJumpTable, MainBoot);
        Jmp(MainJumpTable + 0x06, MainVint);
        Jmp(MainJumpTable + 0x0C, MainRte);
        Jmp(MainJumpTable + 0x12, MainRte);
        for (uint i = 0; i < 16; i++) Jmp(MainJumpTable + 0x18 + i * 6, MainRte);
        for (uint i = 0; i < 10; i++) Jmp(MainJumpTable + 0x7E + i * 6, MainRte);
        // FFFDAEh: a backup RAM call for the main CPU, with _BURAM's function numbers (BRMINIT 0 ...; which RAM it reaches is open), which
        // games with saves call (Snatcher, Shining Force CD, Eye of the Beholder, Wing Commander, Rise of the Dragon)
        Jmp(MainJumpTable + 0xAE, MainNoBackupRam);
    }

    // ---------------------------------------------------------------- the boot screen

    void Vdp(ushort v) => _md.Write16(0xC00004, v);
    void VdpData(ushort v) => _md.Write16(0xC00000, v);

    void VramAddress(int addr) { Vdp((ushort)(0x4000 | addr & 0x3FFF)); Vdp((ushort)(addr >> 14 & 3)); }

    void InitBootScreen()
    {
        foreach (ushort r in new ushort[] { 0x8004, 0x8134, 0x8230, 0x833C, 0x8407, 0x8578, 0x8700, 0x8A00, 0x8B00, 0x8C81, 0x8D3F, 0x8F02, 0x9001, 0x9100, 0x9200 })
            Vdp(r);
        // palette: 0 background (deep blue), 1 white text, 2 amber, 3 teal (the stripe)
        Vdp(0xC000); Vdp(0x0000);
        foreach (ushort c in new ushort[] { 0x0400, 0x0EEE, 0x00AE, 0x0AA0, 0x0660, 0x0844 }) VdpData(c);
        // clear VRAM
        VramAddress(0);
        for (int i = 0; i < 0x8000; i++) VdpData(0);
        // the font: tiles 32-126 in colour 1, tiles 128+ in colour 2 (the same glyphs), tile 1 solid colour 3, tile 2 colour 4
        for (int pass = 0; pass < 2; pass++)
        {
            VramAddress((32 + pass * 96) * 32);
            for (int ch = 32; ch < 128; ch++)
            {
                var g = Font5x7.Glyph((char)ch);
                for (int row = 0; row < 8; row++)
                {
                    int bits = row < 7 ? g[row] : 0;
                    uint line = 0;
                    for (int x = 0; x < 8; x++)
                    {
                        int px = x >= 1 && x <= 5 && (bits >> (5 - x) & 1) != 0 ? 1 + pass : 0;
                        line = line << 4 | (uint)px;
                    }
                    VdpData((ushort)(line >> 16)); VdpData((ushort)line);
                }
            }
        }
        VramAddress(32);
        for (int i = 0; i < 16; i++) VdpData(0x3333);
        for (int i = 0; i < 16; i++) VdpData(0x4444);
        // the stripes across the screen: rows 6-7 and 20-21
        foreach (int row in new[] { 6, 21 })
        {
            VramAddress(0xC000 + row * 128);
            for (int x = 0; x < 40; x++) VdpData(1);
            VramAddress(0xC000 + (row + 1) * 128);
            for (int x = 0; x < 40; x++) VdpData(2);
        }
        Text(10, 9, "BEAMRACER  CD  SYSTEM", true);
        Text(8, 11, "clean-room boot ROM (HLE BIOS)", false);
        Vdp(0x8174); // display on
    }

    void Text(int x, int y, string s, bool amber)
    {
        VramAddress(0xC000 + y * 128 + x * 2);
        foreach (char c in s) VdpData((ushort)(c is >= ' ' and < (char)127 ? c + (amber ? 96 : 0) : ' '));
    }

    void ShowBootMessage(int msg, CdImage? disc)
    {
        Text(4, 15, new string(' ', 34), false);
        Text(4, 17, new string(' ', 34), false);
        string m = msg switch
        {
            0 => "Reading the disc...",
            1 => "No disc: open one from the File menu",
            2 => "This is not a Sega CD game disc",
            _ => "Starting",
        };
        Text(Math.Max(0, 20 - m.Length / 2), 15, m, msg == 3);
        if (msg == 3 && disc != null)
        {
            Span<byte> h = stackalloc byte[0x200];
            ReadDiscBytes(disc, 0, h);
            var title = System.Text.Encoding.ASCII.GetString(h.Slice(0x150, 48)).Trim();
            if (title.Length > 34) title = title[..34];
            Text(Math.Max(0, 20 - title.Length / 2), 17, title, false);
        }
    }

    // ---------------------------------------------------------------- the sub CPU's BIOS image

    void PW(int at, int v) { _prg[at] = (byte)(v >> 8); _prg[at + 1] = (byte)v; }
    void PL(int at, uint v) { PW(at, (int)(v >> 16)); PW(at + 2, (int)v); }
    void PJmp(int at, int target) { PW(at, 0x4EF9); PL(at + 2, (uint)target); }

    void InstallSubBios()
    {
        Array.Clear(_prg, 0, SpBase);
        PL(0, StatusTable);
        PL(4, SubEntry);
        // exception vectors into the jump table
        for (int v = 2; v < 64; v++) PL(v * 4, 0x5F40);
        PL(2 * 4, 0x5F40); PL(3 * 4, 0x5F40); PL(4 * 4, 0x5F46); PL(5 * 4, 0x5F4C); PL(6 * 4, 0x5F52); PL(7 * 4, 0x5F58);
        PL(8 * 4, 0x5F5E); PL(9 * 4, 0x5F64); PL(10 * 4, 0x5F6A); PL(11 * 4, 0x5F70);
        for (int l = 1; l <= 7; l++) PL((24 + l) * 4, (uint)(0x5F76 + (l - 1) * 6));
        for (int t = 0; t < 16; t++) PL((32 + t) * 4, (uint)(0x5FA0 + t * 6));
        // the BIOS's code
        int[] entry = [0xA100, 0x4EB8, 0x5F28, 0xA101, 0xA105, 0x3038, UserMode, 0x4EB8, 0x5F2E, 0xA102, 0x60F2];
        for (int i = 0; i < entry.Length; i++) PW(SubEntry + i * 2, entry[i]);
        int[] l2 = [0x48E7, 0xFFFE, 0xA103, 0x4EB8, 0x5F34, 0xA104, 0x4CDF, 0x7FFF, 0x4E73];
        for (int i = 0; i < l2.Length; i++) PW(SubLevel2 + i * 2, l2[i]);
        PW(SubCdbios, 0xA110); PW(SubCdbios + 2, 0x4E75);
        PW(SubBuram, 0xA111); PW(SubBuram + 2, 0x4E75);
        PW(SubCdboot, 0xA112); PW(SubCdboot + 2, 0x4E75);
        PW(SubWaitV, 0xA113); PW(SubWaitV + 2, 0x4E75);
        PW(SubSetJmp, 0xA114); PW(SubSetJmp + 2, 0x4E75);
        PW(SubRts, 0x4E75);
        PW(SubRte, 0x4E73);
        // the jump table
        PJmp(0x5F0A, SubSetJmp);
        PJmp(0x5F10, SubWaitV);
        PJmp(0x5F16, SubBuram);
        PJmp(0x5F1C, SubCdboot);
        PJmp(0x5F22, SubCdbios);
        for (int i = 0; i < 4; i++) PJmp(0x5F28 + i * 6, SubRts);
        for (int a = 0x5F40; a < 0x5F76; a += 6) PJmp(a, SubRte);
        for (int l = 1; l <= 7; l++) PJmp(0x5F76 + (l - 1) * 6, l == 2 ? SubLevel2 : SubRte);
        for (int t = 0; t < 16; t++) PJmp(0x5FA0 + t * 6, SubRte);
        PW(UserMode, 0);
    }

    /// <summary>The user calls from the SP's header: the table at 6000h + its start offset (6018h) holds word offsets, relative
    /// to the table, of the init, main, level 2 and user routines, ended by 0.</summary>
    void InstallUserCalls()
    {
        uint start = (uint)(_prg[SpBase + 0x18] << 24 | _prg[SpBase + 0x19] << 16 | _prg[SpBase + 0x1A] << 8 | _prg[SpBase + 0x1B]);
        if (start == 0 || start >= 0x10000) return;
        int table = SpBase + (int)start;
        for (int i = 0; i < 4; i++)
        {
            int at = table + i * 2;
            if (at + 1 >= _prg.Length) break;
            int off = _prg[at] << 8 | _prg[at + 1];
            if (off == 0) break;
            PJmp(0x5F28 + i * 6, table + off);
        }
    }

    // ---------------------------------------------------------------- the sub CPU's line-A routines

    uint D(int n) => Sub.D[n];
    void SetD(int n, uint v) => Sub.D[n] = v;
    void SetDw(int n, int v) => Sub.D[n] = Sub.D[n] & 0xFFFF0000 | (uint)(v & 0xFFFF);
    void Carry(bool set) => Sub.SR = (ushort)(set ? Sub.SR | 1 : Sub.SR & ~1);
    uint R32(uint a) => (uint)(Read16(a) << 16 | Read16(a + 2));

    LineAResult SubLineA(ushort op, uint pc)
    {
        if (pc >= SpBase || op < 0xA100 || op > 0xA11F || !_bios.Hle) return LineAResult.Exception;
        var cpu = Sub;
        IoTrace?.Invoke(op, (ushort)D(0), false);
        switch (op)
        {
            case 0xA100: // init
                InstallUserCalls();
                InitStatusTable();
                cpu.SetSR(0x2700);
                break;
            case 0xA101: // interrupts on
                _mask |= 0x14;
                UpdateIrq();
                cpu.SetSR(0x2000);
                break;
            case 0xA102: // wait for a level 2 interrupt since the main routine was called
                if (_hleL2Count <= _hleMainMark) { cpu.Stopped = true; return LineAResult.Repeat; }
                break;
            case 0xA103: break; // the system's level 2 work (the drive and decoder run on their own clocks here)
            case 0xA104: _hleL2Count++; break;
            case 0xA105: _hleMainMark = _hleL2Count; break;
            case 0xA110: CdBios(); cpu.Cycles += 200; break;
            case 0xA111: Buram(); cpu.Cycles += 2000; break;
            case 0xA112: CdBoot(); cpu.Cycles += 200; break;
            case 0xA113: // _WAITVSYNC
                if (_hleWaitV < 0) _hleWaitV = _hleL2Count + 1;
                if (_hleL2Count < _hleWaitV) { cpu.Stopped = (cpu.SR & 0x0700) < 0x0200; return LineAResult.Repeat; }
                _hleWaitV = -1;
                break;
            case 0xA114: break; // _SETJMPTBL
            default: return LineAResult.Exception;
        }
        return LineAResult.Done;
    }

    void InitStatusTable()
    {
        Array.Clear(_prg, StatusTable, 0x30);
        WriteStatusTable();
    }

    // ---------------------------------------------------------------- _CDBIOS

    void CdBios()
    {
        int fn = (int)(D(0) & 0xFFFF);
        uint a0 = Sub.A[0];
        var disc = _disc;
        Carry(false);
        // a play, seek or read asked for while DRVINIT's table of contents is read starts when the read ends; here the read ends
        // at once (the BIOS keeps the request until the drive is ready)
        if (fn is >= 0x11 and <= 0x21 && _cddState == CddState.ReadingToc && disc != null)
        {
            _cddLba = 0;
            _playEnd = disc.LeadOut;
            _cddState = CddState.TocReady;
            _cddAfterToc = CddState.Stopped;
        }
        switch (fn)
        {
            case 0x02: DriveStop(); _cdcOn = false; break; // MSCSTOP
            case 0x03: DrivePause(); break; // MSCPAUSEON
            case 0x04: DriveResume(); break; // MSCPAUSEOFF
            case 0x05: DriveScan(1); break; // MSCSCANFF
            case 0x06: DriveScan(-1); break; // MSCSCANFR
            case 0x07: if (_cddState == CddState.Scanning) _cddState = CddState.Playing; break; // MSCSCANOFF
            case 0x08: DrivePause(); break; // ROMPAUSEON
            case 0x09: DriveResume(); break; // ROMPAUSEOFF
            case 0x0A: DriveOpen(); break; // DRVOPEN
            case 0x10: // DRVINIT
                DriveInit(disc, (Read8(a0) & 0x80) != 0);
                break;
            case 0x11: if (disc != null) PlayTrack(disc, Read16(a0), false, false); break; // MSCPLAY
            case 0x12: if (disc != null) PlayTrack(disc, Read16(a0), true, false); break; // MSCPLAY1
            case 0x13: if (disc != null) PlayTrack(disc, Read16(a0), true, true); break; // MSCPLAYR
            case 0x14: if (disc != null) { _cdcOn = false; DrivePlay(BcdTime(R32(a0)), disc.LeadOut, false); } break; // MSCPLAYT
            case 0x15: if (disc?.Track(Read16(a0)) is { } t15) { _cdcOn = false; DriveSeek(t15.Start); } break; // MSCSEEK
            case 0x16: if (disc != null) { _cdcOn = false; DriveSeek(BcdTime(R32(a0))); } break; // MSCSEEKT
            case 0x19: if (disc?.Track(Read16(a0)) is { } t19) { _cdcOn = false; DrivePlay(t19.Start, t19.End, false); } break; // MSCSEEK1
            case 0x17: if (disc != null) StartRead((int)R32(a0), disc.LeadOut); break; // ROMREAD
            case 0x18: HleClearQueue(); _cdcOn = false; DriveSeek((int)R32(a0)); break; // ROMSEEK
            case 0x20: if (disc != null) { int s = (int)R32(a0); StartRead(s, s + (int)R32(a0 + 4)); } break; // ROMREADN
            case 0x21: if (disc != null) StartRead((int)R32(a0), (int)R32(a0 + 4) + 1); break; // ROMREADE
            case 0x1E: case 0x1F: break; // TESTENTRY, TESTENTRYLOOP
            // CDBCHK: the request was taken (the BIOS manual: "check to see request command has been received"); DRVINIT's table
            // of contents read is reported by CDBSTAT (bios_status 2xxxh) instead, which Flink waits to see begin and end
            case 0x80: Carry(DriveBusy && _cddState != CddState.ReadingToc); break; // CDBCHK
            case 0x81: WriteStatusTable(); Sub.A[0] = StatusTable; break; // CDBSTAT
            case 0x82: break; // CDBTOCWRITE: the table of contents comes from the disc
            case 0x83: TocRead(disc, (int)(D(1) & 0xFFFF)); break; // CDBTOCREAD
            case 0x84: break; // CDBPAUSE: the drive never goes to stand-by here
            case 0x85: // FDRSET
                {
                    int v = (int)(D(1) & 0xFFFF);
                    SetFader(v & 0x7FFF, (v & 0x8000) != 0, 0x400);
                    break;
                }
            case 0x86: // FDRCHG
                {
                    uint v = D(1);
                    SetFader((int)(v >> 16 & 0x7FFF), false, Math.Max(1, (int)(v & 0xFFFF) / 16));
                    break;
                }
            case 0x87: DecoderInterruptOn(); DriveResume(); break; // CDCSTART
            case 0x88: DecoderInterruptOn(); DriveResume(); break; // CDCSTARTP
            case 0x89: _cdcOn = false; HleClearQueue(); if (_stalled) { _stalled = false; } break; // CDCSTOP
            case 0x8A: Carry(_qCount == 0); break; // CDCSTAT
            case 0x8B: CdcRead(); break;
            case 0x8C: CdcTransfer(); break;
            case 0x8D: CdcAck(); break;
            case 0x8E: case 0x8F: case 0x90: break; // SCDINIT, SCDSTART, SCDSTOP
            case 0x91: SetD(0, 0); SetD(1, 0); break; // SCDSTAT
            case 0x92: Carry(true); break; // SCDREAD: no R-W subcode on images
            case 0x93: case 0x94: // SCDPQ, SCDPQL
                {
                    Span<byte> q = stackalloc byte[12];
                    if (disc == null) { Carry(true); break; }
                    disc.SubQ(_cddLba, q);
                    q[10] = q[11] = 0;
                    for (int i = 0; i < 12; i++) Write8(a0 + (uint)i, q[i]);
                    break;
                }
            case 0x95: _ledMode = (int)(D(1) & 0xFFFF); break; // LEDSET
            case 0x96: break; // CDCSETMODE
            case 0x97: case 0x98: Carry(true); break; // WONDERREQ, WONDERCHK
            default: Carry(true); break;
        }
    }

    /// <summary>DRVINIT: the tray closes and the table of contents is read, also with the disc already in (the BIOS manual: "closes
    /// the tray and reads the TOC"): Flink calls it and waits for CDBSTAT to show the read (bios_status 2xxxh), then its end.
    /// With <paramref name="play"/> (bit 7 of the first byte) track 1 plays once the table is read.</summary>
    void DriveInit(CdImage? disc, bool play)
    {
        _cdcOn = false;
        DriveClose();
        if (disc == null || _cddState is CddState.TrayOpen or CddState.NoDisc) return;
        if (_cddState != CddState.ReadingToc)
        {
            _cddState = CddState.ReadingToc;
            _cddBusy = RereadTicks;
            _cddaCount = 0;
        }
        _cddAfterToc = play ? CddState.Playing : CddState.TocReady;
    }

    /// <summary>An LBA from a BCD time (mm ss ff 00).</summary>
    static int BcdTime(uint t) => Msf.ToLba(Msf.FromBcd((int)(t >> 24)), Msf.FromBcd((int)(t >> 16 & 0xFF)), Msf.FromBcd((int)(t >> 8 & 0xFF)));

    void PlayTrack(CdImage disc, int number, bool once, bool repeat)
    {
        var t = disc.Track(number);
        if (t == null) return;
        _cdcOn = false;
        DrivePlay(t.Start, once || repeat ? t.End : disc.LeadOut, repeat);
    }

    void StartRead(int lba, int end)
    {
        HleClearQueue();
        _stalled = false;
        DecoderInterruptOn();
        // the decoder on, writing sectors into its buffer
        _ctrl0 |= 0x84;
        DrivePlay(lba, Math.Min(end, _disc!.LeadOut), false);
    }

    /// <summary>A read starts: the decoder's interrupt (DECIEN, DOUTEN) and the sub CPU's level 5 on, as Sega's BIOS sets them
    /// when a read starts (IFCTRL 3Ah, the mask from 14h to 34h; seen under Sega's BIOS as a black box). Mortal Kombat puts its
    /// own level 5 handler in the jump table (5F8Eh) and waits for it before its first CDCSTAT.</summary>
    void DecoderInterruptOn()
    {
        _cdcOn = true;
        _ifctrl |= 0x22;
        _mask |= 0x20;
        UpdateIrq();
    }

    void TocRead(CdImage? disc, int number)
    {
        var t = disc?.Track(number);
        if (t == null) { SetD(0, 0xFF); SetD(1, D(1) & 0xFFFFFF00); Carry(true); return; }
        var (m, s, f) = Msf.FromLba(t.Start);
        SetD(0, (uint)(Msf.ToBcd(m) << 24 | Msf.ToBcd(s) << 16 | Msf.ToBcd(f) << 8 | Msf.ToBcd(t.Number)));
        SetD(1, D(1) & 0xFFFFFF00 | (t.IsData ? 0xFFu : 0u));
    }

    void CdcRead()
    {
        // a sector read before and not acknowledged is passed over: Demolition Man and others read on from a sector they did
        // not want (the decoder starts a few sectors early) with CDCREAD again, without CDCACK, and wait for the next one
        if (_readPrepared) CdcAck();
        if (_qCount == 0) { Carry(true); return; }
        int pt = _qPt[_qHead];
        _lastHeader = _qHdr[_qHead];
        SetD(0, (uint)_lastHeader);
        // the host transfer of the sector's 2048 bytes to the destination of FF8004h
        _ifctrl |= 0x02;
        _dac = (ushort)((pt + 4) & (CdcBufferSize - 1));
        _dbc = 2047;
        StartTransfer();
        _readPrepared = true;
    }

    void CdcTransfer()
    {
        if (!_readPrepared || _qCount == 0) { Carry(true); return; }
        uint a0 = Sub.A[0], a1 = Sub.A[1];
        int pt = _qPt[_qHead];
        for (int i = 0; i < CdImage.UserDataSize; i++) Write8(a0 + (uint)i, _cdcBuffer[(pt + 4 + i) & (CdcBufferSize - 1)]);
        for (int i = 0; i < 4; i++) Write8(a1 + (uint)i, (byte)(_qHdr[_qHead] >> (24 - i * 8)));
        Sub.A[0] = a0 + CdImage.UserDataSize;
        Sub.A[1] = a1 + 4;
        Sub.Cycles += 12000;
        if (_hostXfer) EndTransfer();
    }

    void CdcAck()
    {
        if (_qCount > 0) { _qHead = (_qHead + 1) % _qPt.Length; _qCount--; }
        _readPrepared = false;
        if (_stalled && _qCount < QueueMax && _cdcOn)
        {
            _stalled = false;
            DriveResume();
        }
    }

    /// <summary>The 32-byte status table CDBSTAT returns (5E80h).</summary>
    void WriteStatusTable()
    {
        int hi = _cddState switch
        {
            CddState.TrayOpen => 0x40,
            CddState.ReadingToc => 0x20,
            CddState.NoDisc => 0x10,
            CddState.Playing => 0x01,
            CddState.Scanning => 0x03,
            CddState.Paused => 0x05,
            CddState.Seeking => 0x08,
            _ => 0x00,
        };
        int lo = !_cdcOn ? 0x00 : _cddState switch
        {
            CddState.Playing => 0x01,
            CddState.Paused => 0x05,
            CddState.Seeking => 0x08,
            _ => 0x00,
        };
        if (_cdcOn && _cddState == CddState.Playing && _cddLba >= _playEnd) lo = 0;
        if (hi == 0x01 && _disc?.TrackAt(_cddLba) is { IsData: true } && !_cdcOn) hi = 0x01;
        _hleStatusLow = lo;
        int t = StatusTable;
        PW(t, hi << 8 | lo);
        PW(t + 2, (_ledGreen ? 0x200 : 0) | (_ledRed ? 0x100 : 0) | _ledMode & 0xFF);
        // cdd_status: status, report, control, track, absolute time, relative time, first / last track, version, flags, read-out start
        var disc = _disc;
        _prg[t + 4] = (byte)CddStatusCode();
        _prg[t + 5] = (byte)_cddReport;
        var track = disc?.TrackAt(_cddLba);
        _prg[t + 6] = (byte)(track?.Control ?? 0);
        _prg[t + 7] = (byte)(track?.Number ?? 0);
        var (m, s, f) = Msf.FromLba(_cddLba);
        _prg[t + 8] = Msf.ToBcd(m); _prg[t + 9] = Msf.ToBcd(s); _prg[t + 10] = Msf.ToBcd(f); _prg[t + 11] = 0;
        int rel = track == null ? 0 : Math.Abs(_cddLba - track.Start);
        _prg[t + 12] = Msf.ToBcd(rel / 4500); _prg[t + 13] = Msf.ToBcd(rel / 75 % 60); _prg[t + 14] = Msf.ToBcd(rel % 75); _prg[t + 15] = 0;
        _prg[t + 16] = (byte)(disc?.Tracks[0].Number ?? 0);
        _prg[t + 17] = (byte)(disc?.Tracks[^1].Number ?? 0);
        _prg[t + 18] = 1;
        _prg[t + 19] = (byte)(track is { IsData: true } ? 4 : 0);
        PL(t + 20, 0xFFFFFFFF);
        PL(t + 24, (uint)(_masterVolume << 16 | _volume << 4));
        PL(t + 28, (uint)_lastHeader);
    }

    // ---------------------------------------------------------------- _CDBOOT

    void CdBoot()
    {
        int fn = (int)(D(0) & 0xFFFF);
        Carry(false);
        switch (fn)
        {
            case 0x02: DriveOpen(); break; // CBTOPENDISC
            case 0x03: Carry(_cddState != CddState.TrayOpen); break; // CBTOPENSTAT
            case 0x04: Sub.A[0] = 0x5000; break; // CBTCHKDISC: scratch RAM
            case 0x05: // CBTCHKSTAT
                if (DriveBusy) { Carry(true); SetDw(0, -1); }
                else SetDw(0, _disc == null ? 0 : IsSegaCdDisc(_disc) ? 7 : _disc.FirstDataTrack == null ? 1 : 2);
                break;
            default: break; // CBTINIT, CBTINT, CBTIPDISC, CBTIPSTAT, CBTSPDISC, CBTSPSTAT: the boot was done at power on
        }
    }

    bool HleConsistent() => _qPt.Length == 8 && _qHdr.Length == 8 && _qHead is >= 0 and < 8 && _qCount is >= 0 and <= 8;
}
